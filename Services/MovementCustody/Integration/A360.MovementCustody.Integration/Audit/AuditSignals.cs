using A360.MovementCustody.Integration.Assets;
using A360.MovementCustody.Integration.Availability;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.MovementCustody.Integration.Audit;

public sealed class AuditIntegrationSettings
{
    public const string SectionName = "Audit";

    public bool WorkerEnabled { get; set; } = true;
    public int WorkerIntervalSeconds { get; set; } = 60;

    /// <summary>First run: read results recorded this far back.</summary>
    public int BootstrapHours { get; set; } = 720;

    /// <summary>Open a Missing Asset exception for a Missing result.</summary>
    public bool RaiseMissingExceptions { get; set; } = true;
    public string MissingSeverity { get; set; } = "High";

    /// <summary>A later Found (or Misplaced / Damaged) result resolves the asset's open Missing Asset exception.</summary>
    public bool ResolveMissingWhenFound { get; set; } = true;

    /// <summary>Refuse operations an active compliance hold blocks.</summary>
    public bool EnforceComplianceHolds { get; set; } = true;
}

/// <summary>An auditor's result for one asset, from Audit &amp; Compliance (asset_audit_results).</summary>
/// <param name="Result">Found, Missing, Misplaced or Damaged.</param>
public sealed record AuditVerification(
    string ResultId, string AuditId, string AuditReference, string AssetReference, string Result, string? VerifiedLocation,
    string? VerifiedLocationId, string? VerificationMethod, string? VerifiedBy, DateTime VerifiedAt, DateTime RecordedAt, string? Remarks)
{
    public bool IsMissing => string.Equals(Result, "Missing", StringComparison.OrdinalIgnoreCase);
}

/// <summary>A compliance restriction on an asset (asset_compliance_holds).</summary>
/// <param name="BlockedOperations">Empty: all operations.</param>
public sealed record ComplianceHold(
    string AssetReference, string HoldNumber, string HoldType, string Reason, IReadOnlyList<string> BlockedOperations, DateTime From, DateTime? Until)
{
    public bool Blocks(AvailabilityOperation operation) =>
        BlockedOperations.Count == 0 || BlockedOperations.Contains(operation.ToString(), StringComparer.OrdinalIgnoreCase);
}

/// <summary>Read-only ports to Audit &amp; Compliance.</summary>
public interface IAuditResultFeed
{
    /// <summary>Results recorded after <paramref name="since"/>, oldest first.</summary>
    Task<IReadOnlyList<AuditVerification>> GetRecordedSinceAsync(DateTime since, int limit, CancellationToken cancellationToken = default);
}

public interface IComplianceHoldReader
{
    Task<IReadOnlyList<ComplianceHold>> GetActiveAsync(IReadOnlyCollection<string> assetReferences, CancellationToken cancellationToken = default);
}

public sealed class MongoAuditResultFeed(IMongoDatabase database) : IAuditResultFeed
{
    public Task<IReadOnlyList<AuditVerification>> GetRecordedSinceAsync(DateTime since, int limit, CancellationToken cancellationToken = default) =>
        SourceRead.RunAsync(SourceModules.AuditCompliance, "read audit results", async () =>
        {
            var documents = await database.GetCollection<BsonDocument>("asset_audit_results")
                .Find(Builders<BsonDocument>.Filter.Gt("recorded_at", since) & Builders<BsonDocument>.Filter.Ne("is_deleted", true))
                .Sort(Builders<BsonDocument>.Sort.Ascending("recorded_at")).Limit(limit)
                .ToListAsync(cancellationToken);
            return (IReadOnlyList<AuditVerification>)documents
                .Where(d => Text(d, "asset_registration_id") is not null && Text(d, "result") is not null)
                .Select(d => new AuditVerification(
                    d["_id"].ToString()!, Text(d, "audit_id") ?? "", Text(d, "audit_reference") ?? "", Text(d, "asset_registration_id")!,
                    Text(d, "result")!, Text(d, "verified_location"), Text(d, "verified_location_id"), Text(d, "verification_method"),
                    Text(d, "verified_by"), Date(d, "verified_at") ?? Date(d, "recorded_at")!.Value, Date(d, "recorded_at")!.Value, Text(d, "remarks")))
                .ToList();
        });

