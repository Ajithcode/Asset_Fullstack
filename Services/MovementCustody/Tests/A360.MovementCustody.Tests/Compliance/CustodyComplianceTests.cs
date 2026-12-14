using A360.MovementCustody.Api.Compliance;
using A360.MovementCustody.Api.Contracts;
using A360.MovementCustody.Api.Integration;
using A360.MovementCustody.Domain.Entities;
using A360.MovementCustody.Integration.Administration;
using A360.MovementCustody.Integration.Assets;
using A360.MovementCustody.Integration.Availability;
using A360.MovementCustody.Integration.Compliance;
using A360.MovementCustody.Integration.Transfers;
using A360.MovementCustody.Integration.Verification;
using A360.MovementCustody.Repository.Repositories;
using A360.MovementCustody.Tests.Infrastructure;
using A360.Repository.Sequences;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Logging.Abstractions;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.MovementCustody.Tests.Compliance;

[Collection(MongoCollection.Name)]
public sealed class CustodyComplianceTests(MongoFixture mongo)
{
    private sealed record World(
        IMongoDatabase Database, CustodyComplianceService Service, CustodyRecordRepository Records, ICustodyComplianceRepository Compliance,
        CustodyRecord Ups, CustodyRecord Pump, CustodyRecord Camera, CustodyRecord Drill, string SiteId);

