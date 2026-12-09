using A360.Asset.Domain.Entities;
using A360.Repository.Repositories;
using MongoDB.Driver;

namespace A360.Asset.Repository.Repositories;

public interface IAssetAuditResultRepository : IMongoRepository<AssetAuditResult>
{
    /// <summary>Saves the result, replacing the one already recorded for this asset in this audit.</summary>
    Task<AssetAuditResult> RecordAsync(AssetAuditResult result, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AssetAuditResult>> GetByAuditAsync(string auditId, CancellationToken cancellationToken = default);

    Task<int> CountDiscrepanciesAsync(string auditId, CancellationToken cancellationToken = default);
}

public sealed class AssetAuditResultRepository(IMongoDatabase database)
    : MongoRepository<AssetAuditResult>(database.GetCollection<AssetAuditResult>(CollectionName)), IAssetAuditResultRepository, IMongoIndexConfigurator
{
    public const string CollectionName = "asset_audit_results";

    public async Task<AssetAuditResult> RecordAsync(AssetAuditResult result, CancellationToken cancellationToken = default)
    {
        var filter = Builders<AssetAuditResult>.Filter;
        var key = filter.Eq(x => x.AuditId, result.AuditId) & filter.Eq(x => x.AssetRegistrationId, result.AssetRegistrationId);
        var existing = await Find(key).FirstOrDefaultAsync(cancellationToken);
        if (existing is null)
        {
            return await CreateAsync(result, cancellationToken);
        }

        result.Id = existing.Id;
        result.CreatedAt = existing.CreatedAt;
        result.CreatedBy = existing.CreatedBy;
        await UpdateAsync(existing.Id, result, cancellationToken);
        return result;
    }

    public async Task<IReadOnlyList<AssetAuditResult>> GetByAuditAsync(string auditId, CancellationToken cancellationToken = default) =>
        await Find(Builders<AssetAuditResult>.Filter.Eq(x => x.AuditId, auditId)).SortBy(x => x.AssetTag).ToListAsync(cancellationToken);

    public async Task<int> CountDiscrepanciesAsync(string auditId, CancellationToken cancellationToken = default) =>
        (int)await Collection.CountDocumentsAsync(
            Builders<AssetAuditResult>.Filter.Eq(x => x.AuditId, auditId) & Builders<AssetAuditResult>.Filter.Ne(x => x.Result, AssetAuditResultTypes.Found),
            cancellationToken: cancellationToken);

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            new CreateIndexModel<AssetAuditResult>(Builders<AssetAuditResult>.IndexKeys.Ascending(x => x.AuditId).Ascending(x => x.AssetRegistrationId),
                new CreateIndexOptions { Name = "ux_audit_result_asset", Unique = true }),
            new CreateIndexModel<AssetAuditResult>(Builders<AssetAuditResult>.IndexKeys.Ascending(x => x.RecordedAt),
                new CreateIndexOptions { Name = "ix_audit_result_recorded" })
        ], cancellationToken);
}
