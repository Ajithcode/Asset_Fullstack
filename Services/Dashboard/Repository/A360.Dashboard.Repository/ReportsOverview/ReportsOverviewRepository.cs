using MongoDB.Bson;
using MongoDB.Driver;
using static A360.Dashboard.Repository.Repositories.SharedRecords;

namespace A360.Dashboard.Repository.ReportsOverview;

public sealed class ReportsOverviewRepository(IMongoDatabase database) : IReportsOverviewRepository
{
    public const string StandardCollection = "StandardReport";
    public const string CustomCollection = "CustomReport";
    public const string EngineCollection = "platform_reports";
    public const string ScheduleCollection = "platform_report_schedules";
    public const string ExportCollection = "platform_report_exports";
    public const string DeliveryCollection = "platform_report_deliveries";
    public const string ApiCallCollection = "platform_report_api_calls";
    public const string RunCountCollection = "platform_report_run_counts";
    public const string EventCollection = "event_logs";

    private static readonly string[] ReportEntities = ["StandardReport", "CustomReport"];
    private static readonly string[] EngineEntities = ["Report", "Report Schedule", "Report Export"];
    private static readonly FilterDefinitionBuilder<BsonDocument> F = Builders<BsonDocument>.Filter;

    public async Task<IReadOnlyList<LibraryReport>> GetReportsAsync(ReportViewer viewer, CancellationToken cancellationToken = default)
    {
        var standard = FindAsync(database, StandardCollection, Own(viewer.ClientId),
            ["report_id", "report_name", "description", "category", "status", "created_by", "created_at", "updated_at", "generated_on", "next_scheduled_on", "time_zone", "schedule"],
            cancellationToken);
        var custom = FindAsync(database, CustomCollection,
            Own(viewer.ClientId) & (F.Ne("visibility", "Private") | F.In("owner_id", viewer.Keys)),
            ["report_id", "report_name", "description", "module", "status", "owner_id", "owner_name", "created_at", "updated_at", "favorited_by", "schedule"], cancellationToken);
        var shared = Own(viewer.ClientId) & F.Eq("kind", "Custom")
            & (F.Eq("visibility", "Shared") | F.In("owner_keys", viewer.Keys) | (F.Eq("visibility", "Team") & F.In("team_roles", viewer.Roles)));
        var engine = FindAsync(database, EngineCollection,
            (F.Ne("is_deleted", true) & F.Eq("kind", "Standard") & F.Eq("client_id", BsonNull.Value)) | shared,
            ["code", "name", "description", "module", "category", "kind", "status", "owner", "owner_keys", "created_at", "updated_at"], cancellationToken);
        await Task.WhenAll(standard, custom, engine);

        return standard.Result.Select(d =>
            {
                var mine = viewer.Is(Text(d, "created_by"));
                return new LibraryReport(
                    ReportSources.Standard, IdOf(d), Text(d, "report_id") ?? IdOf(d), Text(d, "report_name") ?? "Report", Text(d, "description"), Text(d, "category"),
                    Text(d, "created_by"), Text(d, "status"), Date(d, "created_at"), Date(d, "updated_at"), Date(d, "generated_on"), false, mine, !mine, StandardSchedule(d));
            })
            .Concat(custom.Result.Select(d =>
            {
                var mine = viewer.Is(Text(d, "owner_id"));
                return new LibraryReport(
                    ReportSources.Custom, IdOf(d), Text(d, "report_id") ?? IdOf(d), Text(d, "report_name") ?? "Report", Text(d, "description"), Text(d, "module"),
                    Text(d, "owner_name") ?? Text(d, "owner_id"), Text(d, "status"), Date(d, "created_at"), Date(d, "updated_at"), null,
                    Texts(d, "favorited_by").Any(viewer.Is), mine, !mine, CustomSchedule(d));
            }))
            .Concat(engine.Result.Select(d =>
            {
                var builtIn = Text(d, "kind") == "Standard";
                var mine = !builtIn && Texts(d, "owner_keys").Any(viewer.Is);
                return new LibraryReport(
                    ReportSources.Engine, IdOf(d), Text(d, "code") ?? IdOf(d), Text(d, "name") ?? "Report", Text(d, "description"), Text(d, "module") ?? Text(d, "category"),
                    builtIn ? null : Text(d, "owner"), Text(d, "status"), Date(d, "created_at"), Date(d, "updated_at"), null, false, mine, !mine && !builtIn, null);
            }))
            .ToList();
    }

