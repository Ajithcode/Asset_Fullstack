using System.Text.RegularExpressions;
using MongoDB.Bson;
using MongoDB.Driver;
using A360.Administration.Domain.Entities;
using A360.Domain.Policies;
using A360.Repository.Repositories;

namespace A360.Administration.Repository.Repositories;

public sealed record MovementCustodyPolicyFilter(
    string? PolicyType,
    string? ScopeLevel,
    string? ScopeId,
    string? Status,
    string? Search,
    string? ClientId);

public interface IMovementCustodyPolicyRepository : IMongoRepository<MovementCustodyPolicy>
{
    Task<MovementCustodyPolicy?> GetByPolicyIdAsync(string policyId, CancellationToken cancellationToken = default);

    Task<IReadOnlyCollection<MovementCustodyPolicy>> SearchAsync(MovementCustodyPolicyFilter filter, CancellationToken cancellationToken = default);

    /// <summary>Active, not deleted policies of the type in effect at <paramref name="at"/>, for the client and shared (no client) ones.</summary>
    Task<IReadOnlyCollection<MovementCustodyPolicy>> GetEffectiveAsync(
        string policyType, string? clientId, DateTime at, CancellationToken cancellationToken = default);

    /// <summary>Another active policy of the same type and scope whose period overlaps (excluding <paramref name="excludePolicyId"/>).</summary>
    Task<MovementCustodyPolicy?> FindOverlapAsync(MovementCustodyPolicy policy, string? excludePolicyId, CancellationToken cancellationToken = default);
}

public sealed class MovementCustodyPolicyRepository
    : MongoRepository<MovementCustodyPolicy>, IMovementCustodyPolicyRepository, IMongoIndexConfigurator
{
    public const string CollectionName = MovementCustodyPolicyTypes.CollectionName;
    public const string ActiveStatus = "Active";

    public MovementCustodyPolicyRepository(IMongoDatabase database)
        : base(database.GetCollection<MovementCustodyPolicy>(CollectionName))
    {
    }

    public async Task<MovementCustodyPolicy?> GetByPolicyIdAsync(string policyId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(policyId))
        {
            return null;
        }

        return await Find(policy => policy.PolicyId == policyId && !policy.IsDeleted).FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<IReadOnlyCollection<MovementCustodyPolicy>> SearchAsync(
        MovementCustodyPolicyFilter filter, CancellationToken cancellationToken = default)
    {
        var builder = Builders<MovementCustodyPolicy>.Filter;
        var query = builder.Eq(policy => policy.IsDeleted, false);

        if (!string.IsNullOrWhiteSpace(filter.PolicyType))
        {
            query &= builder.Regex(policy => policy.PolicyType, ExactIgnoreCase(filter.PolicyType));
        }

        if (!string.IsNullOrWhiteSpace(filter.ScopeLevel))
        {
            query &= builder.Regex(policy => policy.ScopeLevel, ExactIgnoreCase(filter.ScopeLevel));
        }

        if (!string.IsNullOrWhiteSpace(filter.ScopeId))
        {
            query &= builder.Eq(policy => policy.ScopeId, filter.ScopeId.Trim());
        }

        if (!string.IsNullOrWhiteSpace(filter.Status))
        {
            query &= builder.Regex(policy => policy.Status, ExactIgnoreCase(filter.Status));
        }

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var pattern = new BsonRegularExpression(Regex.Escape(filter.Search.Trim()), "i");
            query &= builder.Or(builder.Regex(policy => policy.PolicyName, pattern), builder.Regex(policy => policy.ScopeName, pattern));
        }

        if (!string.IsNullOrWhiteSpace(filter.ClientId))
        {
            query &= builder.Or(builder.Eq(policy => policy.ClientId, filter.ClientId), builder.Eq(policy => policy.ClientId, null));
        }

        return await Find(query)
            .SortBy(policy => policy.PolicyType)
            .ThenBy(policy => policy.ScopeLevel)
            .ThenBy(policy => policy.PolicyName)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyCollection<MovementCustodyPolicy>> GetEffectiveAsync(
        string policyType, string? clientId, DateTime at, CancellationToken cancellationToken = default)
    {
        var builder = Builders<MovementCustodyPolicy>.Filter;
        var query = builder.Eq(policy => policy.IsDeleted, false)
            & builder.Eq(policy => policy.PolicyType, policyType)
            & builder.Regex(policy => policy.Status, ExactIgnoreCase(ActiveStatus))
            & builder.Or(builder.Eq(policy => policy.EffectiveFrom, null), builder.Lte(policy => policy.EffectiveFrom, at))
            & builder.Or(builder.Eq(policy => policy.EffectiveTo, null), builder.Gt(policy => policy.EffectiveTo, at));

        query &= string.IsNullOrWhiteSpace(clientId)
            ? builder.Empty
            : builder.Or(builder.Eq(policy => policy.ClientId, clientId), builder.Eq(policy => policy.ClientId, null));

        return await Find(query).ToListAsync(cancellationToken);
    }

    public async Task<MovementCustodyPolicy?> FindOverlapAsync(
        MovementCustodyPolicy policy, string? excludePolicyId, CancellationToken cancellationToken = default)
    {
        var builder = Builders<MovementCustodyPolicy>.Filter;
        var query = builder.Eq(other => other.IsDeleted, false)
            & builder.Eq(other => other.PolicyType, policy.PolicyType)
            & builder.Eq(other => other.ScopeLevel, policy.ScopeLevel)
            & builder.Eq(other => other.ScopeId, policy.ScopeId)
            & builder.Eq(other => other.ClientId, policy.ClientId)
            & builder.Regex(other => other.Status, ExactIgnoreCase(ActiveStatus))
            // Periods overlap when each starts before the other ends (open ends are unbounded).
            & builder.Or(builder.Eq(other => other.EffectiveFrom, null),
                policy.EffectiveTo is { } to ? builder.Lt(other => other.EffectiveFrom, to) : builder.Empty)
            & builder.Or(builder.Eq(other => other.EffectiveTo, null),
                policy.EffectiveFrom is { } from ? builder.Gt(other => other.EffectiveTo, from) : builder.Empty);

        if (!string.IsNullOrWhiteSpace(excludePolicyId))
        {
            query &= builder.Ne(other => other.PolicyId, excludePolicyId);
        }

        return await Find(query).FirstOrDefaultAsync(cancellationToken);
    }

    public async Task CreateIndexesAsync(CancellationToken cancellationToken = default)
    {
        var keys = Builders<MovementCustodyPolicy>.IndexKeys;
        await Collection.Indexes.CreateManyAsync(
        [
            new CreateIndexModel<MovementCustodyPolicy>(keys.Ascending(policy => policy.PolicyId),
                new CreateIndexOptions { Name = "ux_movement_custody_policies_policy_id", Unique = true }),
            new CreateIndexModel<MovementCustodyPolicy>(
                keys.Ascending(policy => policy.ClientId).Ascending(policy => policy.PolicyType).Ascending(policy => policy.ScopeLevel),
                new CreateIndexOptions { Name = "ix_movement_custody_policies_client_type_level" })
        ], cancellationToken);
    }

    private static BsonRegularExpression ExactIgnoreCase(string value) =>
        new($"^{Regex.Escape(value.Trim())}$", "i");
}
