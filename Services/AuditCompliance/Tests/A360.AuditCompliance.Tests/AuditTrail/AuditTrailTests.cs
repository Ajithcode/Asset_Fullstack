using System.Net;
using System.Text.Json.Nodes;
using A360.AuditCompliance.Api.AuditTrail;
using A360.AuditCompliance.Api.ComplianceManagement.Shared;
using A360.AuditCompliance.Repository.AuditTrail;
using A360.AuditCompliance.Tests.ComplianceManagement;
using A360.Domain.Entities;
using A360.Repository.Repositories;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Driver;

namespace A360.AuditCompliance.Tests.AuditTrail;

public sealed class AuditTrailTests : ComplianceTest
{
    private const string Chrome = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";

    protected override string Route => "/api/audit-compliance/audit-trail";

    private ComplianceClock Clock => Host.Services.GetRequiredService<ComplianceClock>();

    /// <summary>An event as the services write it, at a local time some days ago.</summary>
    private async Task<EventLog> Log(string service, string entity, string action, string? by = "Aarav", int daysAgo = 1, double hour = 12, string? details = null, string? reason = null, string? ip = "10.20.30.45",
        string? agent = Chrome, string id = "R-1", string name = "Record one", string? client = null)
    {
        var e = new EventLog
        {
            Id = MongoObjectId.Create(), ServiceName = service, EntityType = entity, EntityId = id, EntityName = name, Action = action, PerformedBy = by, Details = details, Reason = reason, IpAddress = ip, UserAgent = agent,
            ClientId = client, CreatedAt = Clock.StartOf(Today.AddDays(-daysAgo)).AddHours(hour)
        };
        AuditClassifier.Apply(e);
        await Host.Db.GetCollection<EventLog>(EventLogRepository.CollectionName).InsertOneAsync(e);
        return e;
    }

    private async Task<string[]> Records(string query) => [.. (await Get(query))["rows"]!.AsArray().Select(r => S(r!["record"]))];

    [Fact]
    public async Task Speaks_the_words_of_the_screen()
    {
        (string Service, string Entity, string Action, string Module, string Shown, string Kind, string Group)[] cases =
        [
            ("Asset", "AssetRegistration", "Updated", "Asset", "Update", "user", "change"),
            ("Asset", "AssetRegistration", "Viewed", "Asset", "View", "user", "access"),
            ("Maintenance", "WorkOrder", "Created", "Maintenance", "Create", "user", "change"),
            ("Maintenance", "WorkOrder", "Exported", "Maintenance", "Export", "user", "access"),
            ("Inventory", "StockItem", "Deleted", "Inventory", "Delete", "user", "change"),
            ("Inspection", "Inspection", "Completed", "Inspection", "Complete", "user", "change"),
            ("AuditCompliance", "ComplianceInspection", "Updated", "Inspection", "Update", "user", "change"),
            ("AuditCompliance", "CompliancePermit", "Approved", "Permit", "Approve", "user", "change"),
            ("AuditCompliance", "Certification", "Rejected", "Compliance", "Rejected", "user", "change"),
            ("MasterDataManagement", "PermitType", "Updated", "Configuration", "Update", "user", "change"),
            ("MasterDataManagement", "Role", "Updated", "User & Access", "Update", "security", "change"),
            ("UserAccount", "User", "LoggedIn", "User & Access", "Login", "security", "login"),
            ("UserAccount", "User", "LoggedOut", "User & Access", "Logout", "security", "login"),
            ("UserAccount", "User", "LoginFailed", "User & Access", "Failed Login", "security", "login"),
            ("MovementCustody", "Transfer", "Created", "Movement & Custody", "Create", "user", "change")
        ];
        for (var i = 0; i < cases.Length; i++) await Log(cases[i].Service, cases[i].Entity, cases[i].Action, daysAgo: i + 1);
        Assert.Equal(cases.Select(c => (c.Module, c.Shown, c.Kind, c.Group)),
            (await Get("?pageSize=50"))["rows"]!.AsArray().Select(r => (S(r!["module"]), S(r["action"]), S(r["kind"]), S(r["group"]))));
    }

