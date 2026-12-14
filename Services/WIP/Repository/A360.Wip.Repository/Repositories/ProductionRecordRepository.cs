using A360.Repository.Repositories;
using A360.Wip.Domain.Entities;
using MongoDB.Driver;

namespace A360.Wip.Repository.Repositories;

/// <summary>Production / Output store (collection production_records), scoped by client.</summary>
public sealed class ProductionRecordRepository : WipRepositoryBase<ProductionRecord>,
    IProductionRecordRepository,
    IMongoIndexConfigurator
{
    public const string CollectionName = "production_records";

    public ProductionRecordRepository(IMongoDatabase database)
        : base(database.GetCollection<ProductionRecord>(CollectionName))
    {
    }

    public async Task<IReadOnlyCollection<ProductionRecord>> GetByJobIdAsync(string jobId, CancellationToken cancellationToken = default) =>
        await Collection.Find((Filter.Eq(x => x.JobId, jobId) | Filter.Eq(x => x.JobOrderNo, jobId)) & NotDeleted)
            .SortByDescending(x => x.ProductionNo)
            .ToListAsync(cancellationToken);

    public async Task CreateIndexesAsync(CancellationToken cancellationToken = default)
    {
        var indexes = new[]
        {
            new CreateIndexModel<ProductionRecord>(
                Builders<ProductionRecord>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.ProductionNo),
                new CreateIndexOptions { Name = "ix_production_record_client_no" }),

            new CreateIndexModel<ProductionRecord>(
                Builders<ProductionRecord>.IndexKeys.Ascending(x => x.JobId),
                new CreateIndexOptions { Name = "ix_production_record_job" }),

            new CreateIndexModel<ProductionRecord>(
                Builders<ProductionRecord>.IndexKeys.Ascending(x => x.ClientId).Descending(x => x.StartedAt),
                new CreateIndexOptions { Name = "ix_production_record_client_started" })
        };

        await Collection.Indexes.CreateManyAsync(indexes, cancellationToken);
    }
}
