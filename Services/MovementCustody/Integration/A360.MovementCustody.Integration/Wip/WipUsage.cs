using A360.MovementCustody.Integration.Assets;
using A360.MovementCustody.Integration.Availability;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.MovementCustody.Integration.Wip;

public sealed class WipIntegrationSettings
{
    public const string SectionName = "Wip";

    /// <summary>Jobs in these statuses use their asset now (as well as active allocations).</summary>
    public List<string> ActiveJobStatuses { get; set; } = ["In Progress"];

    /// <summary>Movement types allowed for an asset in use by WIP (taking it to or back from the job site).</summary>
    public List<string> MovementTypesAllowed { get; set; } = ["Deployment", "Return"];
}

/// <summary>A period during which WIP / Operations uses an asset.</summary>
/// <param name="Kind">Allocation or Job.</param>
/// <param name="End">Null: until released / finished.</param>
public sealed record WipUsage(string AssetReference, string Kind, string Reference, string? Job, string? Project, DateTime Start, DateTime? End);

/// <summary>Read-only port to WIP / Operations.</summary>
public interface IWipUsageReader
{
    /// <summary>Active allocations and running jobs of these asset references overlapping from–to.</summary>
    Task<IReadOnlyList<WipUsage>> GetAsync(IReadOnlyCollection<string> assetReferences, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default);
}

/// <summary>Reads WIP's wip_asset_allocations and job_masters (same database). WIP names assets by registration id or tag.</summary>
public sealed class MongoWipUsageReader(IMongoDatabase database, WipIntegrationSettings settings) : IWipUsageReader
{
    public Task<IReadOnlyList<WipUsage>> GetAsync(
        IReadOnlyCollection<string> assetReferences, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default) =>
        SourceRead.RunAsync(SourceModules.Wip, "read WIP allocations and jobs", () => ReadAsync(assetReferences, fromUtc, toUtc, cancellationToken));

    private async Task<IReadOnlyList<WipUsage>> ReadAsync(
        IReadOnlyCollection<string> assetReferences, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken)
    {
        if (assetReferences.Count == 0)
        {
            return [];
        }

        var filter = Builders<BsonDocument>.Filter;
        var keys = new BsonArray(assetReferences);
        var caseInsensitive = new FindOptions { Collation = new Collation("en", strength: CollationStrength.Secondary) };
        var openEnded = filter.Exists("allocated_to", false) | filter.Eq("allocated_to", BsonNull.Value);

        var allocations = await database.GetCollection<BsonDocument>("wip_asset_allocations")
            .Find(filter.In("asset_id", keys) & filter.Eq("status", "Active") & filter.Ne("is_deleted", true)
                  & filter.Lt("allocated_from", toUtc) & (openEnded | filter.Gt("allocated_to", fromUtc)), caseInsensitive)
            .ToListAsync(cancellationToken);

        var jobs = settings.ActiveJobStatuses.Count == 0
            ? []
            : await database.GetCollection<BsonDocument>("job_masters")
                .Find(filter.In("asset_id", keys) & filter.In("status", settings.ActiveJobStatuses) & filter.Ne("is_deleted", true)
                      & (filter.Exists("planned_end_date", false) | filter.Eq("planned_end_date", BsonNull.Value) | filter.Gt("planned_end_date", fromUtc)),
                    caseInsensitive)
                .ToListAsync(cancellationToken);

        return allocations.Select(document => new WipUsage(
                Text(document, "asset_id")!, "Allocation", Text(document, "allocation_number") ?? document["_id"].ToString()!,
                Text(document, "job_id"), Text(document, "project_id"),
                Date(document, "allocated_from") ?? fromUtc, Date(document, "allocated_to")))
            .Concat(jobs.Select(document => new WipUsage(
                Text(document, "asset_id")!, "Job", Text(document, "job_id") ?? document["_id"].ToString()!,
                Text(document, "job_name"), Text(document, "project_id"),
                Date(document, "planned_start_date") ?? fromUtc, Date(document, "planned_end_date"))))
            .ToList();
    }

    private static string? Text(BsonDocument document, string name) =>
        document.TryGetValue(name, out var value) && value.IsString && !string.IsNullOrWhiteSpace(value.AsString) ? value.AsString.Trim() : null;

    private static DateTime? Date(BsonDocument document, string name) =>
        document.TryGetValue(name, out var value) && value.IsValidDateTime ? value.ToUniversalTime() : null;
}

/// <summary>
/// An asset allocated to a WIP job / project, or worked on by a running job, in the period cannot be checked out,
/// reserved or moved (except by the allowed movement types). Runs inside the save transaction.
/// </summary>
public sealed class WipRule(IWipUsageReader wip, IAssetCatalog assets, WipIntegrationSettings settings) : IAvailabilityRule
{
    public int Order => 50;

    public async Task<IReadOnlyList<AvailabilityBlock>> CheckAsync(AvailabilityRequest request, CancellationToken cancellationToken)
    {
        var found = await assets.GetManyAsync(request.AssetIds, cancellationToken);
        var owner = new Dictionary<string, AssetSnapshot>(StringComparer.OrdinalIgnoreCase);
        foreach (var asset in found.Values)
        {
            if (request.Operation == AvailabilityOperation.Movement && request.MovementTypeOf(asset.Id) is { } type
                && settings.MovementTypesAllowed.Contains(type, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            foreach (var key in asset.Keys)
            {
                owner.TryAdd(key, asset);
            }
        }

        if (owner.Count == 0)
        {
            return [];
        }

        var to = request.ToUtc > request.FromUtc ? request.ToUtc : request.FromUtc.AddMinutes(1);
        var usages = await wip.GetAsync(owner.Keys.ToList(), request.FromUtc, to, cancellationToken);
        return usages
            .Select(usage => (Usage: usage, Asset: owner.GetValueOrDefault(usage.AssetReference)))
            .Where(item => item.Asset is not null)
            .Select(item => new AvailabilityBlock(item.Asset!.Id, SourceModules.Wip, Reason(item.Asset!, item.Usage), item.Usage.Reference))
            .DistinctBy(block => (block.AssetId, block.Reference))
            .ToList();
    }

    private static string Reason(AssetSnapshot asset, WipUsage usage)
    {
        var work = new[] { usage.Job, usage.Project }.FirstOrDefault(part => !string.IsNullOrWhiteSpace(part)) ?? usage.Reference;
        var until = usage.End is { } end ? $" until {end:dd MMM yyyy HH:mm} UTC" : "";
        return usage.Kind == "Job"
            ? $"{asset.Code} is in use by WIP job {usage.Reference}{(usage.Job is null ? "" : $" ({usage.Job})")}{until}"
            : $"{asset.Code} is allocated to {work}{until}";
    }
}
