using System.Text;
using A360.Domain.Notifications;
using A360.Repository.Outbox;
using A360.Repository.Sequences;
using A360.Security;
using A360.SharedPlatform.Api.Common;
using A360.SharedPlatform.Tests.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Tests.ReportingEngine;

/// <summary>The Standard &amp; Custom, Dashboards and Export / API screens: built-in content, templates, schedules, exports, KPIs, library widgets and API keys.</summary>
[Collection(MongoCollection.Name)]
public sealed partial class ReportingScreensTests(MongoFixture mongo)
{
    private static readonly string[] Modules = ["Assets", "Maintenance", "Inspection", "Master Data Management", "Movement & Custody"];

    private static PlatformCaller Person(string name, bool platformAdmin, params string[] modules) =>
        new(new PlatformActor(name, [$"u-{name.ToLowerInvariant()}", name.ToLowerInvariant()], ["Planner"], false, false),
            new CallerAccess(null, false,
            [
                .. modules.Select(m => new ModuleAccess(m, [A360Actions.View, "export"])),
                new ModuleAccess(PlatformAccess.PermissionModule, platformAdmin ? [A360Actions.View, A360Actions.Create, A360Actions.Edit, A360Actions.Delete] : [A360Actions.View])
            ], ["Planner"], null), "c1", "t1");

    // Ada: reporting admin over every module; Ian: may view assets only (no export of maintenance, no platform create).
    private static readonly PlatformCaller Ada = Person("Ada", true, Modules);
    private static readonly PlatformCaller Ian = Person("Ian", false, "Assets");

    private sealed class Harness
    {
        public required IMongoDatabase Database { get; init; }
        public required ReportService Reports { get; init; }
        public required ReportTemplateService Templates { get; init; }
        public required ReportScheduleService Schedules { get; init; }
        public required ExportService Exports { get; init; }
        public required DashboardLibraryService Library { get; init; }
        public required DashboardService Dashboards { get; init; }
        public required ReportApiKeyService ApiKeys { get; init; }
        public required ReportingClientSettingsService Settings { get; init; }
        public required ReportApiUsageService Usage { get; init; }
        public required ReportDataFeedService Feeds { get; init; }
        public required ReportDataFeedRepository FeedRows { get; init; }
        public required IntegrationEngine.FakeSystem Fake { get; init; }
    }

    private async Task<Harness> HarnessAsync()
    {
        var database = mongo.NewDatabase();
        var settings = new ReportingEngineSettings { TimeZone = "UTC" };
        var runner = new ReportRunner(new ReportDataReader(database), settings);
        var reports = new ReportDefinitionRepository(database);
        var dashboards = new ReportDashboardRepository(database);
        var templates = new ReportTemplateRepository(database);
        var kpis = new ReportKpiRepository(database);
        var widgets = new LibraryWidgetRepository(database);
        var snapshots = new KpiSnapshotRepository(database);
        var files = new ReportFileRepository(database);
        var keys = new ReportApiKeyRepository(database);
        var schedules = new ReportScheduleRepository(database);
        var lists = new ReportDistributionListRepository(database);
        var deliveries = new ReportDeliveryRepository(database);
        var exportLog = new ReportExportRepository(database);
        var runs = new ReportRunCountRepository(database);
        var calls = new ReportApiCallRepository(database);
        var own = new ReportingClientSettingsRepository(database);
        var feeds = new ReportDataFeedRepository(database);
        foreach (var configurator in new A360.Repository.Repositories.IMongoIndexConfigurator[] { runs, calls, own, feeds, reports, dashboards, templates, kpis, widgets, snapshots, files, keys, schedules, lists, deliveries, exportLog })
        {
            await configurator.CreateIndexesAsync();
        }

        await database.CreateCollectionAsync(MongoOutbox.CollectionName);
        var numbers = new ReportingNumbers(new NumberingService(database, new MongoSequenceGenerator(database)));
        var service = new ReportService(reports, dashboards, runner, numbers, settings, runs);
        var clientSettings = new ReportingClientSettingsService(own, settings);
        var exports = new ExportService(service, runner, exportLog, settings, numbers, files, clientSettings);
        var library = new DashboardLibraryService(kpis, snapshots, widgets, reports, runner, numbers, settings);

        using var provider = new ServiceCollection().AddSingleton(reports).AddSingleton(dashboards).AddSingleton(runner).AddSingleton(templates)
            .AddSingleton(kpis).AddSingleton(widgets).BuildServiceProvider();
        await StandardReportingSeeder.SeedAsync(provider, default);
        await StandardReportingSeeder.SeedAsync(provider, default);   // twice: replaces, no duplicates
        await SeedDataAsync(database);
        var fake = new IntegrationEngine.FakeSystem();
        return new Harness
        {
            Database = database, Reports = service, Templates = new ReportTemplateService(templates, service, runner, numbers),
            Schedules = new ReportScheduleService(schedules, lists, deliveries, service, runner, exports, numbers, new PlatformUsers(database), settings,
                new MongoOutbox(database, "SharedPlatform")),
            Exports = exports, Library = library, Dashboards = new DashboardService(dashboards, reports, runner, numbers, library, new DashboardCache(), clientSettings),
            ApiKeys = new ReportApiKeyService(keys, settings), Settings = clientSettings, Usage = new ReportApiUsageService(calls, exportLog, keys, clientSettings, settings),
            Fake = fake, FeedRows = feeds,
            Feeds = new ReportDataFeedService(feeds, service, runner, exports, numbers, settings,
                new Api.IntegrationEngine.Shared.IntegrationSecrets(Convert.ToBase64String(new byte[32])), new Api.IntegrationEngine.Shared.IntegrationEngineSettings(), fake,
                new MongoOutbox(database, "SharedPlatform"))
        };
    }

