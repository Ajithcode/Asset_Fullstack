using System.Text.RegularExpressions;
using A360.MovementCustody.Domain.Entities;
using A360.Repository.Repositories;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.MovementCustody.Repository.Repositories;

/// <param name="From">Campaigns still running on or after this date.</param>
/// <param name="To">Campaigns starting on or before this date.</param>
public sealed record VerificationCampaignFilter(
    string? Search,
    string? Status,
    string? SiteId,
    string? Scope,
    string? OwnerId,
    DateTime? From,
    DateTime? To,
    string? ClientId);

public interface IVerificationCampaignRepository : IMongoRepository<VerificationCampaign>
{
    /// <summary>Not-deleted campaigns matching the filter, latest start first.</summary>
    Task<IReadOnlyList<VerificationCampaign>> SearchAsync(VerificationCampaignFilter filter, CancellationToken cancellationToken = default);

    /// <summary>Planned or in-progress campaigns of the site whose dates overlap Start–End, except <paramref name="excludeId"/>.</summary>
    Task<IReadOnlyList<VerificationCampaign>> GetActiveOverlappingAsync(
        string siteId, DateTime start, DateTime end, string? excludeId, string? clientId, CancellationToken cancellationToken = default);
}

public sealed class VerificationCampaignRepository(IMongoDatabase database)
    : MongoRepository<VerificationCampaign>(database.GetCollection<VerificationCampaign>(CollectionName)),
        IVerificationCampaignRepository, IMongoIndexConfigurator
{
    public const string CollectionName = "movement_custody_verification_campaigns";

    private static readonly FilterDefinitionBuilder<VerificationCampaign> Filter = Builders<VerificationCampaign>.Filter;

    public async Task<IReadOnlyList<VerificationCampaign>> SearchAsync(
        VerificationCampaignFilter filter, CancellationToken cancellationToken = default)
    {
        var query = Live(filter.ClientId);
        if (!string.IsNullOrWhiteSpace(filter.Status))
        {
            query &= Filter.Regex(x => x.Status, Exactly(filter.Status));
        }

        if (!string.IsNullOrWhiteSpace(filter.SiteId))
        {
            query &= Filter.Eq(x => x.SiteId, filter.SiteId.Trim()) | Filter.Regex(x => x.SiteCode, Exactly(filter.SiteId));
        }

        if (!string.IsNullOrWhiteSpace(filter.Scope))
        {
            query &= Filter.Regex(x => x.Scope, Exactly(filter.Scope));
        }

        if (!string.IsNullOrWhiteSpace(filter.OwnerId))
        {
            query &= Filter.Eq(x => x.Owner.UserId, filter.OwnerId.Trim());
        }

        if (filter.From is { } from)
        {
            query &= Filter.Gte(x => x.EndDate, from.Date);
        }

        if (filter.To is { } to)
        {
            query &= Filter.Lte(x => x.StartDate, to.Date);
        }

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var pattern = new BsonRegularExpression(Regex.Escape(filter.Search.Trim()), "i");
            query &= Filter.Regex(x => x.CampaignNumber, pattern)
                     | Filter.Regex(x => x.CampaignName, pattern)
                     | Filter.Regex(x => x.SiteName, pattern)
                     | Filter.Regex(x => x.Owner.Name, pattern)
                     | Filter.Regex("zones.zone_name", pattern);
        }

        return await Find(query)
            .Sort(Builders<VerificationCampaign>.Sort.Descending(x => x.StartDate).Descending(x => x.CreatedAt))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<VerificationCampaign>> GetActiveOverlappingAsync(
        string siteId, DateTime start, DateTime end, string? excludeId, string? clientId, CancellationToken cancellationToken = default)
    {
        var query = Live(clientId)
                    & Filter.Eq(x => x.SiteId, siteId)
                    & Filter.In(x => x.Status, VerificationCampaignStatus.Active)
                    & Filter.Lte(x => x.StartDate, end)
                    & Filter.Gte(x => x.EndDate, start);
        if (!string.IsNullOrWhiteSpace(excludeId) && ObjectId.TryParse(excludeId, out _))
        {
            query &= Filter.Ne(x => x.Id, excludeId);
        }

        return await Find(query).ToListAsync(cancellationToken);
    }

    public async Task CreateIndexesAsync(CancellationToken cancellationToken = default)
    {
        var keys = Builders<VerificationCampaign>.IndexKeys;
        await Collection.Indexes.CreateManyAsync(
        [
            new CreateIndexModel<VerificationCampaign>(
                keys.Ascending(x => x.ClientId).Ascending(x => x.CampaignNumber),
                new CreateIndexOptions<VerificationCampaign>
                {
                    Name = "ux_verification_campaigns_client_number",
                    Unique = true,
                    PartialFilterExpression = Filter.Gt(x => x.CampaignNumber, string.Empty)
                }),
            new CreateIndexModel<VerificationCampaign>(
                keys.Ascending(x => x.SiteId).Ascending(x => x.Status).Ascending(x => x.StartDate),
                new CreateIndexOptions { Name = "ix_verification_campaigns_site_status_start" }),
            new CreateIndexModel<VerificationCampaign>(
                keys.Ascending(x => x.ClientId).Descending(x => x.StartDate),
                new CreateIndexOptions { Name = "ix_verification_campaigns_client_start" })
        ], cancellationToken);
    }

    private static FilterDefinition<VerificationCampaign> Live(string? clientId)
    {
        var query = Filter.Ne(x => x.IsDeleted, true);
        return string.IsNullOrWhiteSpace(clientId) ? query : query & Filter.Eq(x => x.ClientId, clientId);
    }

    private static BsonRegularExpression Exactly(string value) => new($"^{Regex.Escape(value.Trim())}$", "i");
}
