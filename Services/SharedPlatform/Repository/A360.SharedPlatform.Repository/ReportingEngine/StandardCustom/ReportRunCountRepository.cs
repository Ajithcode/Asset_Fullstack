using A360.Repository.Repositories;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.ReportingEngine.StandardCustom;

public sealed class ReportRunCountRepository(IMongoDatabase database)
    : MongoRepository<ReportRunCount>(database.GetCollection<ReportRunCount>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_report_run_counts";

    private static FilterDefinitionBuilder<ReportRunCount> F => Builders<ReportRunCount>.Filter;

    public async Task AddAsync(string? clientId, string reportCode, DateTime at, CancellationToken cancellationToken = default)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                await Collection.UpdateOneAsync(F.Eq(x => x.ClientId, clientId) & F.Eq(x => x.ReportCode, reportCode),
                    Builders<ReportRunCount>.Update.Inc(x => x.Runs, 1).Set(x => x.LastRunAt, at).SetOnInsert(x => x.CreatedAt, at).SetOnInsert(x => x.IsDeleted, false),
                    new UpdateOptions { IsUpsert = true }, cancellationToken);
                return;
            }
            catch (MongoWriteException exception) when (exception.WriteError?.Category == ServerErrorCategory.DuplicateKey && attempt < 3)
            {
                // Two first runs at once: the other one made the counter.
            }
        }
    }

    public async Task<Dictionary<string, long>> OfAsync(string? clientId, IEnumerable<string> reportCodes, CancellationToken cancellationToken = default) =>
        (await Find(F.Eq(x => x.ClientId, clientId) & F.In(x => x.ReportCode, reportCodes)).ToListAsync(cancellationToken))
        .ToDictionary(x => x.ReportCode, x => x.Runs, StringComparer.OrdinalIgnoreCase);

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateOneAsync(new CreateIndexModel<ReportRunCount>(Builders<ReportRunCount>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.ReportCode),
            new CreateIndexOptions { Name = "ux_platform_report_run_count", Unique = true }), cancellationToken: cancellationToken);
}