    internal static string? Text(BsonDocument document, string name) =>
        document.TryGetValue(name, out var value) && value.IsString && !string.IsNullOrWhiteSpace(value.AsString) ? value.AsString.Trim() : null;

    internal static DateTime? Date(BsonDocument document, string name) =>
        document.TryGetValue(name, out var value) && value.IsValidDateTime ? value.ToUniversalTime() : null;
}

public sealed class MongoComplianceHoldReader(IMongoDatabase database, TimeProvider? clock = null) : IComplianceHoldReader
{
    public Task<IReadOnlyList<ComplianceHold>> GetActiveAsync(IReadOnlyCollection<string> assetReferences, CancellationToken cancellationToken = default) =>
        SourceRead.RunAsync(SourceModules.AuditCompliance, "read compliance holds", async () =>
        {
            if (assetReferences.Count == 0)
            {
                return (IReadOnlyList<ComplianceHold>)[];
            }

            var now = (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;
            var filter = Builders<BsonDocument>.Filter;
            var documents = await database.GetCollection<BsonDocument>("asset_compliance_holds")
                .Find(filter.In("asset_registration_id", new BsonArray(assetReferences)) & filter.Eq("active", true) & filter.Ne("is_deleted", true)
                      & (filter.Eq("until", BsonNull.Value) | filter.Exists("until", false) | filter.Gt("until", now)),
                    new FindOptions { Collation = new Collation("en", strength: CollationStrength.Secondary) })
                .ToListAsync(cancellationToken);
            return (IReadOnlyList<ComplianceHold>)documents.Select(d => new ComplianceHold(
                    MongoAuditResultFeed.Text(d, "asset_registration_id")!,
                    MongoAuditResultFeed.Text(d, "hold_number") ?? d["_id"].ToString()!,
                    MongoAuditResultFeed.Text(d, "hold_type") ?? "Compliance hold",
                    MongoAuditResultFeed.Text(d, "reason") ?? "",
                    d.TryGetValue("blocked_operations", out var ops) && ops.IsBsonArray
                        ? ops.AsBsonArray.Where(v => v.IsString).Select(v => v.AsString).ToList()
                        : [],
                    MongoAuditResultFeed.Date(d, "from") ?? DateTime.MinValue,
                    MongoAuditResultFeed.Date(d, "until")))
                .ToList();
        });
}

/// <summary>
/// Compliance restrictions: an active hold (legal hold, regulatory, quarantine...) blocks the operations it lists for
/// any period that overlaps it. Runs inside the save transaction.
/// </summary>
public sealed class ComplianceRule(IComplianceHoldReader holds, IAssetCatalog assets, AuditIntegrationSettings settings) : IAvailabilityRule
{
    public int Order => 70;

    public async Task<IReadOnlyList<AvailabilityBlock>> CheckAsync(AvailabilityRequest request, CancellationToken cancellationToken)
    {
        if (!settings.EnforceComplianceHolds)
        {
            return [];
        }

        var found = await assets.GetManyAsync(request.AssetIds, cancellationToken);
        var owner = new Dictionary<string, AssetSnapshot>(StringComparer.OrdinalIgnoreCase);
        foreach (var asset in found.Values)
        {
            owner.TryAdd(asset.Code, asset);
        }

        if (owner.Count == 0)
        {
            return [];
        }

        return (await holds.GetActiveAsync(owner.Keys.ToList(), cancellationToken))
            .Where(hold => hold.Blocks(request.Operation) && hold.From < request.ToUtc && (hold.Until is null || hold.Until > request.FromUtc)
                           && owner.ContainsKey(hold.AssetReference))
            .Select(hold => new AvailabilityBlock(owner[hold.AssetReference].Id, SourceModules.AuditCompliance,
                $"{owner[hold.AssetReference].Code} is under {hold.HoldType.ToLowerInvariant()} {hold.HoldNumber}: {hold.Reason}", hold.HoldNumber))
            .ToList();
    }
}
