using System.Net;
using System.Text.Json.Nodes;
using A360.AuditCompliance.Api.ComplianceManagement.Shared;
using A360.AuditCompliance.Tests.ComplianceManagement;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.AuditCompliance.Tests.CapaManagement;

public abstract class CapaTest : ComplianceTest
{
    protected override string Route => "/api/audit-compliance/capa-management/";

    protected string Ca(int n = 1) => $"corrective-actions/CAPA-{Today.Year}-{n:D4}";

    protected string Pa(int n = 1) => $"preventive-actions/PA-{Today.Year}-{n:D4}";

    protected object Corrective(int due = 14, string? status = null, string asset = "AST-1 (Laptop)", string location = "North Plant – Hall", string category = "Calibration") => new
    {
        Title = "Gauge calibration", Description = "Gauge out of calibration", Source = "Audit Finding", Category = category, Priority = "High", Status = status, Due = Day(due), Owner = "Quality Team", Asset = asset,
        Location = location, RelatedNc = "AF-2026-0041", RootCause = "Interval missed"
    };

    protected object Preventive(int due = 30, string? status = "Planned", string location = "North Plant – Hall", string category = "Security") => new
    {
        Title = "Card access", Description = "Fit card access to side doors", Source = "Risk Assessment", Category = category, Priority = "Low", Status = status, Due = Day(due), Owner = "Security Team", Asset = "Doors D3, D4",
        Location = location, Risk = "Unauthorised entry"
    };

    protected static string Status(JsonNode detail) => S(detail["action"]!["status"]);
}

