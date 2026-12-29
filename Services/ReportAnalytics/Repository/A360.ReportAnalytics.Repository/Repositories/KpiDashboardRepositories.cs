using MongoDB.Driver;
using A360.Repository.Repositories;
using A360.ReportAnalytics.Domain.Entities;

namespace A360.ReportAnalytics.Repository.Repositories;

public sealed class KpiDefinitionRepository(IMongoDatabase database)
    : MongoRepository<KpiDefinition>(database.GetCollection<KpiDefinition>("KpiDefinition")), IMongoIndexConfigurator
{
    public async Task<IReadOnlyList<KpiDefinition>> GetForTenantAsync(string? tenantId, string? clientId, CancellationToken cancellationToken = default) =>
        await Collection.Find(kpi => kpi.TenantId == tenantId && kpi.ClientId == clientId && !kpi.IsDeleted).SortBy(kpi => kpi.Name).ToListAsync(cancellationToken);

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) => Collection.Indexes.CreateOneAsync(
        new CreateIndexModel<KpiDefinition>(
            Builders<KpiDefinition>.IndexKeys.Ascending(kpi => kpi.TenantId).Ascending(kpi => kpi.ClientId).Ascending(kpi => kpi.KpiId),
            new CreateIndexOptions { Name = "ux_kpi_definition_tenant_client_kpi", Unique = true }), cancellationToken: cancellationToken);
}

public sealed class KpiBoardRepository(IMongoDatabase database)
    : MongoRepository<KpiBoard>(database.GetCollection<KpiBoard>("KpiBoard")), IMongoIndexConfigurator
{
    public async Task<IReadOnlyList<KpiBoard>> GetOwnedAsync(string ownerId, string? tenantId, string? clientId, CancellationToken cancellationToken = default) =>
        await Collection.Find(board => board.OwnerId == ownerId && board.TenantId == tenantId && board.ClientId == clientId && !board.IsDeleted)
            .SortBy(board => board.Label).ToListAsync(cancellationToken);

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) => Collection.Indexes.CreateOneAsync(
        new CreateIndexModel<KpiBoard>(
            Builders<KpiBoard>.IndexKeys.Ascending(board => board.TenantId).Ascending(board => board.ClientId).Ascending(board => board.OwnerId).Ascending(board => board.BoardKey),
            new CreateIndexOptions { Name = "ux_kpi_board_tenant_client_owner_key", Unique = true }), cancellationToken: cancellationToken);
}
