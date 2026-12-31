using A360.AuditCompliance.Domain.AssetAudit;
using A360.Domain.Entities;
using A360.Repository.Repositories;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.AuditCompliance.Repository.AssetAudit;

public abstract class VersionedRepository<T>(IMongoCollection<T> collection) : MongoRepository<T>(collection), IMongoIndexConfigurator
    where T : VersionedEntity
{
    protected static readonly FilterDefinitionBuilder<T> F = Builders<T>.Filter;

    /// <summary>Not deleted, and the client's own or shared by every client; a null client sees everything (as in the other services).</summary>
    protected static FilterDefinition<T> Visible(string? clientId)
    {
        var visible = F.Ne(x => x.IsDeleted, true);
        return string.IsNullOrWhiteSpace(clientId) ? visible : visible & F.In(x => x.ClientId, new[] { clientId, null });
    }

    /// <summary>False when somebody else saved the record since it was read.</summary>
    public async Task<bool> SaveAsync(T entity, CancellationToken cancellationToken = default)
    {
        var read = entity.Version;
        entity.Version = read + 1;
        var result = await Collection.ReplaceOneAsync(F.Eq(x => x.Id, entity.Id) & F.Eq(x => x.Version, read), entity, cancellationToken: cancellationToken);
        if (result.MatchedCount == 1) return true;
        entity.Version = read;
        return false;
    }

    public abstract Task CreateIndexesAsync(CancellationToken cancellationToken = default);
}

public sealed class AuditCampaignRepository(IMongoDatabase database) : VersionedRepository<AuditCampaign>(database.GetCollection<AuditCampaign>(CollectionName))
{
    public const string CollectionName = "audit_campaigns";

    public async Task<IReadOnlyList<AuditCampaign>> ListAsync(string? clientId, CancellationToken cancellationToken = default) =>
        await Find(Visible(clientId)).SortBy(x => x.Start).ThenBy(x => x.Code).ToListAsync(cancellationToken);

    public async Task<AuditCampaign?> GetByCodeAsync(string code, string? clientId, CancellationToken cancellationToken = default)
    {
        var found = await Find(Visible(clientId) & F.Eq(x => x.Code, code.Trim().ToUpperInvariant())).ToListAsync(cancellationToken);
        return found.FirstOrDefault(x => x.ClientId == clientId) ?? found.FirstOrDefault();
    }

    /// <summary>Campaigns in progress that end on or before the date, of every client.</summary>
    public async Task<IReadOnlyList<AuditCampaign>> EndingAsync(DateTime date, CancellationToken cancellationToken = default) =>
        await Find(F.Ne(x => x.IsDeleted, true) & F.Eq(x => x.Status, CampaignStatuses.InProgress) & F.Lte(x => x.End, date)).ToListAsync(cancellationToken);

    public override Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateOneAsync(new CreateIndexModel<AuditCampaign>(
            Builders<AuditCampaign>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Code),
            new CreateIndexOptions<AuditCampaign> { Name = "ux_audit_campaign_code", Unique = true, PartialFilterExpression = F.Eq(x => x.IsDeleted, false) }),
            cancellationToken: cancellationToken);
}

/// <param name="Checked">Every asset that isn't "Not Checked".</param>
public sealed record CampaignCounts(int Total, int Checked, int Verified, int Variance, int NotFound)
{
    public static readonly CampaignCounts None = new(0, 0, 0, 0, 0);

    public double Progress => Total == 0 ? 0 : Math.Floor(100.0 * Checked / Total);

    public double? Accuracy => Verified + Variance + NotFound is > 0 and var judged ? Math.Round(100.0 * Verified / judged, 1) : null;

    public static CampaignCounts Of(IEnumerable<(string Status, int Count)> groups)
    {
        var by = groups.GroupBy(g => g.Status).ToDictionary(g => g.Key, g => g.Sum(x => x.Count));
        int Get(string status) => by.GetValueOrDefault(status);
        var total = by.Values.Sum();
        return new CampaignCounts(total, total - Get(AuditStatuses.NotChecked), Get(AuditStatuses.Verified), Get(AuditStatuses.Variance), Get(AuditStatuses.NotFound));
    }
}

public sealed class CampaignAssetRepository(IMongoDatabase database) : VersionedRepository<CampaignAsset>(database.GetCollection<CampaignAsset>(CollectionName))
{
    public const string CollectionName = "audit_campaign_assets";