    [Fact]
    public async Task Shows_every_column_and_the_detail()
    {
        var e = await Log("Asset", "AssetRegistration", "Updated", details: "Changed status", reason: "Broken belt", id: "AST-0033");
        var row = (await Get(""))["rows"]![0]!;
        var number = $"AUD-{Clock.Local(e.CreatedAt!.Value).Year}-{e.Id[^6..].ToUpperInvariant()}";
        Assert.Equal((e.Id, number, "Aarav", "AST-0033", "Changed status (Reason: Broken belt)", "10.20.30.45", "Web Browser (Chrome, Windows)"),
            (S(row["key"]), S(row["id"]), S(row["user"]), S(row["record"]), S(row["details"]), S(row["ip"]), S(row["device"])));
        Assert.Equal(new DateTimeOffset(e.CreatedAt.Value).ToUnixTimeMilliseconds(), (long)row["ts"]!);
        Assert.Empty(row["changes"]!.AsArray());
        Assert.Equal(row.ToJsonString(), (await Get($"/{e.Id}")).ToJsonString());
        Assert.Equal(row.ToJsonString(), (await Get($"/{number.ToLowerInvariant()}")).ToJsonString());
        Assert.Equal(["AST-0033"], await Records($"?search={number}"));
        await Get($"/AUD-1999-{e.Id[^6..]}", expected: HttpStatusCode.NotFound);
        await Get($"/{MongoObjectId.Create()}", expected: HttpStatusCode.NotFound);
        await Get("/nonsense", expected: HttpStatusCode.NotFound);

        // A database id is no use to a reader, and what wasn't recorded stays empty.
        await Log("Asset", "AssetRegistration", "Deleted", null, 0, 0, ip: "1.2.3.4", agent: null, id: MongoObjectId.Create(), name: "Pump 7");
        var bare = (await Get(""))["rows"]![0]!;
        Assert.Equal(("Pump 7", "Asset registration deleted", null, null), (S(bare["record"]), S(bare["details"]), (string?)bare["user"], (string?)bare["device"]));
    }

    [Fact]
    public async Task Work_of_the_services_themselves_is_the_systems()
    {
        await Log("Notifications", "Digest", "Created", null, ip: null, agent: null);
        await Log("Maintenance", "WorkOrder", "Created", null, 2, ip: null, agent: null);
        var rows = (await Get(""))["rows"]!.AsArray();
        Assert.Equal(["System System Auto system Scheduler Service", "Maintenance System Auto system Scheduler Service"], rows.Select(r => $"{r!["module"]} {r["user"]} {r["action"]} {r["kind"]} {r["device"]}"));
        Assert.Equal(2, N((await Get("?user=System"))["total"]));
        Assert.Equal(0, N((await Get("?tab=changes"))["total"]));
    }

    [Fact]
    public async Task Filters_and_pages()
    {
        await Log("Asset", "AssetRegistration", "Updated", id: "A", daysAgo: 1);
        await Log("Asset", "AssetRegistration", "Viewed", "Meera", 2, id: "B");
        await Log("UserAccount", "User", "LoggedIn", "Meera", 3, id: "C");
        await Log("Maintenance", "WorkOrder", "Created", daysAgo: 4, id: "D", details: "For pump (7)");
        Assert.Equal(["A", "B", "C", "D"], await Records(""));
        Assert.Equal(["B"], await Records("?tab=access"));
        Assert.Equal(["A", "D"], await Records("?tab=changes"));
        Assert.Equal(["C"], await Records("?tab=login"));
        Assert.Equal(["C"], await Records("?module=User%20%26%20Access&action=All"));
        Assert.Equal(["B"], await Records("?user=meera&action=View"));
        Assert.Equal(["D"], await Records("?search=pump%20(7)"));
        Assert.Equal(["C"], await Records("?search=login"));
        Assert.Equal(["B", "C"], await Records($"?from={Day(-3)}&to={Day(-2)}"));
        var second = await Get("?page=2&pageSize=3");
        Assert.Equal((4, 2, 1, "D"), (N(second["total"]), N(second["page"]), second["rows"]!.AsArray().Count, S(second["rows"]![0]!["record"])));
        Assert.Equal(["From"], Fields(await Get("?from=yesterday", expected: HttpStatusCode.BadRequest)));
        Assert.Equal(["To"], Fields(await Get($"?from={Day()}&to={Day(-1)}", expected: HttpStatusCode.BadRequest)));
        Assert.Equal(["Tab"], Fields(await Get("?tab=nope", expected: HttpStatusCode.BadRequest)));
    }

