using System.Net;
using System.Text.Json.Nodes;
using A360.AuditCompliance.Api.ComplianceManagement.Shared;
using A360.AuditCompliance.Api.InspectionCompliance;
using A360.AuditCompliance.Domain.InspectionCompliance;
using A360.AuditCompliance.Tests.ComplianceManagement;
using A360.Repository.Sequences;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.AuditCompliance.Tests.InspectionCompliance;

public sealed class InspectionComplianceTests : ComplianceTest
{
    private const string Capa = "/api/audit-compliance/capa-management/corrective-actions";

    protected override string Route => "/api/audit-compliance/inspection-compliance/";

    private string Ins(int n = 1) => $"inspections/INS-{Today.Year}-{n:D4}";

    private object Inspection(int planned = 7, string asset = "AST-1", string type = "Safety", string? location = "North Plant – Hall", string? plan = null) => new
    {
        AssetCode = asset, Type = type, Planned = Day(planned), Location = location, Inspector = "Meera Nair", Plan = plan
    };

    private object Plan(int due, string frequency = "Monthly", string asset = "AST-1") => new { AssetCode = asset, Type = "Statutory", Frequency = frequency, NextDue = Day(due), Location = "North Plant – Hall", Inspector = "Meera Nair" };

    private Task<JsonNode> Submit(string path, params string?[] first) =>
        Put($"{path}/checklist", new { Results = first.Concat(Enumerable.Repeat<string?>("Pass", 12 - first.Length)) });

    private static (string, string) Outcome(JsonNode detail) => (S(detail["inspection"]!["compliance"]), S(detail["inspection"]!["status"]));

