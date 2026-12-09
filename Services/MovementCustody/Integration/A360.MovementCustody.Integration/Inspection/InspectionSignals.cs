using System.Globalization;
using A360.MovementCustody.Integration.Assets;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.MovementCustody.Integration.Inspection;

public sealed class InspectionIntegrationSettings
{
    public const string SectionName = "Inspection";

    /// <summary>The asset's latest completed inspection failed (and none passed since).</summary>
    public bool BlockOnFailedInspection { get; set; } = true;

    /// <summary>An open finding of one of these severities blocks the asset.</summary>
    public List<string> BlockingFindingSeverities { get; set; } = ["Critical"];

    /// <summary>A statutory inspection of the asset is overdue.</summary>
    public bool BlockOnOverdueStatutoryInspection { get; set; } = true;

    /// <summary>Check-outs and reservations need the asset's calibration valid (not failed, not expired).</summary>
    public bool BlockOnInvalidCalibration { get; set; } = true;

    /// <summary>Calibration must stay valid until the end of the check-out / reservation, not only at its start.</summary>
    public bool CalibrationMustCoverPeriod { get; set; } = true;

    /// <summary>Movement types allowed despite inspection blocks (to the workshop, the calibration lab, disposal).</summary>
    public List<string> MovementTypesAllowed { get; set; } = ["Repair / Service", "Disposal"];
}

public sealed record InspectionRecord(string Code, string Title, string? Type, string? Category, string? Status,
    DateTime? DueDate, DateTime? CompletedAt, string? OverallResult);

public sealed record FindingRecord(string Code, string Title, string? Severity, string? Status, string? InspectionCode);

public sealed record CalibrationRecord(string InstrumentCode, string? InstrumentName, DateTime? NextDue, string? LastResult, string? Status);

/// <summary>What Inspection knows about one asset.</summary>
public sealed record AssetInspectionSignals(
    InspectionRecord? LastCompleted,
    IReadOnlyList<InspectionRecord> Overdue,
    IReadOnlyList<FindingRecord> OpenFindings,
    IReadOnlyList<CalibrationRecord> Calibrations)
{
    public static readonly AssetInspectionSignals None = new(null, [], [], []);
}

/// <summary>Read-only port to Inspection.</summary>
public interface IInspectionStatusReader
{
    /// <summary>Signals per asset id; assets Inspection knows nothing about are missing.</summary>
    Task<IReadOnlyDictionary<string, AssetInspectionSignals>> GetAsync(IReadOnlyCollection<AssetSnapshot> assets, DateTime now, CancellationToken cancellationToken = default);
}

/// <summary>
/// Reads Inspection's inspections, inspection_findings and calibration_instruments (same database). Inspection names
/// assets by code / tag; an instrument belongs to an asset by its asset_id or, when unlinked, by serial number.
/// </summary>
public sealed class MongoInspectionStatusReader(IMongoDatabase database) : IInspectionStatusReader
{
    public static readonly string[] ClosedFindingStatuses = ["Closed", "Resolved", "Verified", "Cancelled", "Canceled"];
    private static readonly string[] FinishedInspectionStatuses = ["Completed", "Cancelled", "Canceled"];

    public Task<IReadOnlyDictionary<string, AssetInspectionSignals>> GetAsync(
        IReadOnlyCollection<AssetSnapshot> assets, DateTime now, CancellationToken cancellationToken = default) =>
        SourceRead.RunAsync(SourceModules.Inspection, "read inspection status", () => ReadAsync(assets, now, cancellationToken));

    private async Task<IReadOnlyDictionary<string, AssetInspectionSignals>> ReadAsync(
        IReadOnlyCollection<AssetSnapshot> assets, DateTime now, CancellationToken cancellationToken)
    {
        var owner = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var bySerial = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var asset in assets)
        {
            foreach (var key in asset.Keys)
            {
                owner.TryAdd(key, asset.Id);
            }

            if (!string.IsNullOrWhiteSpace(asset.SerialNumber))
            {
                bySerial.TryAdd(asset.SerialNumber.Trim(), asset.Id);
            }
        }

        if (owner.Count == 0)
        {
            return new Dictionary<string, AssetInspectionSignals>();
        }

        var filter = Builders<BsonDocument>.Filter;
        var notDeleted = filter.Ne("is_deleted", true);
        var keys = new BsonArray(owner.Keys);
        var collation = new FindOptions { Collation = new Collation("en", strength: CollationStrength.Secondary) };

