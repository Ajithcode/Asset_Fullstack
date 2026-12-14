using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.ReportingEngine.StandardCustom;

/// <summary>
/// Runs report pipelines on the collections of the data sources (any module's, read only). Pipelines are built only
/// from registered sources and fields; nothing from a request goes into one unchecked.
/// </summary>
public sealed class ReportDataReader(IMongoDatabase database)
{
    public async Task<List<BsonDocument>> AggregateAsync(
        string collection, IReadOnlyList<BsonDocument> pipeline, TimeSpan maxTime, CancellationToken cancellationToken = default)
    {
        var options = new AggregateOptions { AllowDiskUse = true, MaxTime = maxTime };
        using var cursor = await database.GetCollection<BsonDocument>(collection)
            .AggregateAsync(PipelineDefinition<BsonDocument, BsonDocument>.Create(pipeline), options, cancellationToken);
        return await cursor.ToListAsync(cancellationToken);
    }

    /// <summary>Rows matching <paramref name="match"/> (before grouping and limits).</summary>
    public async Task<long> CountAsync(string collection, BsonDocument match, TimeSpan maxTime, CancellationToken cancellationToken = default) =>
        await database.GetCollection<BsonDocument>(collection)
            .CountDocumentsAsync(match, new CountOptions { MaxTime = maxTime }, cancellationToken);
}
