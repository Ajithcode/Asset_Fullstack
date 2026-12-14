using A360.Repository.Repositories;
using A360.Wip.Domain.Entities;
using MongoDB.Driver;

namespace A360.Wip.Repository.Repositories;

/// <summary>Traceability store (collection trace_records), scoped by client.</summary>
public sealed class TraceRecordRepository : WipRepositoryBase<TraceRecord>,
    ITraceRecordRepository,
    IMongoIndexConfigurator
{
    public const string CollectionName = "trace_records";

    public TraceRecordRepository(IMongoDatabase database)
        : base(database.GetCollection<TraceRecord>(CollectionName))
    {
    }

    public async Task CreateIndexesAsync(CancellationToken cancellationToken = default)
    {
        var indexes = new[]
        {
            new CreateIndexModel<TraceRecord>(
                Builders<TraceRecord>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.TraceId),
                new CreateIndexOptions { Name = "ix_trace_record_client_trace" }),

            new CreateIndexModel<TraceRecord>(
                Builders<TraceRecord>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.BatchNo),
                new CreateIndexOptions { Name = "ix_trace_record_client_batch" }),

            new CreateIndexModel<TraceRecord>(
                Builders<TraceRecord>.IndexKeys.Ascending(x => x.JobId),
                new CreateIndexOptions { Name = "ix_trace_record_job" })
        };

        await Collection.Indexes.CreateManyAsync(indexes, cancellationToken);
    }
}
