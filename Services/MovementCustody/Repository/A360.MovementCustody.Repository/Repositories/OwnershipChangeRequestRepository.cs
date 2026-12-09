using System.Text.RegularExpressions;
using MongoDB.Bson;
using MongoDB.Driver;
using A360.MovementCustody.Domain.Entities;
using A360.Repository.Repositories;

namespace A360.MovementCustody.Repository.Repositories;

public sealed record OwnershipChangeFilter(
    string? Search,
    string? Status,
    string? AssetId,
    DateTime? DecidedFrom,
    string? ClientId);

public interface IOwnershipChangeRequestRepository : IMongoRepository<OwnershipChangeRequest>
{
    /// <summary>Newest first.</summary>
    Task<IReadOnlyCollection<OwnershipChangeRequest>> SearchAsync(OwnershipChangeFilter filter, CancellationToken cancellationToken = default);

    /// <summary>The asset's pending request, if it has one.</summary>
    Task<OwnershipChangeRequest?> GetPendingForAssetAsync(string assetId, CancellationToken cancellationToken = default);
}

public sealed class OwnershipChangeRequestRepository : MongoRepository<OwnershipChangeRequest>,
    IOwnershipChangeRequestRepository,
    IMongoIndexConfigurator
{
    public const string CollectionName = "ownership_change_requests";

    public OwnershipChangeRequestRepository(IMongoDatabase database)
        : base(database.GetCollection<OwnershipChangeRequest>(CollectionName))
    {
    }

    public async Task<IReadOnlyCollection<OwnershipChangeRequest>> SearchAsync(
        OwnershipChangeFilter filter,
        CancellationToken cancellationToken = default)
    {
        var builder = Builders<OwnershipChangeRequest>.Filter;
        var conditions = new List<FilterDefinition<OwnershipChangeRequest>> { builder.Eq(x => x.IsDeleted, false) };

        if (!string.IsNullOrWhiteSpace(filter.ClientId))
        {
            conditions.Add(builder.Eq(x => x.ClientId, filter.ClientId));
        }

        if (!string.IsNullOrWhiteSpace(filter.Status))
        {
            conditions.Add(builder.Eq(x => x.Status, filter.Status));
        }

        if (!string.IsNullOrWhiteSpace(filter.AssetId))
        {
            conditions.Add(builder.Eq(x => x.AssetId, filter.AssetId));
        }

        if (filter.DecidedFrom is not null)
        {
            conditions.Add(builder.Gte(x => x.DecidedAt, filter.DecidedFrom));
        }

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var pattern = new BsonRegularExpression(Regex.Escape(filter.Search.Trim()), "i");
            conditions.Add(builder.Or(
                builder.Regex(x => x.RequestNumber, pattern),
                builder.Regex(x => x.AssetTag, pattern),
                builder.Regex(x => x.AssetName, pattern),
                builder.Regex(x => x.FromOwner, pattern),
                builder.Regex(x => x.ToOwner, pattern)));
        }

        return await Find(builder.And(conditions))
            .SortByDescending(x => x.CreatedAt)
            .ToListAsync(cancellationToken);
    }

    public async Task<OwnershipChangeRequest?> GetPendingForAssetAsync(
        string assetId,
        CancellationToken cancellationToken = default)
    {
        return await Find(x => x.AssetId == assetId && !x.IsDeleted && x.Status == OwnershipChangeStatus.PendingApproval)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task CreateIndexesAsync(CancellationToken cancellationToken = default)
    {
        var keys = Builders<OwnershipChangeRequest>.IndexKeys;
        var indexes = new[]
        {
            new CreateIndexModel<OwnershipChangeRequest>(
                keys.Ascending(x => x.AssetId).Ascending(x => x.Status),
                new CreateIndexOptions { Name = "ix_ownership_change_asset_status" }),
            new CreateIndexModel<OwnershipChangeRequest>(
                keys.Ascending(x => x.ClientId).Ascending(x => x.Status).Descending(x => x.DecidedAt),
                new CreateIndexOptions { Name = "ix_ownership_change_client_status_decided" })
        };

        await Collection.Indexes.CreateManyAsync(indexes, cancellationToken);
    }
}
