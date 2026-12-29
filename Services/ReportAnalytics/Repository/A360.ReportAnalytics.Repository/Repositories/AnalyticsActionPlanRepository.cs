using MongoDB.Driver;
using A360.Repository.Repositories;
using A360.ReportAnalytics.Domain.Entities;

namespace A360.ReportAnalytics.Repository.Repositories;

public sealed class AnalyticsActionPlanRepository(IMongoDatabase database)
    : MongoRepository<AnalyticsActionPlan>(database.GetCollection<AnalyticsActionPlan>("AnalyticsActionPlan")), IMongoIndexConfigurator
{
    public async Task<IReadOnlyList<AnalyticsActionPlan>> GetForTenantAsync(string? tenantId, string? clientId, string? page, CancellationToken cancellationToken = default) =>
        await Collection.Find(plan => plan.TenantId == tenantId && plan.ClientId == clientId && !plan.IsDeleted && (page == null || plan.Page == page))
            .SortByDescending(plan => plan.CreatedAt).Limit(500).ToListAsync(cancellationToken);

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) => Collection.Indexes.CreateOneAsync(
        new CreateIndexModel<AnalyticsActionPlan>(
            Builders<AnalyticsActionPlan>.IndexKeys.Ascending(plan => plan.TenantId).Ascending(plan => plan.ClientId).Ascending(plan => plan.PlanId),
            new CreateIndexOptions { Name = "ux_analytics_action_plan_tenant_client_plan", Unique = true }), cancellationToken: cancellationToken);
}