    [Fact]
    public async Task A_day_is_the_companys_day()
    {
        await Log("Asset", "AssetRegistration", "Updated", daysAgo: 0, hour: 0.1, id: "early");
        await Log("Asset", "AssetRegistration", "Updated", daysAgo: 1, hour: 23.9, id: "late");
        Assert.Equal(["early"], await Records($"?from={Day()}"));
        Assert.Equal(["late"], await Records($"?to={Day(-1)}"));
        Assert.Equal([Day(-1), Day()], (await Get("/reports"))["daily"]!.AsArray().Select(d => S(d!["date"])));
        Assert.Equal(1, N((await Get("/summary"))["today"]));
    }

    [Fact]
    public async Task Figures_reports_and_options()
    {
        await Log("Asset", "AssetRegistration", "Updated");
        await Log("Asset", "AssetRegistration", "Viewed");
        await Log("UserAccount", "User", "LoginFailed", "Meera", 2);
        await Log("Notifications", "Digest", "Created", null, 40, ip: null, agent: null);
        var all = await Get("/summary");
        Assert.Equal((4, 2, 50.0, 1, 1, 0), (N(all["total"]), N(all["user"]!["count"]), (double)all["user"]!["percent"]!, N(all["system"]!["count"]), N(all["security"]!["count"]), N(all["today"])));
        Assert.Equal(3, N((await Get($"/summary?from={Day(-7)}"))["total"]));

        var report = await Get($"/reports?from={Day(-7)}");
        Assert.Equal((3, 9), (N(report["total"]), report["modules"]!.AsArray().Count));
        Assert.Equal(["Asset 2", "User & Access 1"], report["modules"]!.AsArray().Where(m => N(m!["count"]) > 0).Select(m => $"{m!["module"]} {m["count"]}"));
        Assert.Equal([2, 0, 1], report["types"]!.AsArray().Select(t => N(t!["count"])));
        Assert.Equal([$"{Day(-2)} 1 1", $"{Day(-1)} 2 0"], report["daily"]!.AsArray().Select(d => $"{d!["date"]} {d["all"]} {d["security"]}"));
        Assert.Equal(["Aarav 2", "Meera 1"], report["topUsers"]!.AsArray().Select(u => $"{u!["name"]} {u["count"]}"));

        await Log("Financial", "Budget", "Submitted");
        var options = await Get("/options");
        Assert.Equal(["System", "Financial"], options["modules"]!.AsArray().Select(S).TakeLast(2));
        Assert.Equal(["Auto", "Submitted"], options["actions"]!.AsArray().Select(S).TakeLast(2));
        Assert.Equal(["Aarav", "Meera", "System"], options["users"]!.AsArray().Select(S));
    }

    [Fact]
    public async Task Exports_what_is_shown()
    {
        var first = await Log("Asset", "AssetRegistration", "Updated", id: "A", details: "=1+1");
        await Log("Asset", "AssetRegistration", "Viewed", daysAgo: 2, id: "B");
        var lines = (await Text("/export?tab=changes")).Trim().Split("\r\n");
        Assert.Equal(2, lines.Length);
        Assert.Equal("Event ID,Timestamp,User,Module,Action,Record / Asset,Details,IP Address,Device,Changes", lines[0]);
        Assert.EndsWith($"{Day(-1)} 12:00:00,Aarav,Asset,Update,A,'=1+1,10.20.30.45,\"Web Browser (Chrome, Windows)\",", lines[1]);
        await Put("/settings", new { MaskIp = true });
        var one = (await Text($"/export?codes={first.Id}")).Trim().Split("\r\n");
        Assert.Contains(",10.20.x.x,", Assert.Single(one.Skip(1)));
        Assert.Equal(2, N((await Get("?action=Export&module=Compliance"))["total"])); // exports of the trail are in the trail
    }