    private static async Task SeedDataAsync(IMongoDatabase database)
    {
        BsonDocument Asset(string tag, string status, string stage, string site) => new()
        {
            { "client_id", "c1" }, { "is_deleted", false }, { "created_at", DateTime.UtcNow.AddDays(-5) },
            { "basic_information", new BsonDocument { { "asset_tag", tag }, { "asset_name", "Asset " + tag }, { "status", status } } },
            { "classification", new BsonDocument { { "category", "IT" }, { "lifecycle_stage", stage } } },
            { "location_assignment", new BsonDocument("location", new BsonDocument { { "site_id", site }, { "site_name", "Site " + site } }) }
        };
        await database.GetCollection<BsonDocument>("AssetRegistration").InsertManyAsync(
        [
            Asset("A-1", "Active", "In Use", "S1"), Asset("A-2", "Active", "In Use", "S1"), Asset("A-3", "Active", "Idle", "S2"),
            Asset("A-4", "Under Maintenance", "Under Maintenance", "S2"), Asset("A-5", "Disposed", "Disposed", "S1")
        ]);

        BsonDocument WorkOrder(string id, string status) => new()
        {
            { "client_id", "c1" }, { "is_deleted", false }, { "work_order_id", id }, { "title", "Fix " + id }, { "status", status }, { "work_type", "Preventive" },
            { "created_at", DateTime.UtcNow.AddDays(-2) }, { "due_date", DateTime.UtcNow.AddDays(-1) }
        };
        await database.GetCollection<BsonDocument>("work_orders").InsertManyAsync(
            [WorkOrder("WO-1", "Open"), WorkOrder("WO-2", "Open"), WorkOrder("WO-3", "In Progress"), WorkOrder("WO-4", "Completed")]);

        await database.GetCollection<BsonDocument>("inspections").InsertManyAsync(
        [
            new BsonDocument { { "client_id", "c1" }, { "is_deleted", false }, { "status", "Completed" }, { "overall_result", "Pass" } },
            new BsonDocument { { "client_id", "c1" }, { "is_deleted", false }, { "status", "Completed" }, { "overall_result", "Fail" } }
        ]);

        await database.GetCollection<BsonDocument>(PlatformUsers.Collection).InsertOneAsync(
            new BsonDocument { { "user_id", "u-ada" }, { "username", "ada" }, { "name", "Ada" }, { "email", "ada@example.com" }, { "status", "Active" } });
    }

    private static async Task<int> StatusOf(Func<Task> action) => (await Assert.ThrowsAsync<PlatformException>(action)).StatusCode;

    [Fact]
    public async Task Built_in_reports_cover_the_library_and_templates_make_private_reports()
    {
        var h = await HarnessAsync();
        var all = await h.Reports.SearchAsync(null, null, null, null, Ada, default);
        Assert.Contains(all, r => r.Report.Code == "STD-018" && r.Module == "Assets" && r.ReportType == ReportTypes.Tabular);
        Assert.Contains(all, r => r.Report.Code == "STD-025" && r.Report.Chart!.Type == ReportChartTypes.Column);

        var utilization = await h.Reports.RunAsync("STD-019", null, new RunOptions(), Ada, default);
        Assert.Equal(new Dictionary<string, long> { ["In Use"] = 2, ["Idle"] = 1, ["Under Maintenance"] = 1 },
            utilization.Rows.ToDictionary(r => (string)r["lifecycleStage"]!, r => Convert.ToInt64(r["count"])));

        var templates = await h.Templates.SearchAsync(null, null, null, Ada, default);
        Assert.Equal(4, templates.Count(t => t.Template.Kind == ReportKinds.Standard));
        var made = await h.Templates.UseAsync("STD-TPL-003", new UseTemplateRequest("My technicians", null, null, null, null, null), Ada, default);
        Assert.Equal((ReportKinds.Custom, ReportVisibility.Private, "STD-TPL-003"), (made.Kind, made.Visibility, made.TemplateCode));
        Assert.Equal(1, (await h.Templates.GetAsync("STD-TPL-003", Ada, default)).UseCount);
        Assert.Equal(403, await StatusOf(() => h.Templates.UseAsync("STD-TPL-003", null, Ian, default)));   // no Maintenance access
    }