    public async Task<IReadOnlyList<ReportTimetable>> GetEngineSchedulesAsync(ReportViewer viewer, CancellationToken cancellationToken = default)
    {
        var rows = await FindAsync(database, ScheduleCollection,
            Own(viewer.ClientId) & (F.In("owner_keys", viewer.Keys) | F.In("recipients.key", viewer.Keys.Concat(viewer.Roles))),
            ["name", "report_code", "report_name", "frequency", "time_of_day", "days_of_week", "day_of_month", "time_zone", "format", "recipients.key", "next_run_at", "last_run_at",
             "last_status", "status"], cancellationToken);
        return rows.Select(d => new ReportTimetable(
            ReportSources.Engine, IdOf(d), Text(d, "name") ?? Text(d, "report_name") ?? "Scheduled report", Text(d, "report_code") ?? string.Empty, Text(d, "frequency"),
            Text(d, "day_of_month") is { } day ? [day] : Texts(d, "days_of_week"), Text(d, "time_of_day"), Text(d, "time_zone"), Text(d, "format"),
            Items(d, "recipients").Count(), Date(d, "next_run_at"), Text(d, "status") != "Paused", Date(d, "last_run_at"), Text(d, "last_status"), true)).ToList();
    }

    public async Task<IReadOnlyList<ReportExportRecord>> GetExportsAsync(string? clientId, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default)
    {
        var rows = await FindAsync(database, ExportCollection, Own(clientId) & Between("exported_at", fromUtc, toUtc),
            ["report_code", "report_name", "format", "channel", "schedule_code", "exported_at"], cancellationToken);
        return rows.Select(d => new ReportExportRecord(
            IdOf(d), Text(d, "report_code") ?? string.Empty, Text(d, "report_name"), Text(d, "format")?.ToLowerInvariant(), Text(d, "channel"), Text(d, "schedule_code") is not null,
            Date(d, "exported_at")!.Value)).ToList();
    }

    public async Task<IReadOnlyList<ReportDeliveryRecord>> GetDeliveriesAsync(string? clientId, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default)
    {
        var rows = await FindAsync(database, DeliveryCollection, Own(clientId) & Between("delivered_at", fromUtc, toUtc),
            ["report_code", "trigger", "outcome", "delivered_at"], cancellationToken);
        return rows.Select(d => new ReportDeliveryRecord(
            Text(d, "report_code") ?? string.Empty, Text(d, "trigger") != "Manual", Text(d, "outcome") ?? "Sent", Date(d, "delivered_at")!.Value)).ToList();
    }

    public async Task<(int Calls, int Succeeded)> GetApiCallsAsync(string? clientId, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default)
    {
        var calls = database.GetCollection<BsonDocument>(ApiCallCollection);
        var match = Own(clientId) & Between("at", fromUtc, toUtc);
        var all = calls.CountDocumentsAsync(match, cancellationToken: cancellationToken);
        var succeeded = calls.CountDocumentsAsync(match & F.Lt("status_code", 400), cancellationToken: cancellationToken);
        await Task.WhenAll(all, succeeded);
        return ((int)all.Result, (int)succeeded.Result);
    }

    public Task<IReadOnlyDictionary<string, int>> CountViewsAsync(string? clientId, CancellationToken cancellationToken = default) =>
        CountAsync(EventCollection, Own(clientId) & F.In("entity_type", ReportEntities) & F.Eq("action", "Viewed"), "$entity_id", 1, cancellationToken);

