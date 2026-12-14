using System.Text.RegularExpressions;
using A360.MovementCustody.Domain.Entities;
using A360.Repository.Repositories;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.MovementCustody.Repository.Repositories;

/// <param name="SiteId">Plans from or to this site.</param>
/// <param name="From">Plans still running on or after this date.</param>
/// <param name="To">Plans starting on or before this date.</param>
public sealed record MovementPlanFilter(
    string? Search,
    string? Status,
    string? PlanType,
    string? SiteId,
    DateTime? From,
    DateTime? To,
    string? ClientId);

public interface IMovementPlanRepository : IMongoRepository<MovementPlan>
{
    /// <summary>Not-deleted plans matching the filter, earliest start first.</summary>
    Task<IReadOnlyList<MovementPlan>> SearchAsync(MovementPlanFilter filter, CancellationToken cancellationToken = default);

    /// <summary>Planned or converted plans whose days overlap Start–End (dates), except <paramref name="excludeId"/>.</summary>
    Task<IReadOnlyList<MovementPlan>> GetBookingOverlapAsync(
        DateTime start, DateTime end, string? excludeId, string? clientId, CancellationToken cancellationToken = default);
}

public sealed class MovementPlanRepository(IMongoDatabase database)
    : MongoRepository<MovementPlan>(database.GetCollection<MovementPlan>(CollectionName)),
        IMovementPlanRepository, IMongoIndexConfigurator
{
    public const string CollectionName = "movement_custody_movement_plans";

    private static readonly FilterDefinitionBuilder<MovementPlan> Filter = Builders<MovementPlan>.Filter;

    public async Task<IReadOnlyList<MovementPlan>> SearchAsync(MovementPlanFilter filter, CancellationToken cancellationToken = default)
    {
        var query = Live(filter.ClientId);
        if (!string.IsNullOrWhiteSpace(filter.Status))
        {
            query &= Filter.Regex(x => x.Status, Exactly(filter.Status));
        }

        if (!string.IsNullOrWhiteSpace(filter.PlanType))
        {
            query &= Filter.Regex(x => x.PlanType, Exactly(filter.PlanType));
        }

        if (!string.IsNullOrWhiteSpace(filter.SiteId))
        {
            var site = filter.SiteId.Trim();
            query &= Filter.Eq(x => x.FromLocation.SiteId, site) | Filter.Eq(x => x.ToLocation.SiteId, site);
        }

        if (filter.From is { } from)
        {
            query &= Filter.Gte(x => x.PlannedEnd, from.Date);
        }

        if (filter.To is { } to)
        {
            query &= Filter.Lte(x => x.PlannedStart, to.Date);
        }

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var pattern = new BsonRegularExpression(Regex.Escape(filter.Search.Trim()), "i");
            query &= Filter.Regex(x => x.PlanNumber, pattern)
                     | Filter.Regex(x => x.Title, pattern)
                     | Filter.Regex(x => x.MovementNumber, pattern)
                     | Filter.Regex(x => x.FromLocation.LocationPath, pattern)
                     | Filter.Regex(x => x.ToLocation.LocationPath, pattern)
                     | Filter.Regex("assets.asset_tag", pattern)
                     | Filter.Regex("assets.asset_name", pattern)
                     | Filter.Regex("vehicle.name", pattern)
                     | Filter.Regex("driver.name", pattern);
        }

        return await Find(query)
            .Sort(Builders<MovementPlan>.Sort.Ascending(x => x.PlannedStart).Ascending(x => x.CreatedAt))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<MovementPlan>> GetBookingOverlapAsync(
        DateTime start, DateTime end, string? excludeId, string? clientId, CancellationToken cancellationToken = default)
    {
        var query = Live(clientId)
                    & Filter.In(x => x.Status, MovementPlanStatus.Booking)
                    & Filter.Lte(x => x.PlannedStart, end.Date)
                    & Filter.Gte(x => x.PlannedEnd, start.Date);
        if (!string.IsNullOrWhiteSpace(excludeId) && ObjectId.TryParse(excludeId, out _))
        {
            query &= Filter.Ne(x => x.Id, excludeId);
        }

        return await Find(query).ToListAsync(cancellationToken);
    }

    public async Task CreateIndexesAsync(CancellationToken cancellationToken = default)
    {
        var keys = Builders<MovementPlan>.IndexKeys;
        await Collection.Indexes.CreateManyAsync(
        [
            new CreateIndexModel<MovementPlan>(
                keys.Ascending(x => x.ClientId).Ascending(x => x.PlanNumber),
                new CreateIndexOptions<MovementPlan>
                {
                    Name = "ux_movement_plans_client_number",
                    Unique = true,
                    PartialFilterExpression = Filter.Gt(x => x.PlanNumber, string.Empty)
                }),
            new CreateIndexModel<MovementPlan>(
                keys.Ascending(x => x.Status).Ascending(x => x.PlannedStart),
                new CreateIndexOptions { Name = "ix_movement_plans_status_start" }),
            new CreateIndexModel<MovementPlan>(
                keys.Ascending(x => x.MovementId),
                new CreateIndexOptions { Name = "ix_movement_plans_movement" })
        ], cancellationToken);
    }

    private static FilterDefinition<MovementPlan> Live(string? clientId)
    {
        var query = Filter.Ne(x => x.IsDeleted, true);
        return string.IsNullOrWhiteSpace(clientId) ? query : query & Filter.Eq(x => x.ClientId, clientId);
    }

    private static BsonRegularExpression Exactly(string value) => new($"^{Regex.Escape(value.Trim())}$", "i");
}