    [Fact]
    public async Task Pdf_exports_can_be_password_protected_and_are_kept_for_download_history()
    {
        var h = await HarnessAsync();
        var (export, file) = await h.Exports.ExportAsync(new ExportRequest("STD-018", "PDF", PasswordProtect: true, Password: "s3cret-pass"), Ada, new ExportContext(), default);
        var pdf = Encoding.Latin1.GetString(file.Content);
        Assert.StartsWith("%PDF", pdf);
        Assert.Contains("/Encrypt", pdf);
        Assert.Contains("/AESV2", pdf);
        Assert.DoesNotContain("Asset A-1", pdf);                                  // the content is encrypted
        Assert.Matches(@"^EXP-\d{4}$", export.Number);
        Assert.True(export.FileStored);

        var docx = await h.Exports.ExportAsync(new ExportRequest("STD-025", "Word"), Ada, new ExportContext(), default);
        Assert.Equal("PK"u8.ToArray(), docx.File.Content.Take(2).ToArray());
        var pptx = await h.Exports.ExportAsync(new ExportRequest("STD-025", "PowerPoint"), Ada, new ExportContext(), default);
        Assert.Equal("PK"u8.ToArray(), pptx.File.Content.Take(2).ToArray());

        Assert.Equal(400, await StatusOf(() => h.Exports.ExportAsync(new ExportRequest("STD-018", "csv", PasswordProtect: true, Password: "s3cret-pass"), Ada, new ExportContext(), default)));
        Assert.Equal(400, await StatusOf(() => h.Exports.ExportAsync(new ExportRequest("STD-018", "pdf", PasswordProtect: true, Password: "abc"), Ada, new ExportContext(), default)));

        var (recent, total) = await h.Exports.RecentAsync(true, null, null, 0, 10, Ada, default);
        Assert.Equal(3, total);
        var (again, content) = await h.Exports.DownloadAsync(export.Number, Ada, default);
        Assert.Equal(file.Content, content);
        Assert.Equal(file.Content, (await h.Exports.DownloadAsync(export.Number, Ian, default)).Content);   // assets: Ian may see them
        Assert.Equal(403, await StatusOf(() => h.Exports.DownloadAsync(docx.Export.Number!, Ian, default))); // maintenance: he may not
        Assert.Contains(recent, e => e.Number == again.Number);
    }

    [Fact]
    public async Task Schedules_deliver_to_recipients_as_a_notification_with_a_download()
    {
        var h = await HarnessAsync();
        var schedule = await h.Schedules.CreateAsync(new SaveScheduleCommand(
            "Weekly work orders", "STD-024", Frequency: "Weekly", TimeOfDay: "08:00", DaysOfWeek: ["Monday"], Format: "xlsx",
            Recipients: [new RecipientInput("User", "ada"), new RecipientInput("Role", "Maintenance Supervisor")]), Ada, default);
        Assert.Matches(@"^SCH-\d{3}$", schedule.Code);
        Assert.Equal(DayOfWeek.Monday, schedule.NextRunAt!.Value.DayOfWeek);
        Assert.True(schedule.NextRunAt > DateTime.UtcNow);

        Assert.Equal(400, await StatusOf(() => h.Schedules.CreateAsync(new SaveScheduleCommand("Bad", "STD-024", Frequency: "Daily",
            Recipients: [new RecipientInput("User", "nobody")]), Ada, default)));

        var delivery = await h.Schedules.RunNowAsync(schedule.Id, Ada, default);
        Assert.Equal(("Sent", 2, 4), (delivery.Outcome, delivery.RecipientCount, delivery.Rows));
        var notices = await h.Database.GetCollection<OutboxMessage>(MongoOutbox.CollectionName).Find(m => m.Type == PlatformNotifications.MessageType).ToListAsync();
        var notice = Assert.Single(notices).PayloadAs<NotificationEvent>();
        Assert.Equal(NotificationEventTypes.ReportDelivered, notice.EventType);
        Assert.Equal(["u-ada"], notice.RecipientUsers);
        Assert.Equal(delivery.ExportNumber, notice.Reference);

        var paused = await h.Schedules.SetStatusAsync(schedule.Id, ReportScheduleStatus.Paused, Ada, default);
        Assert.Equal(ReportScheduleStatus.Paused, paused.Status);
    }