    private async Task<World> SetUpAsync()
    {
        var database = mongo.NewDatabase();
        var now = DateTime.UtcNow;
        var site = ObjectId.GenerateNewId();
        await database.GetCollection<BsonDocument>(MongoVerificationSourceReader.Sites).InsertOneAsync(
            new BsonDocument { { "_id", site }, { "site_name", "Riverside Plant" }, { "code", "RSP" } });
        await database.GetCollection<BsonDocument>(MongoVerificationSourceReader.Users).InsertManyAsync(
        [
            new BsonDocument { { "user_id", "USR-1" }, { "name", "Neha Kulkarni" }, { "username", "neha" }, { "status", "Active" }, { "location", "Riverside Plant" }, { "department", "Warehouse" } },
            new BsonDocument { { "user_id", "USR-2" }, { "name", "Aarav Mehta" }, { "username", "aarav" }, { "status", "Suspended" }, { "department", "Logistics" } },
            new BsonDocument { { "user_id", "USR-3" }, { "name", "Vikram Joshi" }, { "username", "vikram" }, { "status", "Active" }, { "location", "Tech Park Office" }, { "department", "Admin" } },
            new BsonDocument { { "user_id", "USR-4" }, { "name", "Rohan Desai" }, { "username", "rohan" }, { "status", "Active" }, { "department", "IT Department" } }
        ]);
        await database.GetCollection<BsonDocument>(MongoTransferSourceReader.Departments).InsertOneAsync(
            new BsonDocument { { "department_name", "Maintenance" }, { "code", "MNT" } });

        var ups = await Seed.AssetAsync(database, "AST-0011", "UPS 100 kVA", siteId: site.ToString());
        var pump = await Seed.AssetAsync(database, "AST-0046", "Fire Pump", siteId: site.ToString());
        var camera = await Seed.AssetAsync(database, "AST-0029", "CCTV Camera - Dome", siteId: site.ToString());
        var drill = await Seed.AssetAsync(database, "AST-0001", "Drill", siteId: site.ToString());
        foreach (var (id, cost) in new[] { (ups, 120000.0), (pump, 5000.0) })
        {
            await database.GetCollection<BsonDocument>("AssetRegistration").UpdateOneAsync(Builders<BsonDocument>.Filter.Eq("_id", ObjectId.Parse(id)),
                Builders<BsonDocument>.Update.Set("purchase_warranty.purchase.purchase_cost", cost));
        }

        var records = new CustodyRecordRepository(database);
        HandoverEvidence Complete() => new() { SenderSignatureUrl = "https://media/s.png", ReceiverSignatureUrl = "https://media/r.png", PhotoUrls = ["https://media/p.png"] };
        async Task<CustodyRecord> RecordAsync(string number, string asset, Custodian custodian, DateTime at, bool acknowledged,
            DateTime? due = null, HandoverEvidence? evidence = null)
        {
            var record = new CustodyRecord
            {
                CustodyNumber = number, AssetId = asset, AssetName = number, Custodian = custodian, CheckedOutAt = at, Acknowledged = acknowledged,
                AcknowledgedAt = acknowledged ? at.AddHours(1) : null, ExpectedReturnDate = due, HandoverEvidence = evidence,
                CustodyType = due is null ? "Permanent" : "Temporary", Status = CustodyStatus.CheckedOut
            };
            return await records.CreateAsync(record);
        }

        Custodian Person(string id, string name, string department) =>
            new() { CustodianType = "Employee", CustodianId = id, CustodianName = name, DepartmentName = department };
        var upsRecord = await RecordAsync("CUS-1", ups, Person("USR-1", "Neha Kulkarni", "Warehouse"), now.AddDays(-3), false);
        var pumpRecord = await RecordAsync("CUS-2", pump, Person("USR-2", "Aarav Mehta", "Logistics"), now.AddDays(-5), true, now.AddDays(-2), Complete());
        var cameraRecord = await RecordAsync("CUS-3", camera, Person("USR-3", "Vikram Joshi", "Admin"), now.AddDays(-200), true);
        var drillRecord = await RecordAsync("CUS-4", drill, new Custodian { CustodianType = "Department", CustodianName = "Maintenance" },
            now.AddHours(-1), true, evidence: Complete());
        // A returned record outside every window is ignored.
        var old = await RecordAsync("CUS-0", pump, Person("USR-1", "Neha Kulkarni", "Warehouse"), now.AddDays(-400), false);
        old.Status = CustodyStatus.Returned;
        await records.UpdateAsync(old.Id, old);

        var exceptions = new MovementCustodyExceptionRepository(database);
        await exceptions.CreateAsync(new MovementCustodyException
        {
            ExceptionNumber = "EX-0007", ExceptionType = "Missing Asset", AssetId = camera, Title = "Not seen at verification", SourceModule = "Tracking",
            DedupeKey = "x", Active = true, Status = MovementCustodyExceptionStatus.Open, DetectedAt = now, LastDetectedAt = now
        });

        foreach (var name in new[] { AvailabilityGuard.LockCollection, "asset_movements" })
        {
            try { await database.CreateCollectionAsync(name); } catch (MongoCommandException) { }
        }

        var compliance = new CustodyComplianceRepository(database);
        await compliance.CreateIndexesAsync();
        var catalog = new MongoAssetCatalog(database);
        var guard = new AvailabilityGuard(mongo.Client, database, [new AssetLifecycleRule(catalog)],
            new AvailabilityGuardSettings { RequireTransactions = true }, NullLogger<AvailabilityGuard>.Instance);
        var integration = new MovementCustodyIntegration(guard, new MongoPolicyProvider(database), new MongoMasterListProvider(database), catalog,
            new NumberingService(database, new MongoSequenceGenerator(database)));
        var service = new CustodyComplianceService(compliance, records, new TemporaryTransferRepository(database), exceptions, integration,
            new MongoComplianceSourceReader(database), new MongoVerificationSourceReader(database), new MongoTransferSourceReader(database),
            new CustodyComplianceSettings(), new FakeCurrentUser(), new RecordingEventLogger());
        return new World(database, service, records, compliance, upsRecord, pumpRecord, cameraRecord, drillRecord, site.ToString());
    }

    private static int StatusOf(IResult result) => ((IStatusCodeHttpResult)result).StatusCode ?? 200;

    private static T ValueOf<T>(IResult result) => (T)((IValueHttpResult)result).Value!;

    private static IDictionary<string, string[]> ErrorsOf(IResult result) =>
        (result as ProblemHttpResult)?.ProblemDetails is HttpValidationProblemDetails details ? details.Errors : new Dictionary<string, string[]>();

    private static async Task<List<ComplianceViolationResponse>> ViolationsAsync(World world, string? status = null, string? rule = null,
        string? severity = null, string? department = null) =>
        ValueOf<List<ComplianceViolationResponse>>(await world.Service.ListViolationsAsync(
            new ComplianceViolationFilter(null, status, rule, severity, null, department, null, null), default));

