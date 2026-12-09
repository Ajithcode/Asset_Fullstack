using System.Text.RegularExpressions;
using MongoDB.Bson;
using MongoDB.Driver;
using A360.MovementCustody.Domain.Entities;
using A360.Repository.Repositories;

namespace A360.MovementCustody.Repository.Repositories;

public sealed record OwnershipAssignmentFilter(
    string? Search,
    string? Status,
    string? AssignmentType,
    string? AssetId,
    string? AssignedToId,
    bool ExpiredOnly,
    string? ClientId,
    bool ReassignmentsOnly = false,
    DateTime? CreatedFrom = null);

public interface IOwnershipAssignmentRepository : IMongoRepository<OwnershipAssignment>
{
    Task<IReadOnlyCollection<OwnershipAssignment>> SearchAsync(OwnershipAssignmentFilter filter, CancellationToken cancellationToken = default);

    /// <summary>The asset's assignments, oldest first.</summary>
    Task<IReadOnlyCollection<OwnershipAssignment>> GetHistoryForAssetAsync(string assetId, CancellationToken cancellationToken = default);

    /// <summary>The asset's Active assignment, if it has one.</summary>
    Task<OwnershipAssignment?> GetActiveForAssetAsync(string assetId, CancellationToken cancellationToken = default);
}

public sealed class OwnershipAssignmentRepository : MongoRepository<OwnershipAssignment>,
    IOwnershipAssignmentRepository,
    IMongoIndexConfigurator
{
    public const string CollectionName = "ownership_assignments";

    public OwnershipAssignmentRepository(IMongoDatabase database)
        : base(database.GetCollection<OwnershipAssignment>(CollectionName))
    {
    }

    public async Task<IReadOnlyCollection<OwnershipAssignment>> SearchAsync(
        OwnershipAssignmentFilter filter,
        CancellationToken cancellationToken = default)
    {
        var builder = Builders<OwnershipAssignment>.Filter;
        var conditions = new List<FilterDefinition<OwnershipAssignment>> { builder.Eq(x => x.IsDeleted, false) };

        if (!string.IsNullOrWhiteSpace(filter.ClientId))
        {
            conditions.Add(builder.Eq(x => x.ClientId, filter.ClientId));
        }

        if (filter.ExpiredOnly)
        {
            conditions.Add(builder.Eq(x => x.Status, OwnershipAssignmentStatus.Active));
            conditions.Add(builder.Lt(x => x.EffectiveTo, DateTime.UtcNow.Date));
        }
        else if (!string.IsNullOrWhiteSpace(filter.Status))
        {
            conditions.Add(builder.Eq(x => x.Status, filter.Status));
        }

        if (!string.IsNullOrWhiteSpace(filter.AssignmentType))
        {
            conditions.Add(builder.Eq(x => x.AssignmentType, filter.AssignmentType));
        }

        if (filter.ReassignmentsOnly)
        {
            conditions.Add(builder.Eq(x => x.IsReassignment, true));
        }

        if (filter.CreatedFrom is not null)
        {
            conditions.Add(builder.Gte(x => x.CreatedAt, filter.CreatedFrom));
        }

        if (!string.IsNullOrWhiteSpace(filter.AssetId))
        {
            conditions.Add(builder.Eq(x => x.AssetId, filter.AssetId));
        }

        if (!string.IsNullOrWhiteSpace(filter.AssignedToId))
        {
            conditions.Add(builder.Eq("assigned_to.id", filter.AssignedToId));
        }

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var pattern = new BsonRegularExpression(Regex.Escape(filter.Search.Trim()), "i");
            conditions.Add(builder.Or(
                builder.Regex(x => x.AssignmentNumber, pattern),
                builder.Regex(x => x.AssetTag, pattern),
                builder.Regex(x => x.AssetName, pattern),
                builder.Regex("assigned_to.name", pattern),
                builder.Regex("assigned_to.code", pattern)));
        }

        return await Find(builder.And(conditions))
            .SortByDescending(x => x.EffectiveFrom)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyCollection<OwnershipAssignment>> GetHistoryForAssetAsync(
        string assetId,
        CancellationToken cancellationToken = default)
    {
        return await Find(x => x.AssetId == assetId && !x.IsDeleted)
            .SortBy(x => x.EffectiveFrom)
            .ToListAsync(cancellationToken);
    }

    public async Task<OwnershipAssignment?> GetActiveForAssetAsync(
        string assetId,
        CancellationToken cancellationToken = default)
    {
        return await Find(x => x.AssetId == assetId && !x.IsDeleted && x.Status == OwnershipAssignmentStatus.Active)
            .SortByDescending(x => x.EffectiveFrom)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task CreateIndexesAsync(CancellationToken cancellationToken = default)
    {
        var keys = Builders<OwnershipAssignment>.IndexKeys;
        var indexes = new[]
        {
            new CreateIndexModel<OwnershipAssignment>(
                keys.Ascending(x => x.AssetId).Ascending(x => x.EffectiveFrom),
                new CreateIndexOptions { Name = "ix_ownership_assignment_asset_effective_from" }),
            new CreateIndexModel<OwnershipAssignment>(
                keys.Ascending(x => x.ClientId).Ascending(x => x.Status).Ascending(x => x.EffectiveTo),
                new CreateIndexOptions { Name = "ix_ownership_assignment_client_status_to" }),
            new CreateIndexModel<OwnershipAssignment>(
                keys.Ascending("assigned_to.id"),
                new CreateIndexOptions { Name = "ix_ownership_assignment_assigned_to" })
        };

        await Collection.Indexes.CreateManyAsync(indexes, cancellationToken);
    }
}