    [Fact]
    public async Task Keeps_the_settings_and_the_schedules()
    {
        var before = await Get("/settings");
        Assert.Equal(("7 years", true, true, false), (S(before["retention"]), (bool)before["alertSecurity"]!, (bool)before["alertFailedLogin"]!, (bool)before["maskIp"]!));
        await Put("/settings", new { Retention = "10 years", AlertSecurity = false });
        var after = await Get("/settings");
        Assert.Equal(("10 years", false, true), (S(after["retention"]), (bool)after["alertSecurity"]!, (bool)after["alertFailedLogin"]!));
        Assert.Equal(["Retention"], Fields(await Put("/settings", new { Retention = "2 days" }, HttpStatusCode.BadRequest)));

        Assert.Equal(["Name", "Recipients"], Fields(await Post("/schedules", new { }, HttpStatusCode.BadRequest)));
        Assert.Equal(["Format", "Frequency", "Recipients"], Fields(await Post("/schedules", new { Name = "X", Recipients = "a@b.example, nobody", Frequency = "Hourly", Format = "Word" }, HttpStatusCode.BadRequest)));
        var added = await Add("/schedules", new { Name = "Weekly report", Frequency = "Monthly", Format = "Excel", Recipients = "a@b.example; c@d.example", Tab = "login", Module = "All", User = "Meera", From = Day(-7), To = Day() });
        Assert.Equal(("ATR-0001", "Weekly report", "Monthly", "Excel", "a@b.example, c@d.example"), (S(added["id"]), S(added["name"]), S(added["frequency"]), S(added["format"]), S(added["recipients"])));
        Assert.Equal(("login", null, "Meera", Day(-7)), (S(added["filters"]!["tab"]), (string?)added["filters"]!["module"], S(added["filters"]!["user"]), S(added["filters"]!["from"])));
        Assert.Equal("Daily", S((await Put("/schedules/atr-0001", new { Name = "Daily report", Frequency = "Daily", Recipients = "a@b.example" }))["frequency"]));
        Assert.Single((await Get("/schedules")).AsArray());
        await Delete("/schedules/ATR-0001");
        await Get("/schedules/ATR-0001", expected: HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Shows_people_only_what_they_may_see()
    {
        var other = await Log("Asset", "AssetRegistration", "Updated", id: "A");
        await Log("Asset", "AssetRegistration", "Updated", "south", 2, id: "own");
        await Get("", "outsider", HttpStatusCode.Forbidden);
        Assert.Equal(2, N((await Get("", "auditor"))["total"]));
        var limited = await Get("", "south");
        Assert.Equal((1, "own"), (N(limited["total"]), S(limited["rows"]![0]!["record"])));
        await Get($"/{other.Id}", "south", HttpStatusCode.NotFound);
        Assert.Equal(1, N((await Get("/summary", "south"))["total"]));
        await Put("/settings", new { MaskIp = true }, HttpStatusCode.Forbidden, "south");
        await Post("/schedules", new { Name = "X", Recipients = "a@b.example" }, HttpStatusCode.Forbidden, "south");
        // Nobody can write to it or delete from it.
        using var post = await Host.RawAsync(HttpMethod.Post, Route, new { });
        using var delete = await Host.RawAsync(HttpMethod.Delete, $"{Route}/{other.Id}");
        Assert.Equal((HttpStatusCode.MethodNotAllowed, HttpStatusCode.MethodNotAllowed), (post.StatusCode, delete.StatusCode));
    }

    [Fact]
    public async Task Clients_dont_see_each_other()
    {
        await Log("Asset", "AssetRegistration", "Updated", id: "one", client: "c1");
        await Log("Asset", "AssetRegistration", "Updated", id: "two", client: "c2", daysAgo: 2);
        await Log("Asset", "AssetRegistration", "Updated", id: "shared", daysAgo: 3);
        var trail = new AuditTrailRepository(Host.Db);
        Assert.Equal(["one", "shared"], (await trail.ListAsync(new TrailQuery("c1"), 0, 10)).Select(e => e.Event.EntityId));
        Assert.Equal(2, (await trail.CountAsync(new TrailQuery("c2"), Clock.Zone, [])).Single().Count);
    }

    [Theory]
    [InlineData("okhttp/4.9", "Mobile App (Android)")]
    [InlineData("Mozilla/5.0 (Macintosh; Intel Mac OS X 14_0) AppleWebKit/605 (KHTML, like Gecko) Version/18.2 Safari/605", "Web Browser (Safari, macOS)")]
    [InlineData("Mozilla/5.0 (Windows NT 10.0) Chrome/131.0 Safari/537 Edg/131.0", "Web Browser (Edge, Windows)")]
    [InlineData("curl/8.0", "curl/8.0")]
    [InlineData(null, null)]
    public void Names_the_device(string? agent, string? device) => Assert.Equal(device, AuditTrailEndpoints.Device(agent));

    [Theory]
    [InlineData("10.20.30.45", "10.20.x.x")]
    [InlineData("2001:db8::1", "2001:db8:x")]
    [InlineData(null, null)]
    public void Masks_the_address(string? ip, string? masked) => Assert.Equal(masked, AuditTrailEndpoints.Mask(ip));
}