    /// <summary>The campaign's assets in key order, found extras last.</summary>
    public async Task<List<CampaignAsset>> GetAsync(string campaignId, CancellationToken cancellationToken = default)
    {
        var rows = await Find(F.Ne(x => x.IsDeleted, true) & F.Eq(x => x.CampaignId, campaignId)).ToListAsync(cancellationToken);
        return [.. rows.OrderBy(x => x.IsExtra).ThenBy(x => x.Key.Length).ThenBy(x => x.Key, StringComparer.Ordinal)];
    }

    /// <summary>Per campaign, the assets of the register by audit status (found extras are not in scope).</summary>
    public async Task<Dictionary<string, CampaignCounts>> CountAsync(IReadOnlyCollection<string> campaignIds, CancellationToken cancellationToken = default)
    {
        var groups = await Collection.Aggregate()
            .Match(F.Ne(x => x.IsDeleted, true) & F.In(x => x.CampaignId, campaignIds) & F.Regex(x => x.Key, new BsonRegularExpression("^R-")))
            .Group(new BsonDocument { { "_id", new BsonDocument { { "c", "$campaign_id" }, { "s", "$audit_status" } } }, { "n", new BsonDocument("$sum", 1) } })
            .ToListAsync(cancellationToken);
        return groups.GroupBy(g => g["_id"]["c"].AsString).ToDictionary(g => g.Key, g => CampaignCounts.Of(g.Select(x => (x["_id"]["s"].AsString, x["n"].ToInt32()))));
    }

    /// <summary>The same per site name, for the Audit Tasks tab.</summary>
    public async Task<ILookup<string, (string? Site, CampaignCounts Counts)>> CountBySiteAsync(IReadOnlyCollection<string> campaignIds, CancellationToken cancellationToken = default)
    {
        var groups = await Collection.Aggregate()
            .Match(F.Ne(x => x.IsDeleted, true) & F.In(x => x.CampaignId, campaignIds) & F.Regex(x => x.Key, new BsonRegularExpression("^R-")))
            .Group(new BsonDocument { { "_id", new BsonDocument { { "c", "$campaign_id" }, { "l", "$site_name" }, { "s", "$audit_status" } } }, { "n", new BsonDocument("$sum", 1) } })
            .ToListAsync(cancellationToken);
        return groups.GroupBy(g => (Campaign: g["_id"]["c"].AsString, Site: g["_id"].AsBsonDocument.GetValue("l", BsonNull.Value) is { IsString: true } site ? site.AsString : null))
            .ToLookup(g => g.Key.Campaign, g => (g.Key.Site, CampaignCounts.Of(g.Select(x => (x["_id"]["s"].AsString, x["n"].ToInt32())))));
    }

    /// <summary>The checked assets of these campaigns.</summary>
    public async Task<List<CampaignAsset>> CheckedAsync(IReadOnlyCollection<string> campaignIds, CancellationToken cancellationToken = default) =>
        await Find(F.Ne(x => x.IsDeleted, true) & F.In(x => x.CampaignId, campaignIds) & F.Ne(x => x.ReconStatus, null)).ToListAsync(cancellationToken);

    public async Task<List<CampaignAsset>> ByIdsAsync(IReadOnlyCollection<string> ids, CancellationToken cancellationToken = default) =>
        await Find(F.Ne(x => x.IsDeleted, true) & F.In(x => x.Id, ids.Where(MongoObjectId.IsValid))).ToListAsync(cancellationToken);

    public Task AddAsync(IReadOnlyCollection<CampaignAsset> assets, CancellationToken cancellationToken = default)
    {
        foreach (var asset in assets) asset.Id ??= MongoObjectId.Create();
        return assets.Count == 0 ? Task.CompletedTask : Collection.InsertManyAsync(assets, cancellationToken: cancellationToken);
    }

    public Task RemoveAllAsync(string campaignId, CancellationToken cancellationToken = default) =>
        Collection.UpdateManyAsync(F.Eq(x => x.CampaignId, campaignId), Builders<CampaignAsset>.Update.Set(x => x.IsDeleted, true).Inc(x => x.Version, 1), cancellationToken: cancellationToken);

