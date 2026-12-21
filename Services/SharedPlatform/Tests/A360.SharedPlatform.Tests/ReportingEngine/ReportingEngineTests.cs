using System.Text;
using A360.Repository.Sequences;
using A360.Security;
using A360.SharedPlatform.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Tests.ReportingEngine;

[Collection(MongoCollection.Name)]
public sealed class ReportingEngineTests(MongoFixture mongo)
{
    private const string Custody = "Movement & Custody";

    private static PlatformCaller Person(string name, CallerScope? scope = null, params (string Module, string[] Actions)[] modules) =>
        new(new PlatformActor(name, [$"u-{name.ToLowerInvariant()}", name.ToLowerInvariant()], ["Staff"], false, false),
            new CallerAccess(null, false, modules.Select(m => new ModuleAccess(m.Module, m.Actions.ToList())).ToList(), ["Staff"], scope), "c1", "t1");

    // Mira: reporting admin; Ben: may view custody data only; Sam: custody view limited to site S1; Omar: nothing.
    private static readonly PlatformCaller Mira = Person("Mira", null,
        (PlatformAccess.PermissionModule, [A360Actions.View, A360Actions.Create, A360Actions.Edit, A360Actions.Delete]), (Custody, [A360Actions.View, "export"]));
    private static readonly PlatformCaller Ben = Person("Ben", null, (Custody, [A360Actions.View]));
    private static readonly PlatformCaller Sam = Person("Sam", new CallerScope(["S1"], null), (Custody, [A360Actions.View, "export"]));
    private static readonly PlatformCaller Omar = Person("Omar");
    private static readonly PlatformCaller Lena = Person("Lena", null, (PlatformAccess.PermissionModule, [A360Actions.View]));

    private sealed class Harness
    {
        public required IMongoDatabase Database { get; init; }
        public required ReportService Reports { get; init; }
        public required DashboardService Dashboards { get; init; }
        public required ExportService Exports { get; init; }
    }

    private async Task<Harness> HarnessAsync()
    {
        var database = mongo.NewDatabase();
        var settings = new ReportingEngineSettings { TimeZone = "UTC" };
        var runner = new ReportRunner(new ReportDataReader(database), settings);
        var reports = new ReportDefinitionRepository(database);
        var dashboards = new ReportDashboardRepository(database);
        await reports.CreateIndexesAsync();
        await dashboards.CreateIndexesAsync();
        var numbers = new ReportingNumbers(new NumberingService(database, new MongoSequenceGenerator(database)));
        var service = new ReportService(reports, dashboards, runner, numbers, settings);

        using var provider = new ServiceCollection().AddSingleton(reports).AddSingleton(dashboards).AddSingleton(runner)
            .AddSingleton(new ReportTemplateRepository(database)).AddSingleton(new ReportKpiRepository(database)).AddSingleton(new LibraryWidgetRepository(database))
            .BuildServiceProvider();
        await StandardReportingSeeder.SeedAsync(provider, default);
        await StandardReportingSeeder.SeedAsync(provider, default); // twice: replaces, no duplicates
        await SeedDataAsync(database);
        return new Harness
        {
            Database = database, Reports = service, Dashboards = new DashboardService(dashboards, reports, runner, numbers),
            Exports = new ExportService(service, runner, new ReportExportRepository(database), settings)
        };
    }

