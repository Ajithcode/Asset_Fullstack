using A360.Repository.Repositories;
using A360.SharedPlatform.Repository.Common;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.ReportingEngine.ExportApi;

/// <summary>The export log: who took which data out, when, how and how much.</summary>
public sealed class ReportExportRepository(IMongoDatabase database)
    : MongoRepository<ReportExport>(database.GetCollection<ReportExport>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_report_exports";

    private static FilterDefinitionBuilder<ReportExport> F => Builders<ReportExport>.Filter;

    /// <summary>The client's exports; only those by <paramref name="byKeys"/> when given.</summary>
    public async Task<IReadOnlyList<ReportExport>> SearchAsync(
        string? clientId, IReadOnlyList<string>? byKeys, string? reportCode, string? channel, DateTime? from, DateTime? to, int limit,
        CancellationToken cancellationToken = default)
    {
        var query = F.Eq(x => x.IsDeleted, false);
        if (!string.IsNullOrWhiteSpace(clientId)) query &= F.Eq(x => x.ClientId, clientId);
        if (byKeys is not null) query &= F.AnyIn(x => x.ExportedByKeys, byKeys);
        if (!string.IsNullOrWhiteSpace(reportCode)) query &= F.Regex(x => x.ReportCode, MongoText.Exactly(reportCode));
        if (!string.IsNullOrWhiteSpace(channel)) query &= F.Regex(x => x.Channel, MongoText.Exactly(channel));
        if (from is not null) query &= F.Gte(x => x.ExportedAt, from.Value);
        if (to is not null) query &= F.Lt(x => x.ExportedAt, to.Value);
        return await Find(query).SortByDescending(x => x.ExportedAt).Limit(Math.Clamp(limit, 1, 1000)).ToListAsync(cancellationToken);
    }

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            new CreateIndexModel<ReportExport>(Builders<ReportExport>.IndexKeys.Ascending(x => x.ClientId).Descending(x => x.ExportedAt),
                new CreateIndexOptions { Name = "ix_platform_report_export_client_at" }),
            new CreateIndexModel<ReportExport>(Builders<ReportExport>.IndexKeys.Ascending(x => x.ExportedByKeys).Descending(x => x.ExportedAt),
                new CreateIndexOptions { Name = "ix_platform_report_export_by" })
        ], cancellationToken);
}
