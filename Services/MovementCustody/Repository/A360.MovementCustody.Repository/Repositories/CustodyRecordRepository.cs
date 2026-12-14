using System.Text.RegularExpressions;
using MongoDB.Bson;
using MongoDB.Driver;
using A360.MovementCustody.Domain.Entities;
using A360.Repository.Repositories;

namespace A360.MovementCustody.Repository.Repositories;

public sealed record CustodyRecordFilter(
    string? Search,
    string? Status,
    string? AssetId,
    string? CustodianId,
    bool OverdueOnly,
    string? ClientId);

public interface ICustodyRecordRepository : IMongoRepository<CustodyRecord>
{
    Task<IReadOnlyCollection<CustodyRecord>> SearchAsync(CustodyRecordFilter filter, CancellationToken cancellationToken = default);

    /// <summary>The asset's chain of custody, oldest first.</summary>
    Task<IReadOnlyCollection<CustodyRecord>> GetHistoryForAssetAsync(string assetId, CancellationToken cancellationToken = default);

    /// <summary>The asset's open (Checked Out) record, if it is in someone's custody now.</summary>
    Task<CustodyRecord?> GetCurrentForAssetAsync(string assetId, CancellationToken cancellationToken = default);

    /// <summary>Records still in custody, plus those handed over since <paramref name="since"/> (Custody Compliance).</summary>
    Task<IReadOnlyList<CustodyRecord>> GetForComplianceAsync(DateTime since, string? clientId, CancellationToken cancellationToken = default);
}

public sealed class CustodyRecordRepository : MongoRepository<CustodyRecord>,
    ICustodyRecordRepository,
    IMongoIndexConfigurator
{
    public const string CollectionName = "custody_records";

    public CustodyRecordRepository(IMongoDatabase database)
        : base(database.GetCollection<CustodyRecord>(CollectionName))
    {
    }

    public async Task<IReadOnlyCollection<CustodyRecord>> SearchAsync(
        CustodyRecordFilter filter,
        CancellationToken cancellationToken = default)
    {
        var builder = Builders<CustodyRecord>.Filter;
        var conditions = new List<FilterDefinition<CustodyRecord>> { builder.Eq(x => x.IsDeleted, false) };

        if (!string.IsNullOrWhiteSpace(filter.ClientId))
        {
            conditions.Add(builder.Eq(x => x.ClientId, filter.ClientId));
        }

        if (filter.OverdueOnly)
        {
            conditions.Add(builder.Eq(x => x.Status, CustodyStatus.CheckedOut));
            conditions.Add(builder.Lt(x => x.ExpectedReturnDate, DateTime.UtcNow));
        }
        else if (!string.IsNullOrWhiteSpace(filter.Status))
        {
            conditions.Add(builder.Eq(x => x.Status, filter.Status));
        }

        if (!string.IsNullOrWhiteSpace(filter.AssetId))
        {
            conditions.Add(builder.Eq(x => x.AssetId, filter.AssetId));
        }

        if (!string.IsNullOrWhiteSpace(filter.CustodianId))
        {
            conditions.Add(builder.Eq(x => x.Custodian.CustodianId, filter.CustodianId));
        }

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var pattern = new BsonRegularExpression(Regex.Escape(filter.Search.Trim()), "i");
            conditions.Add(builder.Or(
                builder.Regex(x => x.CustodyNumber, pattern),
                builder.Regex(x => x.AssetTag, pattern),
                builder.Regex(x => x.AssetName, pattern),
                builder.Regex("custodian.custodian_name", pattern),
                builder.Regex("custodian.custodian_code", pattern)));
        }

        return await Find(builder.And(conditions))
            .SortByDescending(x => x.CheckedOutAt)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyCollection<CustodyRecord>> GetHistoryForAssetAsync(
        string assetId,
        CancellationToken cancellationToken = default)
    {
        return await Find(x => x.AssetId == assetId && !x.IsDeleted)
            .SortBy(x => x.CheckedOutAt)
            .ToListAsync(cancellationToken);
    }

    public async Task<CustodyRecord?> GetCurrentForAssetAsync(
        string assetId,
        CancellationToken cancellationToken = default)
    {
        return await Find(x => x.AssetId == assetId && !x.IsDeleted && x.Status == CustodyStatus.CheckedOut)
            .SortByDescending(x => x.CheckedOutAt)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<CustodyRecord>> GetForComplianceAsync(
        DateTime since,
        string? clientId,
        CancellationToken cancellationToken = default)
    {
        var builder = Builders<CustodyRecord>.Filter;
        var filter = builder.Eq(x => x.IsDeleted, false)
                     & builder.Or(builder.Eq(x => x.Status, CustodyStatus.CheckedOut), builder.Gte(x => x.CheckedOutAt, since));
        if (!string.IsNullOrWhiteSpace(clientId))
        {
            filter &= builder.Eq(x => x.ClientId, clientId);
        }

        return await Find(filter).ToListAsync(cancellationToken);
    }

    public async Task CreateIndexesAsync(CancellationToken cancellationToken = default)
    {
        var keys = Builders<CustodyRecord>.IndexKeys;
        var indexes = new[]
        {
            new CreateIndexModel<CustodyRecord>(
                keys.Ascending(x => x.AssetId).Ascending(x => x.CheckedOutAt),
                new CreateIndexOptions { Name = "ix_custody_record_asset_checked_out_at" }),
            new CreateIndexModel<CustodyRecord>(
                keys.Ascending(x => x.ClientId).Ascending(x => x.Status).Ascending(x => x.ExpectedReturnDate),
                new CreateIndexOptions { Name = "ix_custody_record_client_status_due" }),
            new CreateIndexModel<CustodyRecord>(
                keys.Ascending("custodian.custodian_id"),
                new CreateIndexOptions { Name = "ix_custody_record_custodian" })
        };

        await Collection.Indexes.CreateManyAsync(indexes, cancellationToken);
    }
}
