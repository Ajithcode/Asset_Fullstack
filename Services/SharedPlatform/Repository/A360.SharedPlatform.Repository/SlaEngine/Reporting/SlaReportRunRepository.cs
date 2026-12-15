using A360.Repository.Repositories;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.SlaEngine.Reporting;

/// <summary>Reports generated from the Reporting screen, with their files (Recent Reports).</summary>
public sealed class SlaReportRunRepository(IMongoDatabase database)
    : MongoRepository<SlaReportRun>(database.GetCollection<SlaReportRun>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_sla_report_runs";

    private static FilterDefinitionBuilder<SlaReportRun> F => Builders<SlaReportRun>.Filter;

    private static FilterDefinition<SlaReportRun> Visible(string? clientId)
    {
        var query = F.Eq(x => x.IsDeleted, false);
        return string.IsNullOrWhiteSpace(clientId) ? query : query & F.Eq(x => x.ClientId, clientId);
    }

    /// <summary>The latest reports, newest first, without their files.</summary>
    public async Task<IReadOnlyList<SlaReportRun>> RecentAsync(string? clientId, string? reportType, int limit, CancellationToken cancellationToken = default)
    {
        var query = Visible(clientId);
        if (!string.IsNullOrWhiteSpace(reportType)) query &= F.Eq(x => x.ReportType, reportType.Trim().ToLowerInvariant());
        return await Find(query).Project<SlaReportRun>(Builders<SlaReportRun>.Projection.Exclude(x => x.Content))
            .SortByDescending(x => x.CreatedAt).Limit(Math.Clamp(limit, 1, 200)).ToListAsync(cancellationToken);
    }

    public async Task<long> CountAsync(string? clientId, CancellationToken cancellationToken = default) =>
        await Collection.CountDocumentsAsync(Visible(clientId), cancellationToken: cancellationToken);

    public async Task<SlaReportRun?> GetVisibleAsync(string id, string? clientId, CancellationToken cancellationToken = default) =>
        MongoObjectId.IsValid(id) ? await Find(Visible(clientId) & F.Eq(x => x.Id, id)).FirstOrDefaultAsync(cancellationToken) : null;

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateOneAsync(
            new CreateIndexModel<SlaReportRun>(Builders<SlaReportRun>.IndexKeys.Ascending(x => x.ClientId).Descending(x => x.CreatedAt),
                new CreateIndexOptions { Name = "ix_platform_sla_report_run_recent" }), cancellationToken: cancellationToken);
}