    [Fact]
    public async Task Kpis_and_library_widgets_build_the_dashboard_screen()
    {
        var h = await HarnessAsync();
        var cards = await h.Library.KpisAsync(null, null, null, true, Ada, default);
        Assert.Equal(["STD-KPI-001", "STD-KPI-002", "STD-KPI-003"], cards.Select(k => k.Code));

        var values = (await h.Library.EvaluateAsync(["STD-KPI-001", "STD-KPI-003", "STD-KPI-004", "STD-KPI-005"], Ada, default)).ToDictionary(v => v.Code);
        Assert.Equal(4, values["STD-KPI-001"].Value);                              // disposed asset left out
        Assert.Equal(3, values["STD-KPI-003"].Value);
        Assert.Equal(75, values["STD-KPI-004"].Value);                             // 3 of 4 available
        Assert.Equal((KpiStatuses.OffTrack, "≥ 98.0%"), (values["STD-KPI-004"].Status, values["STD-KPI-004"].TargetDisplay));
        Assert.Equal(50, values["STD-KPI-005"].Value);

        var checklist = await h.Library.WidgetsAsync(null, null, null, null, Ada, default);
        Assert.Contains(checklist, w => w.Code == "STD-WGT-006" && w.Type == ReportChartTypes.Map);

        var dashboard = await h.Dashboards.CreateAsync(new SaveDashboardCommand(Name: "Plant overview", Module: "All Modules", Visibility: "Team",
            LibraryWidgets: ["Asset Utilization", "STD-WGT-002", "Key KPIs"]), Ada, default);
        Assert.Equal((ReportVisibility.Team, 3), (dashboard.Visibility, dashboard.Widgets.Count));
        Assert.Equal(["planner"], dashboard.TeamRoles);
        var data = await h.Dashboards.DataAsync(dashboard.Id, new Dictionary<string, string?>(), null, Ada, default);
        var kpiTable = data.Widgets.Single(w => w.Type == ReportChartTypes.KpiTable);
        Assert.Equal(4, kpiTable.Kpis!.Count);
        Assert.All(data.Widgets, w => Assert.Null(w.Error));

        var standard = await h.Dashboards.DataAsync("STD-DSH-003", new Dictionary<string, string?>(), null, Ada, default);
        Assert.Equal(6, standard.Widgets.Count);

        Assert.Equal(400, await StatusOf(() => h.Dashboards.CreateAsync(new SaveDashboardCommand(Name: "Empty"), Ada, default)));
    }

    [Fact]
    public async Task Api_keys_are_shown_once_carry_their_scope_and_can_be_revoked()
    {
        var h = await HarnessAsync();
        Assert.Equal(403, await StatusOf(() => h.ApiKeys.CreateAsync(new CreateApiKeyRequest("BI", null, null, null, null), Ian, default)));
        var (key, secret) = await h.ApiKeys.CreateAsync(new CreateApiKeyRequest("Power BI Connector", "Reports: Read", null, "1 year", null), Ada, default);
        Assert.StartsWith(ReportApiKeyService.Prefix, secret);
        Assert.NotEqual(secret, key.KeyHash);
        Assert.Equal([ReportApiScopes.ReportsRead], key.Scopes);

        HttpContext Request(string? bearer)
        {
            var context = new DefaultHttpContext();
            if (bearer is not null) context.Request.Headers.Authorization = "Bearer " + bearer;
            return context;
        }

        var (caller, used) = await h.ApiKeys.AuthenticateAsync(Request(secret), ReportApiScopes.ReportsRead, default);
        Assert.Equal(key.Id, used.Id);
        Assert.False(caller.Actor.FullAccess);
        Assert.Equal(["apikey:" + key.Id], caller.Actor.Keys);
        var visible = await h.Reports.SearchAsync(null, null, null, null, caller, default);
        Assert.Contains(visible, r => r.Report.Code == "STD-018");

        Assert.Equal(403, await StatusOf(() => h.ApiKeys.AuthenticateAsync(Request(secret), ReportApiScopes.ReportsExport, default)));
        Assert.Equal(401, await StatusOf(() => h.ApiKeys.AuthenticateAsync(Request("a360r_wrong"), ReportApiScopes.ReportsRead, default)));

        var (_, rotated) = await h.ApiKeys.RotateAsync(key.Id, Ada, default);
        Assert.Equal(401, await StatusOf(() => h.ApiKeys.AuthenticateAsync(Request(secret), ReportApiScopes.ReportsRead, default)));
        await h.ApiKeys.RevokeAsync(key.Id, "done", false, Ada, default);
        Assert.Equal(401, await StatusOf(() => h.ApiKeys.AuthenticateAsync(Request(rotated), ReportApiScopes.ReportsRead, default)));
    }
}