    private static async Task SeedDataAsync(IMongoDatabase database)
    {
        var now = DateTime.UtcNow;
        BsonDocument Custody(string number, string client, string custodian, string department, string status, double dueInDays, bool deleted = false) => new()
        {
            { "client_id", client }, { "is_deleted", deleted }, { "status", status }, { "custody_number", number }, { "asset_tag", "T-" + number },
            { "asset_name", "Laptop " + number }, { "custodian", new BsonDocument { { "custodian_name", custodian }, { "department_name", department } } },
            { "checked_out_at", now.AddDays(-10) }, { "expected_return_date", now.AddDays(dueInDays) }
        };
        await database.GetCollection<BsonDocument>("custody_records").InsertManyAsync(
        [
            Custody("CR-1", "c1", "=HYPERLINK(\"http://x\")", "Ops", "Checked Out", -3),
            Custody("CR-2", "c1", "=HYPERLINK(\"http://x\")", "Ops", "Checked Out", 5),
            Custody("CR-3", "c1", "Ben", "QA", "Checked Out", -1),
            Custody("CR-4", "c1", "Ben", "QA", "Returned", -20),
            Custody("CR-5", "c2", "Other client", "Ops", "Checked Out", -3),
            Custody("CR-6", "c1", "Deleted", "Ops", "Checked Out", -3, deleted: true)
        ]);

        BsonDocument Movement(string number, string requested, string status, string from, string to, params string[] tags) => new()
        {
            { "client_id", "c1" }, { "is_deleted", false }, { "status", status }, { "movement_number", number }, { "title", "Move " + number },
            { "requested_at", DateTime.Parse(requested + "T10:00:00Z").ToUniversalTime() },
            { "from_location", new BsonDocument { { "site_id", from }, { "site_name", "Site " + from } } },
            { "to_location", new BsonDocument { { "site_id", to }, { "site_name", "Site " + to } } },
            { "assets", new BsonArray(tags.Select(t => new BsonDocument("asset_tag", t))) }
        };
        await database.GetCollection<BsonDocument>("asset_movements").InsertManyAsync(
        [
            Movement("MV-1", "2026-10-15", "Received", "S1", "S2", "T-1"),
            Movement("MV-2", "2026-11-03", "In Transit", "S2", "S3", "T-2", "T-3"),
            Movement("MV-3", "2026-11-20", "Received", "S3", "S4", "T-4")
        ]);

        await database.GetCollection<BsonDocument>("platform_documents").InsertManyAsync(
        [
            new BsonDocument { { "client_id", "c1" }, { "is_deleted", false }, { "code", "DOC-1" }, { "title", "Open policy" }, { "visibility", "Everyone" },
                { "access_keys", new BsonArray { "user:u-mira" } }, { "expires_on", now.AddDays(10) } },
            new BsonDocument { { "client_id", "c1" }, { "is_deleted", false }, { "code", "DOC-2" }, { "title", "Secret contract" }, { "visibility", "Restricted" },
                { "access_keys", new BsonArray { "user:u-mira" } }, { "expires_on", now.AddDays(10) } }
        ]);
    }

    private static async Task<int> StatusOf(Func<Task> action) => (await Assert.ThrowsAsync<PlatformException>(action)).StatusCode;

    private static List<object?> Column(ReportResult result, string key) => result.Rows.Select(r => r[key]).ToList();

    private static SaveReportCommand Movements(params string[] groupBy) =>
        new(Name: "Movements", Source: "asset-movements", GroupBy: groupBy.ToList(), Measures: [new ReportMeasure { Function = ReportFunctions.Count }]);

    [Fact]
    public async Task Standard_custody_reports_see_only_the_callers_client_and_live_rows()
    {
        var h = await HarnessAsync();
        var list = await h.Reports.SearchAsync(ReportKinds.Standard, null, null, null, Ben, default);
        Assert.Equal(35, list.Count);
        Assert.True(list.Single(r => r.Report.Code == "STD-001").CanRun);
        Assert.False(list.Single(r => r.Report.Code == "STD-015").CanRun); // documents: Shared Platform view needed
        Assert.False(list.Single(r => r.Report.Code == "STD-001").CanExport);

        var overdue = await h.Reports.RunAsync("STD-002", null, new RunOptions(IncludeTotal: true), Ben, default);
        Assert.Equal(["CR-1", "CR-3"], Column(overdue, "custodyNumber"));
        Assert.Equal(2, overdue.Total);
        Assert.Equal([3], Column(await h.Reports.RunAsync("std-012", null, new RunOptions(), Ben, default), "count"));

        var byCustodian = await h.Reports.RunAsync("STD-003", null, new RunOptions(), Ben, default);
        Assert.Equal([2, 1], Column(byCustodian, "count"));
        Assert.Equal(["group", "measure"], byCustodian.Columns.Select(c => c.Role));

        var register = await h.Reports.RunAsync("STD-001", new Dictionary<string, string?> { ["department"] = "qa" }, new RunOptions(), Ben, default);
        Assert.Equal(["CR-3"], Column(register, "custodyNumber"));
        Assert.Equal(403, await StatusOf(() => h.Reports.RunAsync("STD-001", null, new RunOptions(), Omar, default)));
        Assert.Equal(404, await StatusOf(() => h.Reports.RunAsync("STD-999", null, new RunOptions(), Ben, default)));
    }