    /// <summary>Approves whatever still waits for a decision.</summary>
    public Task ApprovePendingAsync(string campaignId, string? by, DateTime at, CancellationToken cancellationToken = default) =>
        Collection.UpdateManyAsync(
            F.Ne(x => x.IsDeleted, true) & F.Eq(x => x.CampaignId, campaignId) & F.Eq(x => x.ApprovalStatus, ApprovalStatuses.Pending),
            Builders<CampaignAsset>.Update.Set(x => x.ApprovalStatus, ApprovalStatuses.Approved).Set(x => x.DecidedBy, by).Set(x => x.DecidedOn, at).Inc(x => x.Version, 1),
            cancellationToken: cancellationToken);

    public override Task CreateIndexesAsync(CancellationToken cancellationToken = default)
    {
        var keys = Builders<CampaignAsset>.IndexKeys;
        return Collection.Indexes.CreateManyAsync(
        [
            new CreateIndexModel<CampaignAsset>(keys.Ascending(x => x.CampaignId).Ascending(x => x.Key),
                new CreateIndexOptions<CampaignAsset> { Name = "ux_audit_campaign_asset_key", Unique = true, PartialFilterExpression = F.Eq(x => x.IsDeleted, false) }),
            new CreateIndexModel<CampaignAsset>(keys.Ascending(x => x.CampaignId).Ascending(x => x.RegistrationId),
                new CreateIndexOptions<CampaignAsset>
                {
                    Name = "ux_audit_campaign_asset_registration", Unique = true,
                    PartialFilterExpression = F.Eq(x => x.IsDeleted, false) & F.Type(x => x.RegistrationId, BsonType.String)
                })
        ], cancellationToken);
    }
}

public sealed class AuditFindingRepository(IMongoDatabase database) : VersionedRepository<AuditFinding>(database.GetCollection<AuditFinding>(CollectionName))
{
    public const string CollectionName = "audit_findings";

    public async Task<IReadOnlyList<AuditFinding>> ListAsync(string? clientId, CancellationToken cancellationToken = default) =>
        await Find(Visible(clientId)).SortBy(x => x.CreatedAt).ToListAsync(cancellationToken);

    public async Task<AuditFinding?> GetByNumberAsync(string number, string? clientId, CancellationToken cancellationToken = default) =>
        await Find(Visible(clientId) & F.Eq(x => x.Number, number.Trim().ToUpperInvariant())).FirstOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<AuditFinding>> OfCampaignAsync(string campaignId, CancellationToken cancellationToken = default) =>
        await Find(F.Ne(x => x.IsDeleted, true) & F.Eq(x => x.CampaignId, campaignId)).ToListAsync(cancellationToken);

    public override Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateOneAsync(new CreateIndexModel<AuditFinding>(
            Builders<AuditFinding>.IndexKeys.Ascending(x => x.CampaignId), new CreateIndexOptions { Name = "ix_audit_finding_campaign" }), cancellationToken: cancellationToken);
}

public sealed class AssetAuditSettingsRepository(IMongoDatabase database) : VersionedRepository<AssetAuditSettings>(database.GetCollection<AssetAuditSettings>(CollectionName))
{
    public const string CollectionName = "asset_audit_settings";

    /// <summary>The client's own settings, else the shared ones, else the defaults (not stored: no id).</summary>
    public async Task<AssetAuditSettings> GetAsync(string? clientId, CancellationToken cancellationToken = default)
    {
        var found = await Find(F.In(x => x.ClientId, new[] { clientId, null })).ToListAsync(cancellationToken);
        return found.FirstOrDefault(x => x.ClientId == clientId) ?? found.FirstOrDefault() ?? new AssetAuditSettings();
    }

    /// <summary>Saves the client's own record; false when somebody else saved it meanwhile.</summary>
    public async Task<bool> SaveForAsync(AssetAuditSettings settings, string? clientId, CancellationToken cancellationToken = default)
    {
        if (settings.Id is not null && settings.ClientId == clientId) return await SaveAsync(settings, cancellationToken);
        settings.Id = MongoObjectId.Create();
        settings.ClientId = clientId;
        settings.Version = 0;
        try
        {
            await CreateAsync(settings, cancellationToken);
            return true;
        }
        catch (MongoWriteException exception) when (exception.WriteError.Category == ServerErrorCategory.DuplicateKey)
        {
            return false;
        }
    }

    public override Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateOneAsync(new CreateIndexModel<AssetAuditSettings>(
            Builders<AssetAuditSettings>.IndexKeys.Ascending(x => x.ClientId), new CreateIndexOptions { Name = "ux_asset_audit_settings", Unique = true }), cancellationToken: cancellationToken);
}