    [Fact]
    public async Task Run_checks_every_rule_against_the_source_modules()
    {
        var world = await SetUpAsync();

        var run = ValueOf<ComplianceRunResponse>(await world.Service.RunAsync(null, default));

        Assert.Equal(8, run.Opened);
        var byRule = run.Rules.ToDictionary(rule => rule.Code);
        Assert.Equal((3, 1, 66.7), (byRule["CR-01"].AssetsChecked, byRule["CR-01"].Violations, byRule["CR-01"].Compliance));
        Assert.Equal((4, 1, 75.0), (byRule["CR-02"].AssetsChecked, byRule["CR-02"].Violations, byRule["CR-02"].Compliance));
        Assert.Equal((1, 1), (byRule["CR-03"].AssetsChecked, byRule["CR-03"].Violations));
        Assert.Equal((3, 1), (byRule["CR-04"].AssetsChecked, byRule["CR-04"].Violations));
        Assert.Equal((1, 1), (byRule["CR-05"].AssetsChecked, byRule["CR-05"].Violations));
        Assert.Equal((3, 1), (byRule["CR-06"].AssetsChecked, byRule["CR-06"].Violations));
        Assert.Equal((2, 1), (byRule["CR-07"].AssetsChecked, byRule["CR-07"].Violations));
        Assert.Equal((4, 1), (byRule["CR-08"].AssetsChecked, byRule["CR-08"].Violations));
        Assert.Equal(Math.Round(new[] { 66.7, 75, 0, 66.7, 0, 66.7, 50, 75 }.Average(), 1), run.Score);

        var violations = await ViolationsAsync(world);
        Assert.Equal(8, violations.Count);
        Assert.All(violations, violation => Assert.Matches(@"^CC-10\d\d$", violation.ViolationNumber));
        Assert.Equal(ComplianceSeverity.High, violations[0].Severity); // most severe first
        var subjects = violations.ToLookup(violation => violation.RuleCode, violation => violation.SubjectNumber);
        Assert.Equal(["CUS-1"], subjects["CR-01"]);
        Assert.Equal(["CUS-2"], subjects["CR-02"]);
        Assert.Equal(["CUS-2"], subjects["CR-03"]);
        Assert.Equal(["CUS-1"], subjects["CR-04"]);
        Assert.Equal(["CUS-1"], subjects["CR-05"]);
        Assert.Equal(["CUS-3"], subjects["CR-06"]);
        Assert.Equal(["CUS-3"], subjects["CR-07"]);
        Assert.Equal(["CUS-3"], subjects["CR-08"]);
        var dual = violations.Single(violation => violation.RuleCode == "CR-05");
        Assert.Equal(("AST-0011", "UPS 100 kVA", "Riverside Plant", "Warehouse"), (dual.AssetCode, dual.AssetName, dual.SiteName, dual.Department));
        Assert.Contains("120,000", dual.Details);
        Assert.Contains("Suspended", violations.Single(violation => violation.RuleCode == "CR-02").Details);
        Assert.Contains("EX-0007", violations.Single(violation => violation.RuleCode == "CR-08").Details);
        Assert.Contains("Tech Park Office", violations.Single(violation => violation.RuleCode == "CR-07").Details);

        var dashboard = ValueOf<ComplianceDashboardResponse>(await world.Service.DashboardAsync(null, default));
        Assert.Equal((8, 8, run.Score, 98.0), (dashboard.RulesEnabled, dashboard.RulesTotal, dashboard.Score, dashboard.Target));
        Assert.NotNull(dashboard.LastCheckedAt);
        Assert.Equal(4, dashboard.ActiveCustodyRecords);
        Assert.Equal(25.0, dashboard.CustodyCompliance); // only the drill has no open violation
        Assert.Equal((1, 1, 1, 1, 1), (dashboard.UnacknowledgedHandovers, dashboard.InvalidCustodians, dashboard.OverdueReturns,
            dashboard.OpenDiscrepancies, dashboard.MissingEvidence));

        // A second run keeps the same violations.
        var again = ValueOf<ComplianceRunResponse>(await world.Service.RunAsync(null, default));
        Assert.Equal((0, 0, 8), (again.Opened, again.Resolved, again.OpenTotal));
        Assert.Equal(violations.Select(v => v.ViolationNumber).Order(), (await ViolationsAsync(world)).Select(v => v.ViolationNumber).Order());
    }