    [Fact]
    public async Task Parameters_date_buckets_and_site_scope_shape_movement_reports()
    {
        var h = await HarnessAsync();
        var november = new Dictionary<string, string?> { ["from"] = "2026-11-01", ["to"] = "2026-11-30" };
        Assert.Equal(["MV-3", "MV-2"], Column(await h.Reports.RunAsync("STD-004", november, new RunOptions(), Mira, default), "movementNumber"));
        Assert.Equal(["MV-2"], Column(await h.Reports.RunAsync("STD-004", new Dictionary<string, string?>(november) { ["assetTag"] = "t-3" }, new RunOptions(), Mira, default),
            "movementNumber"));
        Assert.Contains("is not a date", (await Assert.ThrowsAsync<PlatformException>(() =>
            h.Reports.RunAsync("STD-004", new Dictionary<string, string?> { ["from"] = "yesterday" }, new RunOptions(), Mira, default))).Message);

        var monthly = await h.Reports.PreviewAsync(Movements("requestedAt:month"), null, false, Mira, default);
        Assert.Equal(["2026-10", "2026-11"], Column(monthly, "requestedAt_month"));
        Assert.Equal([1, 2], Column(monthly, "count"));
        Assert.Equal(["2026-Q4"], Column(await h.Reports.PreviewAsync(Movements("requestedAt:quarter"), null, false, Mira, default), "requestedAt_quarter"));

        var scoped = await h.Reports.PreviewAsync(new SaveReportCommand(Name: "x", Source: "asset-movements", Columns: [new ReportColumn { Field = "movementNumber" }]),
            null, false, Sam, default);
        Assert.Equal(["MV-1"], Column(scoped, "movementNumber"));

        // Values are matched literally, never as patterns or operators.
        var literal = new SaveReportCommand(Name: "x", Source: "asset-movements", Columns: [new ReportColumn { Field = "movementNumber" }],
            Filters: [new ReportFilter { Field = "title", Operator = ReportOperators.Contains, Value = ".*" }]);
        Assert.Empty((await h.Reports.PreviewAsync(literal, null, false, Mira, default)).Rows);
        Assert.Contains("not a field", (await Assert.ThrowsAsync<PlatformException>(() => h.Reports.PreviewAsync(
            literal with { Columns = [new ReportColumn { Field = "$where" }] }, null, false, Mira, default))).Message);
        Assert.Equal(400, await StatusOf(() => h.Reports.PreviewAsync(Movements("assetTags"), null, false, Mira, default)));
        Assert.Equal(400, await StatusOf(() => h.Reports.PreviewAsync(Movements("status") with
        {
            Measures = [new ReportMeasure { Function = ReportFunctions.Sum, Field = "title" }]
        }, null, false, Mira, default)));
    }