    public Task<IReadOnlyDictionary<string, int>> CountRunsAsync(string? clientId, CancellationToken cancellationToken = default) =>
        CountAsync(RunCountCollection, Own(clientId), "$report_code", "$runs", cancellationToken);

    public async Task<IReadOnlyList<ReportEvent>> GetEventsAsync(string? clientId, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default)
    {
        var rows = await FindAsync(database, EventCollection,
            Own(clientId) & Between("created_at", fromUtc, toUtc) & F.In("entity_type", ReportEntities.Concat(EngineEntities)),
            ["entity_type", "entity_id", "entity_name", "action", "performed_by", "created_at"], cancellationToken);
        return rows.Where(d => Text(d, "entity_id") is not null).Select(d => new ReportEvent(
                Text(d, "entity_type")!, Text(d, "entity_id")!, Text(d, "entity_name"), Text(d, "action") ?? string.Empty, Text(d, "performed_by"), Date(d, "created_at")!.Value))
            .OrderByDescending(e => e.At).ToList();
    }

    /// <summary>The client's own only: the reporting services do not share records between clients.</summary>
    private static FilterDefinition<BsonDocument> Own(string? clientId)
    {
        var filter = F.Ne("is_deleted", true);
        return string.IsNullOrWhiteSpace(clientId) ? filter : filter & F.Eq("client_id", clientId.Trim());
    }

    private async Task<IReadOnlyDictionary<string, int>> CountAsync(
        string collection, FilterDefinition<BsonDocument> match, string key, BsonValue amount, CancellationToken ct)
    {
        var rows = await database.GetCollection<BsonDocument>(collection).Aggregate().Match(match)
            .Group(new BsonDocument { { "_id", key }, { "count", new BsonDocument("$sum", amount) } }).ToListAsync(ct);
        return rows.Where(d => Text(d, "_id") is not null).GroupBy(d => Text(d, "_id")!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Sum(d => (int)(Number(d, "count") ?? 0)), StringComparer.OrdinalIgnoreCase);
    }

    private static ReportTimetable? StandardSchedule(BsonDocument d)
    {
        if (Value(d, "schedule") is not BsonDocument) return null;

        var monthly = Texts(d, "schedule.month_days");
        return new ReportTimetable(
            ReportSources.Standard, IdOf(d), Text(d, "report_name") ?? "Report", Text(d, "report_id") ?? IdOf(d), Text(d, "schedule.frequency"),
            monthly.Count > 0 ? monthly : Texts(d, "schedule.week_days"), Text(d, "schedule.time"), Text(d, "time_zone"), Text(d, "schedule.format"),
            Texts(d, "schedule.recipients").Count, Date(d, "next_scheduled_on"), Value(d, "schedule.enabled")?.ToBoolean() == true,
            Date(d, "schedule.last_run_at"), Text(d, "schedule.last_run_status"), true);
    }

    private static ReportTimetable? CustomSchedule(BsonDocument d)
    {
        if (Text(d, "schedule.frequency") is not { } frequency || frequency == "None") return null;

        return new ReportTimetable(
            ReportSources.Custom, IdOf(d), Text(d, "report_name") ?? "Report", Text(d, "report_id") ?? IdOf(d), frequency,
            (Text(d, "schedule.day_of_month") ?? Text(d, "schedule.day_of_week")) is { } day ? [day] : [], Text(d, "schedule.time"), Text(d, "schedule.time_zone"), null,
            Texts(d, "schedule.recipients").Count, Date(d, "schedule.next_run_at"), Text(d, "status") == "Scheduled", null, null, false);
    }

    private static List<string> Texts(BsonDocument document, string path) =>
        Value(document, path) is BsonArray values ? values.Where(v => !v.IsBsonNull).Select(v => v.ToString()!).ToList() : [];
}