    [Fact]
    public async Task Fixing_the_record_resolves_its_violations()
    {
        var world = await SetUpAsync();
        await world.Service.RunAsync(null, default);

        var evidence = await world.Service.RecordEvidenceAsync(world.Ups.Id, new HandoverEvidenceRequest("https://media/s.png", null, ["https://media/p1.png"], "Mobile"), default);
        Assert.Equal(200, StatusOf(evidence));
        Assert.Contains(await ViolationsAsync(world, rule: "CR-04"), violation => violation.SubjectId == world.Ups.Id); // receiver signature still missing
        await world.Service.RecordEvidenceAsync(world.Ups.Id, new HandoverEvidenceRequest(ReceiverSignatureUrl: "https://media/r.png"), default);
        Assert.Empty(await ViolationsAsync(world, rule: "CR-04"));
        Assert.Contains("Evidence", ErrorsOf(await world.Service.RecordEvidenceAsync(world.Ups.Id, new HandoverEvidenceRequest(), default)).Keys);

        Assert.Contains("UserId", ErrorsOf(await world.Service.SetSecondaryCustodianAsync(world.Ups.Id, new SecondaryCustodianRequest("USR-1"), default)).Keys);
        Assert.Contains("UserId", ErrorsOf(await world.Service.SetSecondaryCustodianAsync(world.Ups.Id, new SecondaryCustodianRequest("aarav"), default)).Keys);
        Assert.Equal(200, StatusOf(await world.Service.SetSecondaryCustodianAsync(world.Ups.Id, new SecondaryCustodianRequest("rohan"), default)));
        Assert.Equal("Rohan Desai", (await world.Records.GetByIdAsync(world.Ups.Id))!.SecondaryCustodian!.CustodianName);
        Assert.Empty(await ViolationsAsync(world, rule: "CR-05"));

        Assert.Contains("Condition", ErrorsOf(await world.Service.ConfirmAsync(world.Camera.Id, new CustodyConfirmationRequest(null), default)).Keys);
        Assert.Equal(200, StatusOf(await world.Service.ConfirmAsync(world.Camera.Id, new CustodyConfirmationRequest("Good"), default)));
        Assert.Empty(await ViolationsAsync(world, rule: "CR-06"));

        // Acknowledged on Custody Management → the next check resolves CR-01.
        var ups = (await world.Records.GetByIdAsync(world.Ups.Id))!;
        ups.Acknowledged = true;
        ups.AcknowledgedAt = DateTime.UtcNow;
        await world.Records.UpdateAsync(ups.Id, ups);
        var run = ValueOf<ComplianceRunResponse>(await world.Service.RunAsync(null, default));
        Assert.Equal((0, 1, 4), (run.Opened, run.Resolved, run.OpenTotal));
        var resolved = Assert.Single(await ViolationsAsync(world, status: "Resolved", rule: "CR-01"));
        Assert.True(resolved.AutoResolved);
        Assert.Equal("system", resolved.ResolvedBy);
        Assert.Equal(4, (await world.Service.RunAsync(null, default) is var next ? ValueOf<ComplianceRunResponse>(next).OpenTotal : 0));
    }