    [Fact]
    public async Task Custom_reports_are_private_until_shared_and_standard_ones_are_copied_to_change()
    {
        var h = await HarnessAsync();
        var mine = await h.Reports.CreateAsync(Movements("status") with { Name = "My movements" }, Ben, default);
        Assert.Equal(("RPT-0001", ReportVisibility.Private, ReportKinds.Custom), (mine.Code, mine.Visibility, mine.Kind));
        Assert.Equal(404, await StatusOf(() => h.Reports.GetAsync(mine.Id, Mira, default)));
        Assert.Equal(403, await StatusOf(() => h.Reports.UpdateAsync(mine.Id, new SaveReportCommand(Visibility: ReportVisibility.Shared), Ben, default)));
        Assert.Equal(400, await StatusOf(() => h.Reports.CreateAsync(Movements("status") with { Name = "x", Code = "STD-100" }, Mira, default)));
        Assert.Equal(403, await StatusOf(() => h.Reports.CreateAsync(Movements("status") with { Name = "x" }, Omar, default)));

        var shared = await h.Reports.CreateAsync(Movements("status") with { Name = "Team movements", Code = "team-moves", Visibility = ReportVisibility.Shared }, Mira, default);
        Assert.Equal("TEAM-MOVES", shared.Code);
        Assert.Equal(403, await StatusOf(() => h.Reports.UpdateAsync(shared.Id, new SaveReportCommand(Name: "Mine now"), Ben, default)));
        Assert.Equal(409, await StatusOf(() => h.Reports.UpdateAsync(shared.Id, new SaveReportCommand(Revision: 7), Mira, default)));
        Assert.Equal("Moves by status", (await h.Reports.UpdateAsync(shared.Id, new SaveReportCommand(Name: "Moves by status", Revision: shared.Revision), Mira, default)).Name);

        var standard = await h.Reports.GetAsync("STD-003", Ben, default);
        Assert.Equal(409, await StatusOf(() => h.Reports.UpdateAsync(standard.Id, new SaveReportCommand(Name: "x"), Mira, default)));
        var copy = await h.Reports.CopyAsync("STD-003", null, null, Ben, default);
        Assert.Equal(("RPT-0002", "STD-003", "Assets in custody by custodian (copy)"), (copy.Code, copy.CopiedFrom, copy.Name));
        Assert.Equal([2, 1], Column(await h.Reports.RunAsync(copy.Code, null, new RunOptions(), Ben, default), "count"));

        await h.Dashboards.CreateAsync(new SaveDashboardCommand(Name: "Mine", Widgets: [new DashboardWidget { ReportCode = copy.Code }]), Ben, default);
        Assert.Equal(409, await StatusOf(() => h.Reports.DeleteAsync(copy.Id, false, Ben, default)));
        await h.Reports.DeleteAsync(copy.Id, true, Ben, default);
        Assert.Equal(404, await StatusOf(() => h.Reports.GetAsync(copy.Code, Ben, default)));
    }

    [Fact]
    public async Task Dashboards_show_each_widget_or_say_why_not()
    {
        var h = await HarnessAsync();
        var overview = await h.Dashboards.DataAsync("STD-DSH-001", new Dictionary<string, string?>(), null, Ben, default);
        var kpis = overview.Widgets.Where(w => w.Type == ReportChartTypes.Kpi).ToDictionary(w => w.Key, w => w.Value);
        Assert.Equal(3, kpis["inCustody"]);
        Assert.Equal(2, kpis["overdue"]);
        Assert.Equal(0, kpis["exceptions"]);
        Assert.All(overview.Widgets, w => Assert.Null(w.Error));
        Assert.Equal(ReportChartTypes.HorizontalBar, overview.Widgets.Single(w => w.Key == "byCustodian").Type);

        var documents = await h.Dashboards.DataAsync("STD-DSH-002", new Dictionary<string, string?>(), null, Ben, default);
        Assert.All(documents.Widgets, w => Assert.Equal(403, w.ErrorStatus));

        var mine = await h.Reports.CreateAsync(Movements("status") with { Name = "Private" }, Mira, default);
        Assert.Contains("is private", (await Assert.ThrowsAsync<PlatformException>(() => h.Dashboards.CreateAsync(new SaveDashboardCommand(Name: "Team",
            Visibility: ReportVisibility.Shared, Widgets: [new DashboardWidget { ReportCode = mine.Code }]), Mira, default))).Message);
        Assert.Equal(400, await StatusOf(() => h.Dashboards.CreateAsync(new SaveDashboardCommand(Name: "x",
            Widgets: [new DashboardWidget { ReportCode = "STD-001", Type = ReportChartTypes.Pie }]), Mira, default)));

        var custom = await h.Dashboards.CreateAsync(new SaveDashboardCommand(Name: "November", Parameters: new() { ["from"] = "2026-11-01", ["to"] = "2026-11-30" },
            Widgets: [new DashboardWidget { ReportCode = "STD-005", W = 40 }, new DashboardWidget { Key = "october", ReportCode = "STD-005", Parameters = new() { ["from"] = "2026-10-01" } }]),
            Mira, default);
        Assert.Equal(("DSH-001", "w1", 12), (custom.Code, custom.Widgets[0].Key, custom.Widgets[0].W));
        var data = await h.Dashboards.DataAsync(custom.Code, new Dictionary<string, string?>(), null, Mira, default);
        Assert.Equal(2, data.Widgets[0].Rows!.Sum(r => Convert.ToInt32(r["count"])));
        Assert.Equal(3, data.Widgets[1].Rows!.Sum(r => Convert.ToInt32(r["count"])));
        Assert.Equal(404, await StatusOf(() => h.Dashboards.GetAsync(custom.Id, Ben, default)));
    }

