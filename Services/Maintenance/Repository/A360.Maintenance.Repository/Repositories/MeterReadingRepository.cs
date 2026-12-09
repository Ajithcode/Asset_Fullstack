using A360.Maintenance.Domain.Entities;
using A360.Repository.Repositories;
using MongoDB.Driver;

namespace A360.Maintenance.Repository.Repositories;

public interface IMeterReadingRepository : IMongoRepository<MeterReading>
{
    /// <summary>Saves the reading; when one with the same source + source reference exists, returns that one instead (created = false).</summary>
    Task<(MeterReading Reading, bool Created)> AddAsync(MeterReading reading, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<MeterReading>> GetForAssetAsync(string assetId, string? meter, CancellationToken cancellationToken = default);

    /// <summary>Latest reading per meter of each asset.</summary>
    Task<IReadOnlyList<MeterReading>> GetLatestAsync(IReadOnlyCollection<string> assetIds, CancellationToken cancellationToken = default);
}

public sealed class MeterReadingRepository(IMongoDatabase database)
    : MongoRepository<MeterReading>(database.GetCollection<MeterReading>(CollectionName)), IMeterReadingRepository, IMongoIndexConfigurator
{
    public const string CollectionName = "meter_readings";

    public async Task<(MeterReading Reading, bool Created)> AddAsync(MeterReading reading, CancellationToken cancellationToken = default)
    {
        if (reading.SourceReference is not null && await FindBySourceAsync(reading, cancellationToken) is { } existing)
        {
            return (existing, false);
        }

        try
        {
            return (await CreateAsync(reading, cancellationToken), true);
        }
        catch (MongoWriteException error) when (error.WriteError.Category == ServerErrorCategory.DuplicateKey && reading.SourceReference is not null)
        {
            return ((await FindBySourceAsync(reading, cancellationToken))!, false);
        }
    }

    private Task<MeterReading?> FindBySourceAsync(MeterReading reading, CancellationToken cancellationToken) =>
        Find(x => x.Source == reading.Source && x.SourceReference == reading.SourceReference && x.ClientId == reading.ClientId)
            .FirstOrDefaultAsync(cancellationToken)!;

    public async Task<IReadOnlyList<MeterReading>> GetForAssetAsync(string assetId, string? meter, CancellationToken cancellationToken = default)
    {
        var filter = Builders<MeterReading>.Filter;
        var query = filter.Eq(x => x.AssetId, assetId) & filter.Ne(x => x.IsDeleted, true);
        if (!string.IsNullOrWhiteSpace(meter))
        {
            query &= filter.Eq(x => x.Meter, meter.Trim());
        }

        return await Find(query).SortByDescending(x => x.ReadAt).Limit(500).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<MeterReading>> GetLatestAsync(IReadOnlyCollection<string> assetIds, CancellationToken cancellationToken = default)
    {
        var all = await Find(Builders<MeterReading>.Filter.In(x => x.AssetId, assetIds) & Builders<MeterReading>.Filter.Ne(x => x.IsDeleted, true))
            .SortByDescending(x => x.ReadAt)
            .ToListAsync(cancellationToken);
        return all.GroupBy(x => (x.AssetId, x.Meter)).Select(group => group.First()).ToList();
    }

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            new CreateIndexModel<MeterReading>(
                Builders<MeterReading>.IndexKeys.Ascending(x => x.AssetId).Ascending(x => x.Meter).Descending(x => x.ReadAt),
                new CreateIndexOptions { Name = "ix_meter_reading_asset" }),
            new CreateIndexModel<MeterReading>(
                Builders<MeterReading>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Source).Ascending(x => x.SourceReference),
                new CreateIndexOptions<MeterReading>
                {
                    Name = "ux_meter_reading_source",
                    Unique = true,
                    PartialFilterExpression = Builders<MeterReading>.Filter.Type(x => x.SourceReference, MongoDB.Bson.BsonType.String)
                })
        ], cancellationToken);
}