    [Fact]
    public async Task Violations_are_worked_and_rules_configured()
    {
        var world = await SetUpAsync();
        await world.Service.RunAsync(null, default);
        var violation = (await ViolationsAsync(world, rule: "cr-03")).Single();

        var acknowledged = ValueOf<ComplianceViolationResponse>(await world.Service.AcknowledgeAsync(violation.Id, null, default));
        Assert.Equal(ComplianceViolationStatus.Acknowledged, acknowledged.Status);
        Assert.Equal(409, StatusOf(await world.Service.AcknowledgeAsync(violation.Id, null, default)));
        Assert.Contains("Resolution", ErrorsOf(await world.Service.ResolveAsync(violation.Id, new ResolveViolationRequest(" "), default)).Keys);
        var resolved = ValueOf<ComplianceViolationResponse>(await world.Service.ResolveAsync(violation.Id, new ResolveViolationRequest("Asset collected"), default));
        Assert.Equal((ComplianceViolationStatus.Resolved, false), (resolved.Status, resolved.AutoResolved));
        Assert.Equal(7, (await ViolationsAsync(world)).Count);
        Assert.Equal(8, (await ViolationsAsync(world, status: "All")).Count);
        Assert.Single(await ViolationsAsync(world, department: "logistics"));
        Assert.Equal(4, (await ViolationsAsync(world, severity: "High")).Count);

        // Still overdue → the next check opens a new one.
        await world.Service.RunAsync(null, default);
        var reopened = (await ViolationsAsync(world, rule: "CR-03")).Single();
        Assert.NotEqual(violation.ViolationNumber, reopened.ViolationNumber);

        Assert.Contains("Severity", ErrorsOf(await world.Service.UpdateRuleAsync("CR-07", new UpdateComplianceRuleRequest("Urgent"), null, default)).Keys);
        Assert.Equal(404, StatusOf(await world.Service.UpdateRuleAsync("CR-99", new UpdateComplianceRuleRequest(Enabled: false), null, default)));
        var rule = ValueOf<ComplianceRuleResponse>(await world.Service.UpdateRuleAsync("CR-07", new UpdateComplianceRuleRequest("Critical", false), null, default));
        Assert.Equal(("Critical", false, 0), (rule.Severity, rule.Enabled, rule.Violations));
        var threshold = ValueOf<ComplianceRuleResponse>(await world.Service.UpdateRuleAsync("CR-05", new UpdateComplianceRuleRequest(ValueThreshold: 150000), null, default));
        Assert.Equal("Assets ≥ INR 150,000", threshold.Scope);

        var run = ValueOf<ComplianceRunResponse>(await world.Service.RunAsync(null, default));
        Assert.Equal(2, run.Resolved); // CR-07 disabled, CR-05 no longer applies
        Assert.Equal("Rule disabled", (await ViolationsAsync(world, status: "Resolved", rule: "CR-07")).Single().Resolution);
        var dashboard = ValueOf<ComplianceDashboardResponse>(await world.Service.DashboardAsync(null, default));
        Assert.Equal(7, dashboard.RulesEnabled);
        Assert.Equal(0, dashboard.LocationMismatches);
    }

    [Fact]
    public async Task Breakdowns_trend_and_export()
    {
        var world = await SetUpAsync();
        await world.Service.RunAsync(null, default);

        var departments = ValueOf<List<DepartmentComplianceResponse>>(await world.Service.ByDepartmentAsync(null, null, default));
        Assert.Equal(4, departments.Count);
        Assert.Equal(new DepartmentComplianceResponse("Maintenance", 1, 0, 100), departments[^1]);
        Assert.Equal(3, departments.Single(row => row.Department == "Admin").Open);
        Assert.Empty(ValueOf<List<DepartmentComplianceResponse>>(await world.Service.ByDepartmentAsync(null, ObjectId.GenerateNewId().ToString(), default)));

        var custodians = ValueOf<List<CustodianComplianceResponse>>(await world.Service.ByCustodianAsync(null, null, null, 10, default));
        Assert.Equal(3, custodians.Count); // only custodians with open violations
        Assert.Equal(1, custodians[0].Rank);
        Assert.True(custodians.Single(row => row.CustodianName == "Aarav Mehta").Inactive);
        Assert.Equal("Riverside Plant", custodians[0].SiteName);

        var trend = ValueOf<ComplianceTrendResponse>(await world.Service.TrendAsync(null, null, default));
        Assert.Equal(6, trend.Points.Count);
        Assert.True(trend.Points[^1].MonthToDate);
        Assert.NotNull(trend.Points[^1].Score);
        Assert.Null(trend.Points[0].Score);

        var csv = await world.Service.ExportAsync("violations", new ComplianceViolationFilter(null, null, null, null, null, null, null, null), default);
        var file = Assert.IsType<FileContentHttpResult>(csv);
        var text = System.Text.Encoding.UTF8.GetString(file.FileContents.ToArray());
        Assert.StartsWith("﻿Violation ID,Asset", text);
        Assert.Equal(9, text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
        Assert.IsType<FileContentHttpResult>(await world.Service.ExportAsync("rules", new(null, null, null, null, null, null, null, null), default));
        Assert.Equal(400, StatusOf(await world.Service.ExportAsync("pdf", new(null, null, null, null, null, null, null, null), default)));

        var options = ValueOf<ComplianceOptionsResponse>(await world.Service.OptionsAsync(null, default));
        Assert.Equal(["Riverside Plant"], options.Sites.Select(item => item.Name));
        Assert.Equal(["Admin", "Logistics", "Maintenance", "Warehouse"], options.Departments);
        Assert.Equal(8, options.Rules.Count);
    }
}