    [Fact]
    public async Task Keeps_every_field()
    {
        var added = await Add("inspections", Inspection(asset: "TAG-AST-1"));
        var i = added["inspection"]!;
        Assert.Equal(($"INS-{Today.Year}-0001", "Laptop 1", "AST-1", "Safety", "North Plant – Hall", "North Plant", "Meera Nair", Day(7)),
            (S(i["id"]), S(i["asset"]!["name"]), S(i["asset"]!["id"]), S(i["type"]), S(i["location"]), S(i["site"]), S(i["inspector"]), S(i["planned"])));
        Assert.Equal((null, "Pending", "Scheduled", 12, null), ((string?)i["actual"], S(i["compliance"]), S(i["status"]), N(i["counts"]!["pending"]), (int?)i["compliancePercent"]));
        Assert.Equal("Safety interlocks tested", S(i["checklist"]![11]!["item"]));
        Assert.Equal($"INS-{Today.Year}-0001 scheduled (Safety)", S(added["history"]![0]!["text"]));
        Assert.Equal(["AssetCode", "Planned"], Fields(await Post("inspections", new { }, HttpStatusCode.BadRequest)));
        Assert.Equal(["AssetCode", "Type"], Fields(await Post("inspections", new { AssetCode = "GHOST", Type = "Nope", Planned = Day() }, HttpStatusCode.BadRequest)));

        // Without a place it is where the register has the asset.
        var plain = (await Add("inspections", new { AssetCode = "AST-4", Planned = Day() }))["inspection"]!;
        Assert.Equal(("Safety", "South Plant", null), (S(plain["type"]), S(plain["site"]), (string?)plain["inspector"]));

        var changed = (await Put(Ins(), Inspection(9, "AST-2", "Regulatory")))["inspection"]!;
        Assert.Equal(("Laptop 2", "Regulatory", Day(9), "Logbook signed"), (S(changed["asset"]!["name"]), S(changed["type"]), S(changed["planned"]), S(changed["checklist"]![11]!["item"])));
        await Submit(Ins(), "Fail");
        Assert.Equal(["Type"], Fields(await Put(Ins(), Inspection(), HttpStatusCode.BadRequest)));
        await Delete(Ins());
        await Get(Ins(), expected: HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task The_checklist_decides_the_result()
    {
        await Add("inspections", Inspection());
        await Put($"{Ins()}/checklist", new { Results = new[] { "Pass" } }, HttpStatusCode.BadRequest);
        await Put($"{Ins()}/checklist", new { Results = Enumerable.Repeat("Maybe", 12) }, HttpStatusCode.BadRequest);
        var some = await Submit(Ins(), "Fail", null, "N/A");
        Assert.Equal(("Partial", "In Progress"), Outcome(some));
        Assert.Equal((Day(), 9, 1, 1, 1, 90), (S(some["inspection"]!["actual"]), N(some["inspection"]!["counts"]!["pass"]), N(some["inspection"]!["counts"]!["fail"]), N(some["inspection"]!["counts"]!["na"]),
            N(some["inspection"]!["counts"]!["pending"]), N(some["inspection"]!["compliancePercent"])));
        Assert.Equal(("Non-Compliant", "Action Open"), Outcome(await Submit(Ins(), null, "Pass"))); // null keeps the Fail
        var good = await Submit(Ins());
        Assert.Equal(("Compliant", "Closed"), Outcome(good));
        Assert.Equal("Checklist submitted – Compliant", S(good["history"]!.AsArray()[^1]!["text"]));
        await Put($"{Ins()}/status", new { Status = "Closed" }, HttpStatusCode.Conflict);
        Assert.Equal(("Compliant", "In Progress"), Outcome(await Put($"{Ins()}/status", new { Status = "In Progress" })));
        await Put($"{Ins()}/status", new { Status = "Action Open" }, HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Findings_become_corrective_actions()
    {
        await Add("inspections", Inspection());
        await Submit(Ins(), "Fail", "Fail");
        await Put($"{Ins()}/status", new { Status = "Closed" }, HttpStatusCode.Conflict); // an action first
        var raised = await Post($"{Ins()}/corrective-actions", new { }, HttpStatusCode.Created);
        var capa = $"CAPA-{Today.Year}-0001";
        Assert.Equal((capa, "Open", Day(14)), (S(raised["correctiveActions"]![0]!["id"]), S(raised["correctiveActions"]![0]!["status"]), S(raised["correctiveActions"]![0]!["due"])));
        var action = (await Host.SendAsync(HttpMethod.Get, $"{Capa}/{capa}", null, HttpStatusCode.OK, "boss"))["action"]!;
        Assert.Equal(("Laptop 1 – inspection findings", "Failed: Visual condition of the asset; Nameplate and asset tag legible", "Inspection", "Safety", "Medium", "North Plant"),
            (S(action["title"]), S(action["description"]), S(action["source"]), S(action["category"]), S(action["priority"]), S(action["site"])));
        Assert.Equal($"INS-{Today.Year}-0001", S((await Host.SendAsync(HttpMethod.Get, $"{Capa}/{capa}/related", null, HttpStatusCode.OK, "boss"))["inspection"]!["id"]));

        // One that is deleted no longer counts, one added on the CAPA screen does.
        await Host.SendAsync(HttpMethod.Delete, $"{Capa}/{capa}", null, HttpStatusCode.NoContent, "boss");
        await Put($"{Ins()}/status", new { Status = "Closed" }, HttpStatusCode.Conflict);
        await Host.PostAsync(Capa, new { Title = "T", Description = "D", Priority = "High", Due = Day(3), Asset = "AST-1", RelatedNc = $"ins-{Today.Year}-0001" }, HttpStatusCode.Created, "boss");
        Assert.Equal(("Non-Compliant", "Closed"), Outcome(await Put($"{Ins()}/status", new { Status = "Closed" })));

        var own = await Post($"{Ins()}/corrective-actions", new { Title = "Mine", Priority = "High", Due = Day(2), Owner = "HSE Team", Category = "HSE" }, HttpStatusCode.Created);
        Assert.Equal(["T", "Mine"], own["correctiveActions"]!.AsArray().Select(a => S(a!["title"])));
        Assert.Equal(["Priority"], Fields(await Post($"{Ins()}/corrective-actions", new { Priority = "Huge" }, HttpStatusCode.BadRequest)));
        Assert.Equal(1, N((await Get("findings"))["total"]));
        Assert.Contains($"INS-{Today.Year}-0001,TAG-AST-1 Laptop 1,Visual condition of the asset,CAPA-{Today.Year}-0002 CAPA-{Today.Year}-0003", await Text("findings/export"));
    }

    [Fact]
    public async Task Plans_are_scheduled_and_move_on()
    {
        var p = (await Add("plans", Plan(-40)))["plan"]!;
        Assert.Equal(("PLN-0001", "Laptop 1", "Statutory", "Monthly", Day(-40), "North Plant – Hall", "Meera Nair", "Overdue"),
            (S(p["id"]), S(p["asset"]!["name"]), S(p["type"]), S(p["frequency"]), S(p["nextDue"]), S(p["location"]), S(p["inspector"]), S(p["state"])));
        await Add("plans", Plan(30, "Yearly"));
        await Add("plans", Plan(31, "Weekly"));
        Assert.Equal(["AssetCode", "Frequency", "NextDue"], Fields(await Post("plans", new { }, HttpStatusCode.BadRequest)));
        var list = await Get("plans");
        Assert.Equal((3, 1, 1), (N(list["total"]), N(list["dueNext30Days"]), N(list["overdue"])));
        Assert.Equal("PLN-0003", S((await Get("plans?state=Scheduled"))["rows"]![0]!["id"]));

        await Post("inspections", Inspection(0, "AST-2", plan: "PLN-0001"), HttpStatusCode.BadRequest);
        Assert.Equal("PLN-0001", S((await Add("inspections", Inspection(0, plan: "PLN-0001")))["inspection"]!["plan"]));
        var moved = await Get("plans/PLN-0001");
        Assert.True(DateTime.Parse(S(moved["plan"]!["nextDue"])) > Today);
        Assert.StartsWith($"INS-{Today.Year}-0001 scheduled; next due", S(moved["history"]!.AsArray()[^1]!["text"]));
        await Put("plans/PLN-0003", Plan(3, "Quarterly", "AST-2"));
        Assert.Equal("Quarterly", S((await Get("plans/PLN-0003"))["plan"]!["frequency"]));
        await Delete("plans/PLN-0003");
        Assert.Equal(2, N((await Get("plans"))["total"]));
    }

    [Theory]
    [InlineData("Monthly", "2027-01-31", 31, "2027-01-31", "2027-02-28")]
    [InlineData("Monthly", "2027-02-28", 31, "2027-02-28", "2027-03-31")]
    [InlineData("Weekly", "2027-01-01", 1, "2027-01-20", "2027-01-22")]
    [InlineData("Half-yearly", "2027-05-15", 15, "2027-05-01", "2027-11-15")] // done early
    [InlineData("Yearly", "2024-02-29", 29, "2026-06-01", "2027-02-28")]
    public void A_plan_goes_to_its_next_date(string frequency, string due, int day, string planned, string next)
    {
        var plan = new ComplianceInspectionPlan { Frequency = frequency, NextDue = DateTime.Parse(due), DueDay = day };
        InspectionRules.MoveOn(plan, DateTime.Parse(planned));
        Assert.Equal(DateTime.Parse(next), plan.NextDue);
    }

    [Fact]
    public async Task Is_counted_filtered_and_exported()
    {
        await Add("inspections", Inspection(-1));
        await Add("inspections", Inspection(30));
        await Add("inspections", Inspection(1, "AST-4", "Preventive", "South Plant – Yard"));
        await Add("inspections", Inspection(1));
        await Add("plans", Plan(-2));
        await Submit(Ins(3));
        await Submit(Ins(4), "Fail");
        var summary = await Get("summary");
        Assert.Equal((4, 1, 0, 1, 1, 2, 50d), (N(summary["total"]), N(summary["compliant"]!["count"]), N(summary["inProgress"]!["count"]), N(summary["nonCompliant"]!["count"]), N(summary["dueNext30Days"]), N(summary["overdue"]),
            (double)summary["overallRate"]!));
        Assert.Equal(("Safety", 3, 0, 0), (S(summary["byType"]![0]!["name"]), N(summary["byType"]![0]!["total"]), N(summary["byType"]![0]!["compliant"]), N(summary["byType"]![0]!["percent"])));
        Assert.Equal((2, 1, 1), (summary["byLocation"]!.AsArray().Count, N(summary["monthly"]![5]!["compliant"]), N(summary["monthly"]![5]!["nonCompliant"])));
        Assert.Equal((5, 3), ((await Get("checklists")).AsArray().Count, N((await Get("checklists"))[0]!["used"])));

        foreach (var (query, count) in new[]
        {
            ("status=Scheduled", 2), ("type=Preventive&location=South Plant – Yard", 1), ("inspector=Meera Nair", 4), ("search=tag-ast-4", 1), ("site=South Plant", 1), ("compliance=Non-Compliant", 1),
            ($"from={Day(1)}", 2) // those not performed yet stay
        }) Assert.True(count == N((await Get($"inspections?{query}"))["total"]), query);

        Assert.Equal("Type,Inspections,Compliant,Compliance %\r\nSafety,3,0,0\r\nPreventive,1,1,100\r\n", await Text("inspections/export/by-type"));
        var csv = await Text($"inspections/export?codes=INS-{Today.Year}-0004");
        Assert.Contains($"INS-{Today.Year}-0004,TAG-AST-1,Laptop 1,North Plant – Hall,Safety,{Day(1)},{Day()},Meera Nair,Non-Compliant,Action Open,1,", csv);
        Assert.Equal(1, N((await Import("inspections/import", csv))["failed"]));
        Assert.Equal(1, N((await Import("inspections/import", csv.Replace($"INS-{Today.Year}-0004", "OLD")))["imported"]));
        Assert.Equal(("Pending", "Scheduled"), Outcome(await Get(Ins(5))));
    }

    [Fact]
    public async Task Never_takes_a_number_of_the_Inspection_service()
    {
        using (var scope = Host.Services.CreateScope())
            Assert.Equal(1, await scope.ServiceProvider.GetRequiredService<ISequenceGenerator>().GetNextValueAsync($"inspection.inspection.ins.{Today.Year}")); // as that service does
        Assert.Equal($"INS-{Today.Year}-0002", S((await Add("inspections", Inspection()))["inspection"]!["id"]));
    }

    [Fact]
    public async Task Permissions_sites_and_reminders()
    {
        await Add("inspections", Inspection(7), "auditor");
        await Get("summary", "outsider", HttpStatusCode.Forbidden);
        await Get("options", "auditor");
        await Delete(Ins(), HttpStatusCode.Forbidden, "auditor");
        await Get(Ins(), "south", HttpStatusCode.NotFound);
        await Post($"{Ins()}/corrective-actions", new { }, HttpStatusCode.NotFound, "south");
        Assert.Equal(["AssetCode"], Fields(await Post("inspections", Inspection(), HttpStatusCode.BadRequest, "south")));
        await Put("settings", new { ReminderDays = 91 }, HttpStatusCode.BadRequest);
        Assert.Equal(7, N((await Get("settings"))["reminderDays"]));

        await Add("inspections", Inspection(8));
        await Add("plans", Plan(-1));
        Assert.Equal(2, await RunAsync());
        Assert.Equal(2, await RunAsync());
        await Put("settings", new { ReminderDays = 10 });
        Assert.Equal(3, await RunAsync());
    }

    private async Task<long> RunAsync()
    {
        using (var scope = Host.Services.CreateScope()) await scope.ServiceProvider.GetRequiredService<ComplianceReminders>().RunAsync(default);
        var found = 0L;
        foreach (var name in await (await Host.Db.ListCollectionNamesAsync()).ToListAsync())
            if (name.Contains("outbox", StringComparison.OrdinalIgnoreCase)) found += await Host.Db.GetCollection<BsonDocument>(name).CountDocumentsAsync(new BsonDocument());
        return found;
    }
}