public sealed class CorrectiveActionTests : CapaTest
{
    [Fact]
    public async Task Keeps_every_field()
    {
        var added = await Add("corrective-actions", Corrective());
        var a = added["action"]!;
        Assert.Equal(($"CAPA-{Today.Year}-0001", "Gauge calibration", "Gauge out of calibration", "Audit Finding", "Calibration", "High", "Open"),
            (S(a["id"]), S(a["title"]), S(a["description"]), S(a["source"]), S(a["category"]), S(a["priority"]), S(a["status"])));
        Assert.Equal((Day(14), "Quality Team", "AST-1 (Laptop)", "North Plant – Hall", "North Plant", "AF-2026-0041", "Interval missed", "gauge"),
            (S(a["due"]), S(a["owner"]), S(a["asset"]), S(a["location"]), S(a["site"]), S(a["relatedNc"]), S(a["rootCause"]), S(a["kind"])));
        Assert.Equal([Day(), null, null, null], a["steps"]!.AsArray().Select(s => (string?)s));
        Assert.Equal((Day(), 3, "Pending", null), (S(a["raised"]), a["actions"]!.AsArray().Count, S(a["effectiveness"]), (string?)a["closedOn"]));
        Assert.Equal($"CAPA-{Today.Year}-0001 raised from Audit Finding", S(added["history"]![0]!["text"]));
        Assert.Equal(["Asset", "Description", "Due", "Priority", "Title"], Fields(await Post("corrective-actions", new { }, HttpStatusCode.BadRequest)));
        Assert.Equal(["Category", "Kind", "Owner", "Source"], Fields(await Post("corrective-actions", new
        {
            Title = "T", Description = "D", Priority = "Low", Due = Day(), Asset = "X", Source = "Rumour", Category = "Nope", Kind = "cat", Owner = new string('x', 201)
        }, HttpStatusCode.BadRequest)));

        // The screen's defaults; what a change leaves out of the optional fields stays.
        var plain = (await Add("corrective-actions", new { Title = "T", Description = "D", Priority = "Low", Due = Day(5), Asset = "X" }))["action"]!;
        Assert.Equal(("Non-Conformance", "Safety", "Facilities Team", null, null), (S(plain["source"]), S(plain["category"]), S(plain["owner"]), (string?)plain["relatedNc"], (string?)plain["rootCause"]));
        var changed = (await Put(Ca(), new { Title = "New", Description = "D", Priority = "Low", Due = Day(5), Asset = "X", Location = "South Plant" }))["action"]!;
        Assert.Equal(("New", "AF-2026-0041", "Interval missed", "Audit Finding", "Quality Team", "South Plant", "Open"),
            (S(changed["title"]), S(changed["relatedNc"]), S(changed["rootCause"]), S(changed["source"]), S(changed["owner"]), S(changed["site"]), S(changed["status"])));
        await Delete(Ca());
        await Get(Ca(), expected: HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Goes_step_by_step_and_can_be_reopened()
    {
        await Add("corrective-actions", Corrective());
        Assert.Equal("In Progress", Status(await Put($"{Ca()}/complete-step", new { Step = "Implement" })));
        await Put($"{Ca()}/complete-step", new { Step = "Implement" }, HttpStatusCode.Conflict); // clicked twice
        await Put($"{Ca()}/complete-step");
        var closed = await Put($"{Ca()}/complete-step", new { });
        Assert.Equal(("Closed", Day()), (Status(closed), S(closed["action"]!["closedOn"])));
        Assert.All(closed["action"]!["actions"]!.AsArray(), a => Assert.True((bool)a!["done"]!));
        await Put($"{Ca()}/complete-step", expected: HttpStatusCode.Conflict);
        await Put($"{Ca()}/status", new { Status = "Closed" }, HttpStatusCode.Conflict);

        var open = await Put($"{Ca()}/status", new { Status = "In Progress" });
        Assert.Equal(("In Progress", null, null), (Status(open), (string?)open["action"]!["closedOn"], (string?)open["action"]!["steps"]![3]));
        Assert.Equal("Closed", Status(await Put($"{Ca()}/complete-step", new { Step = "Close" })));
        await Put($"{Ca()}/status", new { Status = "Planned" }, HttpStatusCode.BadRequest); // only for preventive ones
    }

    [Fact]
    public async Task Is_overdue_by_its_date_or_when_said_so()
    {
        await Add("corrective-actions", Corrective(-1));
        Assert.Equal("Overdue", Status(await Get(Ca())));
        await Put($"{Ca()}/status", new { Status = "In Progress" }, HttpStatusCode.Conflict);
        await Put(Ca(), Corrective(-1, "In Progress"), HttpStatusCode.Conflict);
        Assert.Equal("Open", Status(await Put(Ca(), Corrective(5, "Overdue")))); // the form sends the status it was shown
        Assert.Equal("In Progress", Status(await Put(Ca(), Corrective(5, "In Progress"))));

        Assert.Equal("Overdue", Status(await Put($"{Ca()}/status", new { Status = "Overdue" })));
        Assert.Equal("Overdue", Status(await Put(Ca(), Corrective(5, "Overdue"))));
        Assert.Equal("In Progress", Status(await Put($"{Ca()}/status", new { Status = "In Progress" })));
        var closed = await Put(Ca(), Corrective(5, "Closed"));
        Assert.Equal(["Status set to Closed", "CAPA details updated"], closed["history"]!.AsArray().TakeLast(2).Select(h => S(h!["text"])));
        Assert.Equal("Overdue", Status(await Put($"{Ca()}/status", new { Status = "Overdue" })));
        Assert.Null((string?)(await Get(Ca()))["action"]!["closedOn"]);
    }

    [Fact]
    public async Task Plan_evidence_and_effectiveness()
    {
        await Add("corrective-actions", Corrective());
        var plan = (await Post($"{Ca()}/actions", new { Label = "Refit gauge" }))["action"]!["actions"]!.AsArray();
        Assert.Equal((4, "Refit gauge", false), (plan.Count, S(plan[3]!["label"]), (bool)plan[3]!["done"]!));
        Assert.True((bool)(await Put($"{Ca()}/actions/3", new { Done = true }))["action"]!["actions"]![3]!["done"]!);
        await Put($"{Ca()}/actions/4", new { Done = true }, HttpStatusCode.NotFound);
        await Put($"{Ca()}/actions/3", new { }, HttpStatusCode.BadRequest);
        await Post($"{Ca()}/actions", new { Label = " " }, HttpStatusCode.BadRequest);

        var file = (await Post($"{Ca()}/documents", new { Documents = new[] { new { Name = "photo.jpg", Url = "/media/1" }, new { Name = "cert.pdf", Url = "/media/2" } } }))[0]!;
        await Delete($"{Ca()}/documents/{S(file["id"])}", HttpStatusCode.OK);
        var detail = await Get(Ca());
        Assert.Equal(("cert.pdf", 1), (S(Assert.Single(detail["evidence"]!.AsArray())!["name"]), N(detail["action"]!["evidenceCount"])));

        await Put($"{Ca()}/effectiveness", new { Effectiveness = "Maybe" }, HttpStatusCode.BadRequest);
        var reviewed = await Put($"{Ca()}/effectiveness", new { Effectiveness = "Not Effective", Note = "Came back" });
        Assert.Equal(("Not Effective", "Effectiveness reviewed: Not Effective – Came back"), (S(reviewed["action"]!["effectiveness"]), S(reviewed["history"]!.AsArray()[^1]!["text"])));
    }

    [Fact]
    public async Task Is_counted_filtered_and_exported()
    {
        await Add("corrective-actions", Corrective(30));
        await Add("corrective-actions", Corrective(31, category: "Safety", location: "South Plant – Yard", asset: "AST-4"));
        await Add("corrective-actions", Corrective(-3));
        await Add("corrective-actions", Corrective(3));
        await Put($"{Ca(4)}/status", new { Status = "Closed" });
        await Put($"{Ca(4)}/effectiveness", new { Effectiveness = "Effective" });
        await Put($"{Ca(1)}/effectiveness", new { Effectiveness = "Not Effective" }); // not closed, so not counted

        var summary = await Get("corrective-actions/summary");
        Assert.Equal((4, 1, 0, 1, 1, 25d), (N(summary["total"]), N(summary["closed"]!["count"]), N(summary["inProgress"]!["count"]), N(summary["overdue"]!["count"]), N(summary["dueNext30Days"]!["count"]), (double)summary["closed"]!["share"]!));
        Assert.Equal((1, 100d, 1), (N(summary["effectiveness"]!["closed"]), (double)summary["effectiveness"]!["rate"]!, N(summary["effectiveness"]!["results"]![0]!["value"])));
        var top = summary["byCategory"]![0]!;
        Assert.Equal(("Calibration", 3, 1, 2, 100, 33), (S(top["name"]), N(top["total"]), N(top["closed"]), N(top["open"]), N(top["pct"]), N(summary["byCategory"]![1]!["pct"])));
        Assert.Null((double?)(await Get("corrective-actions/summary?site=South Plant"))["effectiveness"]!["rate"]);

        foreach (var (query, count) in new[]
        {
            ("status=Overdue", 1), ("site=South Plant", 1), ("category=Safety&source=Audit Finding&priority=High", 1), ("search=af-2026-0041", 4), ("search=AST-4", 1), ($"from={Day()}&to={Day()}", 4), ($"from={Day(1)}", 0),
            ("effectiveness=Effective&status=Closed", 1), ("status=All", 4)
        }) Assert.True(count == N((await Get($"corrective-actions?{query}"))["total"]), query);

        Assert.StartsWith("CAPA No.,Description,Owner,Due Date,Priority\r\nCAPA-", await Text("corrective-actions/export/overdue"));
        var csv = await Text($"corrective-actions/export?codes=CAPA-{Today.Year}-0003");
        Assert.StartsWith("CAPA No.,Description,Source,Category,Priority,Raised,Due Date,Status,Owner,Asset,Related NC", csv);
        Assert.Equal(2, csv.TrimEnd().Split('\n').Length);
        Assert.Equal(1, N((await Import("corrective-actions/import", csv))["failed"]));
        Assert.Equal(1, N((await Import("corrective-actions/import", csv.Replace($"CAPA-{Today.Year}-0003", "OLD-3")))["imported"]));
        var copy = (await Get(Ca(5)))["action"]!;
        Assert.Equal(("Gauge calibration", "Gauge out of calibration", "Interval missed", Day(-3), Day()), (S(copy["title"]), S(copy["description"]), S(copy["rootCause"]), S(copy["due"]), S(copy["raised"])));
    }

    [Fact]
    public async Task Links_to_its_non_conformance()
    {
        const string compliance = "/api/audit-compliance/compliance-management/non-conformances";
        await Host.PostAsync(compliance, Nc(), HttpStatusCode.Created, "boss");
        await Add("corrective-actions", Corrective());
        Assert.Null((await Get($"{Ca()}/related"))["nonConformance"]);
        await Put(Ca(), new { Title = "T", Description = "D", Priority = "Low", Due = Day(5), Asset = "X", RelatedNc = $"NC-{Today.Year}-0001" });
        Assert.Equal("Extinguisher expired", S((await Get($"{Ca()}/related"))["nonConformance"]!["title"]));
    }
}

public sealed class PreventiveActionTests : CapaTest
{
    [Fact]
    public async Task Keeps_every_field()
    {
        var a = (await Add("preventive-actions", Preventive()))["action"]!;
        Assert.Equal(($"PA-{Today.Year}-0001", "Card access", "Fit card access to side doors", "Risk Assessment", "Security", "Low", "Planned"),
            (S(a["id"]), S(a["title"]), S(a["description"]), S(a["source"]), S(a["category"]), S(a["priority"]), S(a["status"])));
        Assert.Equal((Day(30), "Security Team", "Doors D3, D4", "North Plant – Hall", "Unauthorised entry", "access", "access", 1, 33),
            (S(a["due"]), S(a["owner"]), S(a["asset"]), S(a["location"]), S(a["risk"]), S(a["kind"]), S(a["assetKind"]), N(a["stage"]), N(a["progress"])));
        Assert.Equal([Day(), Day(5), Day(12), Day(30)], a["stepDates"]!.AsArray().Select(S));
        Assert.Equal(["Due", "Priority", "Title"], Fields(await Post("preventive-actions", new { }, HttpStatusCode.BadRequest)));

        var plain = (await Add("preventive-actions", new { Title = "T", Priority = "Low", Due = Day(7) }))["action"]!;
        Assert.Equal(("T", "Audit Finding", "Safety", "Planned", "Facilities Team", null, null, "extinguisher"),
            (S(plain["description"]), S(plain["source"]), S(plain["category"]), S(plain["status"]), S(plain["owner"]), (string?)plain["asset"], (string?)plain["risk"], S(plain["assetKind"])));
        Assert.Equal([Day(), Day(5), Day(7), Day(7)], plain["stepDates"]!.AsArray().Select(S));
        var changed = (await Put(Pa(), new { Title = "New", Priority = "High", Due = Day(40), Status = "Open" }))["action"]!;
        Assert.Equal(("New", "Fit card access to side doors", "Unauthorised entry", null, "Open", Day(40)),
            (S(changed["title"]), S(changed["description"]), S(changed["risk"]), (string?)changed["asset"], S(changed["status"]), S(changed["stepDates"]![3])));
    }

    [Fact]
    public async Task Goes_step_by_step_and_can_be_reopened()
    {
        await Add("preventive-actions", Preventive());
        var first = (await Put($"{Pa()}/complete-step", new { Step = "Plan" }))["action"]!;
        Assert.Equal(("In Progress", 2), (S(first["status"]), N(first["stage"])));
        await Put($"{Pa()}/complete-step");
        var closed = (await Put($"{Pa()}/complete-step"))["action"]!;
        Assert.Equal(("Closed", 4, 100, Day()), (S(closed["status"]), N(closed["stage"]), N(closed["progress"]), S(closed["closedOn"])));
        Assert.Equal(3, N((await Put($"{Pa()}/status", new { Status = "In Progress" }))["action"]!["stage"]));
        var done = (await Add("preventive-actions", Preventive(status: "Closed")))["action"]!;
        Assert.Equal((4, 100), (N(done["stage"]), N(done["progress"])));
        Assert.Equal("Overdue", Status(await Add("preventive-actions", Preventive(status: "Overdue"))));
    }

    [Fact]
    public async Task Reviews_risk_matrix_and_breakdowns()
    {
        await Add("preventive-actions", Preventive(status: "Closed"));
        await Add("preventive-actions", Preventive(status: "Closed", category: "Safety"));
        await Add("preventive-actions", Preventive());
        var result = await Put("preventive-actions/effectiveness", new
        {
            Reviews = new[] { new { Id = $"PA-{Today.Year}-0001", Effectiveness = "Effective" }, new { Id = "GHOST", Effectiveness = "Effective" }, new { Id = $"PA-{Today.Year}-0002", Effectiveness = "?" } }
        });
        Assert.Equal((1, 2), (N(result["done"]), result["failed"]!.AsArray().Count));
        await Put("preventive-actions/effectiveness", new { }, HttpStatusCode.BadRequest);
        var summary = await Get("preventive-actions/summary");
        Assert.Equal(50d, (double)summary["effectiveness"]!["rate"]!);
        Assert.Equal([0, 0, 1], summary["riskMatrix"]!.AsArray().Single(m => S(m!["name"]) == "Security")!["cells"]!.AsArray().Select(N));
        Assert.Equal("Name,Total,Closed,Open\r\nSecurity,2,1,1\r\nSafety,1,1,0\r\n", await Text("preventive-actions/export/by-category"));
        Assert.Equal("Name,Total,Closed,Open\r\nRisk Assessment,3,2,1\r\n", await Text("preventive-actions/export/by-source"));

        var csv = await Text($"preventive-actions/export?codes=PA-{Today.Year}-0003");
        Assert.Contains($"PA-{Today.Year}-0003,Card access,Risk Assessment,Security,Low,{Day(30)},Planned,Security Team,33", csv);
        Assert.Equal(1, N((await Import("preventive-actions/import", csv.Replace($"PA-{Today.Year}-0003", "")))["imported"]));
        var copy = (await Get(Pa(4)))["action"]!;
        Assert.Equal(("Card access", "Fit card access to side doors", "Doors D3, D4", "Unauthorised entry"), (S(copy["title"]), S(copy["description"]), S(copy["asset"]), S(copy["risk"])));
    }
}

public sealed class CapaRulesTests : CapaTest
{
    [Fact]
    public async Task Needs_permission_and_reaches_only_the_own_sites()
    {
        await Add("corrective-actions", Corrective(), "auditor");
        await Get("corrective-actions", "outsider", HttpStatusCode.Forbidden);
        await Get("preventive-actions/options", "auditor");
        await Delete(Ca(), HttpStatusCode.Forbidden, "auditor");
        Assert.Equal(0, N((await Get("corrective-actions", "south"))["total"]));
        await Get(Ca(), "south", HttpStatusCode.NotFound);
        await Put($"{Ca()}/status", new { Status = "Closed" }, HttpStatusCode.NotFound, "south");
        var reviews = await Put("corrective-actions/effectiveness", new { Reviews = new[] { new { Id = $"CAPA-{Today.Year}-0001", Effectiveness = "Effective" } } }, user: "south");
        Assert.Equal(0, N(reviews["done"]));
        Assert.Equal(["Location"], Fields(await Post("corrective-actions", Corrective(), HttpStatusCode.BadRequest, "south")));
        await Add("corrective-actions", Corrective(asset: "AST-4", location: "South Plant"), "south");
        await Put("corrective-actions/settings", new { ReminderDays = 1 }, HttpStatusCode.Forbidden, "south");
    }

    [Fact]
    public async Task Reminds_once_before_and_once_after_the_due_date()
    {
        Assert.Equal((3, 7), (N((await Get("corrective-actions/settings"))["reminderDays"]), N((await Get("preventive-actions/settings"))["reminderDays"])));
        Assert.Equal("CAPA-{year}-####", S((await Get("corrective-actions/settings"))["numbering"]));
        await Put("corrective-actions/settings", new { ReminderDays = 91 }, HttpStatusCode.BadRequest);
        await Add("corrective-actions", Corrective(4));
        await Add("corrective-actions", Corrective(-1));
        await Add("preventive-actions", Preventive(7));
        await Add("preventive-actions", Preventive(2, "Closed"));

        Assert.Equal(2, await RunAsync()); // the overdue one and the preventive one
        Assert.Equal(2, await RunAsync());
        await Put("corrective-actions/settings", new { ReminderDays = 5 });
        Assert.Equal(7, N((await Get("preventive-actions/settings"))["reminderDays"]));
        Assert.Equal(3, await RunAsync());
    }

    private async Task<int> RunAsync()
    {
        using (var scope = Host.Services.CreateScope()) await scope.ServiceProvider.GetRequiredService<ComplianceReminders>().RunAsync(default);
        var found = 0L;
        foreach (var name in await (await Host.Db.ListCollectionNamesAsync()).ToListAsync())
            if (name.Contains("outbox", StringComparison.OrdinalIgnoreCase)) found += await Host.Db.GetCollection<BsonDocument>(name).CountDocumentsAsync(new BsonDocument());
        return (int)found;
    }
}
