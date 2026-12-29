using System.Globalization;
using MongoDB.Bson;
using MongoDB.Driver;
using static A360.Dashboard.Repository.Repositories.SharedRecords;

namespace A360.Dashboard.Repository.InspectionOverview;

public sealed class InspectionOverviewRepository(IMongoDatabase database) : IInspectionOverviewRepository
{
    public const string InspectionCollection = "inspections";
    public const string FindingCollection = "inspection_findings";

    private static readonly string[] CancelledStatuses = ["Cancelled", "Canceled"];
    private static readonly string[] FinishedStatuses = ["Completed", .. CancelledStatuses];
    private static readonly string[] FailedResults = ["Fail", "Failed"];

    private static readonly FilterDefinitionBuilder<BsonDocument> F = Builders<BsonDocument>.Filter;

    public async Task<IReadOnlyList<OverviewInspection>> GetInspectionsAsync(string? clientId, DateTime sinceUtc, CancellationToken cancellationToken = default)
    {
        // due_date and completed_at are ISO strings here. A day of margin covers those written with a time zone.
        var sinceText = sinceUtc.AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var match = Visible(clientId) & F.Nin("status", CancelledStatuses) & F.Or(
            F.Nin("status", FinishedStatuses),
            F.Gte("created_at", sinceUtc),
            F.Gte("due_date", sinceText),
            F.Gte("completed_at", sinceText));

        var rows = await FindAsync(database, InspectionCollection, match,
            ["inspection_code", "title", "inspection_type_name", "type_short", "priority", "status", "asset_code", "asset_name", "site_name", "location", "assigned_to",
             "due_date", "scheduled_start", "started_at", "completed_at", "created_at", "overall_result", "responses.result", "findings_count"],
            cancellationToken);

        return rows.Select(d => new OverviewInspection(
            IdOf(d), Text(d, "inspection_code"), Text(d, "title"), Text(d, "inspection_type_name"), Text(d, "type_short"), Text(d, "priority"), Text(d, "status"),
            Text(d, "asset_code"), Text(d, "asset_name"), Text(d, "site_name"), Text(d, "location"), Text(d, "assigned_to"),
            Date(d, "due_date"), Date(d, "scheduled_start"), Date(d, "started_at"), Date(d, "completed_at"), Date(d, "created_at"),
            IsFail(Text(d, "overall_result")) || Items(d, "responses").Any(r => IsFail(Text(r, "result"))),
            (int)(Number(d, "findings_count") ?? 0))).ToList();
    }

    public async Task<IReadOnlyList<OverviewFinding>> GetFindingsAsync(
        string? clientId, DateTime sinceUtc, IReadOnlyCollection<string> inspectionCodes, CancellationToken cancellationToken = default)
    {
        var rows = await FindAsync(database, FindingCollection,
            Visible(clientId) & F.Nin("status", CancelledStatuses) & (F.Gte("created_at", sinceUtc) | F.In("inspection_code", inspectionCodes)),
            ["inspection_code", "asset_code", "site_name", "location", "severity", "status", "due_date", "created_at"], cancellationToken);

        return rows.Select(d => new OverviewFinding(
            Text(d, "inspection_code"), Text(d, "asset_code"), Text(d, "site_name"), Text(d, "location"), Text(d, "severity"), Text(d, "status"),
            Date(d, "due_date"), Date(d, "created_at"))).ToList();
    }

    private static bool IsFail(string? result) => FailedResults.Contains(result, StringComparer.OrdinalIgnoreCase);
}