    [Fact]
    public async Task Exports_need_the_export_permission_guard_spreadsheet_formulas_and_are_logged()
    {
        var h = await HarnessAsync();
        Assert.Equal(403, await StatusOf(() => h.Exports.ReportFileAsync("STD-001", "csv", null, Ben, null, default)));

        var csv = await h.Exports.ReportFileAsync("STD-001", null, null, Mira, "10.0.0.9", default);
        var text = Encoding.UTF8.GetString(csv.Content);
        Assert.StartsWith("﻿Custody no.,Asset tag,Asset,Custodian,", text);
        Assert.Contains("\"'=HYPERLINK(\"\"http://x\"\")\"", text);
        Assert.Equal((3, false), (csv.Rows, csv.LimitReached));
        Assert.Matches(@"^STD-001-\d{8}-\d{4}\.csv$", csv.FileName);

        var xlsx = await h.Exports.ReportFileAsync("STD-003", "XLSX", null, Mira, null, default);
        Assert.Equal("PK"u8.ToArray(), xlsx.Content.Take(2).ToArray());
        var pdf = await h.Exports.ReportFileAsync("STD-001", "pdf", null, Mira, null, default);   // Export / API screen: PDF, Word, PowerPoint too
        Assert.Equal("%PDF"u8.ToArray(), pdf.Content.Take(4).ToArray());
        Assert.Equal(400, await StatusOf(() => h.Exports.ReportFileAsync("STD-001", "html", null, Mira, null, default)));

        var first = await h.Exports.ReportPageAsync("STD-001", 1, 2, true, null, Mira, null, default);
        Assert.Equal((2, true, 3L), (first.Rows.Count, first.HasMore, first.Total!.Value));
        Assert.NotNull(first.Rows[0]["id"]);
        var second = await h.Exports.ReportPageAsync("STD-001", 2, 2, false, null, Mira, null, default);
        Assert.Equal((1, false), (second.Rows.Count, second.HasMore));
        Assert.Equal(400, await StatusOf(() => h.Exports.ReportPageAsync("STD-001", 1, 5000, false, null, Mira, null, default)));

        var query = await h.Exports.QueryPageAsync(Movements("status"), null, null, false, null, Sam, null, default);
        Assert.Equal(["Received"], query.Rows.Select(r => r["status"]));

        var history = await h.Exports.HistoryAsync(false, null, null, null, null, null, Mira, default);
        Assert.Equal(5, history.Count(e => e.ExportedBy == "Mira"));
        Assert.Contains(history, e => e is { ReportCode: "STD-001", Format: "csv", Channel: ExportChannels.Download, Rows: 3, IpAddress: "10.0.0.9" });
        Assert.Empty(await h.Exports.HistoryAsync(false, null, null, null, null, null, Ben, default));
    }

    [Fact]
    public async Task Restricted_documents_stay_out_of_reports_for_people_without_access()
    {
        var h = await HarnessAsync();
        var expiring = await h.Reports.RunAsync("STD-015", null, new RunOptions(), Lena, default);
        Assert.Equal(["DOC-1"], Column(expiring, "code"));
        var owner = Person("Mira", null, (PlatformAccess.PermissionModule, [A360Actions.View]));
        Assert.Equal(["DOC-1", "DOC-2"], Column(await h.Reports.RunAsync("STD-015", null, new RunOptions(), owner, default), "code").OrderBy(c => c));
    }
}