        var inspections = await database.GetCollection<BsonDocument>("inspections")
            .Find(notDeleted & filter.In("asset_code", keys), collation).ToListAsync(cancellationToken);
        var findings = await database.GetCollection<BsonDocument>("inspection_findings")
            .Find(notDeleted & filter.In("asset_code", keys) & filter.Nin("status", ClosedFindingStatuses), collation).ToListAsync(cancellationToken);
        var instruments = await database.GetCollection<BsonDocument>("calibration_instruments")
            .Find(notDeleted & (filter.In("asset_id", keys)
                                | (filter.In("serial_number", new BsonArray(bySerial.Keys)) & (filter.Exists("asset_id", false) | filter.In("asset_id", new BsonArray { BsonNull.Value, "" })))),
                collation)
            .ToListAsync(cancellationToken);

        string? Owner(BsonDocument document, string field, IReadOnlyDictionary<string, string> map) =>
            Text(document, field) is { } value && map.TryGetValue(value, out var id) ? id : null;

        var result = new Dictionary<string, AssetInspectionSignals>();
        AssetInspectionSignals For(string id) => result.TryGetValue(id, out var signals) ? signals : AssetInspectionSignals.None;

        foreach (var group in inspections.Select(document => (Asset: Owner(document, "asset_code", owner), Record: Inspection(document)))
                     .Where(item => item.Asset is not null).GroupBy(item => item.Asset!))
        {
            var records = group.Select(item => item.Record).ToList();
            result[group.Key] = For(group.Key) with
            {
                LastCompleted = records.Where(record => record.CompletedAt is not null).MaxBy(record => record.CompletedAt),
                Overdue = records.Where(record => IsOverdue(record, now)).ToList()
            };
        }

        foreach (var group in findings.Select(document => (Asset: Owner(document, "asset_code", owner), Record: new FindingRecord(
                         Text(document, "finding_code") ?? document["_id"].ToString()!, Text(document, "title") ?? "Finding",
                         Text(document, "severity"), Text(document, "status"), Text(document, "inspection_code"))))
                     .Where(item => item.Asset is not null).GroupBy(item => item.Asset!))
        {
            result[group.Key] = For(group.Key) with { OpenFindings = group.Select(item => item.Record).ToList() };
        }

        foreach (var group in instruments.Select(document => (
                         Asset: Owner(document, "asset_id", owner) ?? Owner(document, "serial_number", bySerial),
                         Record: new CalibrationRecord(Text(document, "instrument_code") ?? document["_id"].ToString()!, Text(document, "instrument_name"),
                             ParseDate(Text(document, "next_due")), Text(document, "last_result"), Text(document, "status"))))
                     .Where(item => item.Asset is not null).GroupBy(item => item.Asset!))
        {
            result[group.Key] = For(group.Key) with { Calibrations = group.Select(item => item.Record).ToList() };
        }

        return result;
    }

    private static InspectionRecord Inspection(BsonDocument document)
    {
        var status = Text(document, "status");
        var overall = Text(document, "overall_result");
        if (overall is null)
        {
            // Saved before Inspection kept an overall result: work it out the same way.
            var failed = document.TryGetValue("responses", out var responses) && responses.IsBsonArray
                && responses.AsBsonArray.OfType<BsonDocument>().Any(response => string.Equals(Text(response, "result"), "Fail", StringComparison.OrdinalIgnoreCase));
            overall = failed ? "Fail" : string.Equals(status, "Completed", StringComparison.OrdinalIgnoreCase) ? "Pass" : null;
        }

        return new InspectionRecord(
            Text(document, "inspection_code") ?? document["_id"].ToString()!,
            Text(document, "title") ?? "Inspection",
            Text(document, "inspection_type_name"),
            Text(document, "category"),
            status,
            ParseDate(Text(document, "due_date")),
            ParseDate(Text(document, "completed_at")),
            overall);
    }

    private static bool IsOverdue(InspectionRecord record, DateTime now) =>
        string.Equals(record.Status, "Overdue", StringComparison.OrdinalIgnoreCase)
        || (record.CompletedAt is null && !FinishedInspectionStatuses.Contains(record.Status ?? "", StringComparer.OrdinalIgnoreCase)
            && record.DueDate is { } due && due.AddDays(1) <= now);

    /// <summary>Inspection stores dates as text: "2026-10-22" or "2026-10-14T10:58:00", UTC.</summary>
    public static DateTime? ParseDate(string? value) =>
        DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var date)
            ? DateTime.SpecifyKind(date, DateTimeKind.Utc)
            : null;

    private static string? Text(BsonDocument document, string name) =>
        document.TryGetValue(name, out var value) && value.IsString && !string.IsNullOrWhiteSpace(value.AsString) ? value.AsString.Trim() : null;
}
