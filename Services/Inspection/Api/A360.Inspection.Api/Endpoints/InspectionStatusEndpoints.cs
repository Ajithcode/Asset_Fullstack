using A360.Inspection.Domain.Entities;
using A360.Inspection.Repository.Repositories;
using MongoDB.Driver;
using CalibrationInstrumentEntity = A360.Inspection.Domain.Entities.CalibrationInstrument;
using InspectionEntity = A360.Inspection.Domain.Entities.Inspection;

namespace A360.Inspection.Api.Endpoints;

public sealed record InspectionSummaryItem(string InspectionCode, string Title, string Type, string? Category, string? Status,
    DateTime? DueDate, DateTime? CompletedAt, string? OverallResult);

public sealed record FindingSummaryItem(string FindingCode, string Title, string Severity, string? Status, string InspectionCode);

/// <param name="Valid">Last result not failed and next due not passed.</param>
public sealed record CalibrationSummaryItem(string InstrumentCode, string InstrumentName, DateTime? NextDue, string? LastResult, string? Status, bool Valid);

public sealed record AssetInspectionStatus(
    string AssetId,
    InspectionSummaryItem? LastInspection,
    IReadOnlyList<InspectionSummaryItem> Overdue,
    IReadOnlyList<FindingSummaryItem> OpenFindings,
    IReadOnlyList<CalibrationSummaryItem> Calibration);

/// <summary>Per asset (as Inspection names it: asset code / tag): last inspection and its result, overdue inspections, open findings, calibration.</summary>
public static class InspectionStatusEndpoints
{
    public static RouteGroupBuilder MapInspectionStatusEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/inspection-status").WithTags("InspectionStatus");
        group.MapGet("", GetAsync).WithName("GetInspectionStatus");
        return group;
    }

    private static async Task<IResult> GetAsync(string? assetIds, IMongoDatabase database, CancellationToken cancellationToken)
    {
        var ids = (assetIds ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(500).ToList();
        if (ids.Count == 0)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["AssetIds"] = ["Give at least one asset id"] });
        }

        var now = DateTime.UtcNow;
        var inspections = await database.GetCollection<InspectionEntity>(InspectionRepository.CollectionName)
            .Find(Builders<InspectionEntity>.Filter.In(x => x.AssetCode, ids) & Builders<InspectionEntity>.Filter.Ne(x => x.IsDeleted, true))
            .ToListAsync(cancellationToken);
        var findings = await database.GetCollection<InspectionFinding>(InspectionFindingRepository.CollectionName)
            .Find(Builders<InspectionFinding>.Filter.In(x => x.AssetCode, ids) & Builders<InspectionFinding>.Filter.Ne(x => x.IsDeleted, true)
                  & Builders<InspectionFinding>.Filter.Nin(x => x.Status, InspectionResults.ClosedFindingStatuses))
            .ToListAsync(cancellationToken);
        var instruments = await database.GetCollection<CalibrationInstrumentEntity>(CalibrationInstrumentRepository.CollectionName)
            .Find(Builders<CalibrationInstrumentEntity>.Filter.In(x => x.AssetId, ids) & Builders<CalibrationInstrumentEntity>.Filter.Ne(x => x.IsDeleted, true))
            .ToListAsync(cancellationToken);

        InspectionSummaryItem Item(InspectionEntity x) => new(x.InspectionCode, x.Title, x.InspectionTypeName, x.Category, x.Status,
            InspectionResults.ParseDate(x.DueDate), InspectionResults.ParseDate(x.CompletedAt), x.OverallResult ?? InspectionResults.Overall(x));

        return Results.Ok(ids.Select(id =>
        {
            var mine = inspections.Where(x => string.Equals(x.AssetCode, id, StringComparison.OrdinalIgnoreCase)).ToList();
            var last = mine.Where(x => InspectionResults.ParseDate(x.CompletedAt) is not null)
                .OrderByDescending(x => InspectionResults.ParseDate(x.CompletedAt)).FirstOrDefault();
            var overdue = mine.Where(x => x.Status == "Overdue"
                                          || (x.Status is not ("Completed" or "Cancelled") && InspectionResults.ParseDate(x.DueDate) is { } due && due.AddDays(1) <= now));
            return new AssetInspectionStatus(
                id,
                last is null ? null : Item(last),
                overdue.Select(Item).ToList(),
                findings.Where(x => string.Equals(x.AssetCode, id, StringComparison.OrdinalIgnoreCase))
                    .Select(x => new FindingSummaryItem(x.FindingCode, x.Title, Contracts.FindingRules.ScreenSeverity(x.Severity), x.Status, x.InspectionCode)).ToList(),
                instruments.Where(x => string.Equals(x.AssetId, id, StringComparison.OrdinalIgnoreCase)).Select(x =>
                {
                    var next = InspectionResults.ParseDate(x.NextDue);
                    var valid = !string.Equals(x.LastResult, InspectionResults.Fail, StringComparison.OrdinalIgnoreCase) && next is not null && next.Value.AddDays(1) > now;
                    return new CalibrationSummaryItem(x.InstrumentCode, x.InstrumentName, next, x.LastResult, x.Status, valid);
                }).ToList());
        }).ToList());
    }
}
