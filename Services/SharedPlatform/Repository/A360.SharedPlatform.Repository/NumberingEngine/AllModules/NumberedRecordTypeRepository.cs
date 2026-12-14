using A360.Repository.Repositories;
using A360.Repository.Sequences;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.NumberingEngine.AllModules;

/// <summary>The catalogue of numbered record types (written by the shared numbering service as numbers are issued).</summary>
public sealed class NumberedRecordTypeRepository(IMongoDatabase database) : IMongoIndexConfigurator
{
    private readonly IMongoCollection<NumberedRecordType> _collection = database.GetCollection<NumberedRecordType>(NumberingService.CatalogCollection);

    private static FilterDefinitionBuilder<NumberedRecordType> F => Builders<NumberedRecordType>.Filter;

    /// <summary>The client's entries and the shared ones ("*").</summary>
    public async Task<IReadOnlyList<NumberedRecordType>> ListAsync(string? clientId, CancellationToken cancellationToken = default)
    {
        var filter = string.IsNullOrWhiteSpace(clientId) ? F.Empty : F.Eq(x => x.ClientId, clientId) | F.Eq(x => x.ClientId, null);
        return await _collection.Find(filter).SortBy(x => x.Module).ThenBy(x => x.RecordType).Limit(5000).ToListAsync(cancellationToken);
    }

    public async Task<NumberedRecordType?> GetAsync(string module, string recordType, string? clientId, CancellationToken cancellationToken = default) =>
        await _collection.Find(F.Eq(x => x.Id, NumberingService.CatalogKey(module, recordType, clientId))).FirstOrDefaultAsync(cancellationToken);

    /// <summary>Adds the record type (or updates its description); its issue figures are left as they are.</summary>
    public async Task<NumberedRecordType> RegisterAsync(
        string module, string recordType, string? clientId, string? description, string? example, string? defaultCounter, string by,
        CancellationToken cancellationToken = default)
    {
        var update = Builders<NumberedRecordType>.Update
            .SetOnInsert(x => x.Module, module.Trim())
            .SetOnInsert(x => x.RecordType, recordType.Trim())
            .SetOnInsert(x => x.ClientId, string.IsNullOrWhiteSpace(clientId) ? null : clientId)
            .Set(x => x.RegisteredBy, by);
        if (description is not null) update = update.Set(x => x.Description, description);
        if (example is not null) update = update.Set(x => x.Example, example);
        if (defaultCounter is not null) update = update.Set(x => x.DefaultCounter, defaultCounter);
        return await _collection.FindOneAndUpdateAsync(F.Eq(x => x.Id, NumberingService.CatalogKey(module, recordType, clientId)), update,
            new FindOneAndUpdateOptions<NumberedRecordType> { IsUpsert = true, ReturnDocument = ReturnDocument.After }, cancellationToken);
    }

    /// <summary>Module + record type of the active Administration numbering sequences the client sees.</summary>
    public async Task<IReadOnlyList<(string Module, string RecordType, string? Code)>> SequenceRecordTypesAsync(string? clientId, CancellationToken cancellationToken = default)
    {
        var f = Builders<BsonDocument>.Filter;
        var filter = f.Ne("is_deleted", true) & f.Regex("status", new BsonRegularExpression("^Active$", "i"));
        if (!string.IsNullOrWhiteSpace(clientId)) filter &= f.Eq("client_id", clientId) | f.Eq("client_id", BsonNull.Value) | f.Exists("client_id", false);
        var documents = await database.GetCollection<BsonDocument>(NumberingService.SequencesCollection).Find(filter)
            .Project(Builders<BsonDocument>.Projection.Include("module").Include("record_type").Include("sequence_code")).Limit(2000).ToListAsync(cancellationToken);
        return documents
            .Where(d => d.TryGetValue("module", out var m) && m.IsString && d.TryGetValue("record_type", out var r) && r.IsString)
            .Select(d => (d["module"].AsString.Trim(), d["record_type"].AsString.Trim(), d.TryGetValue("sequence_code", out var c) && c.IsString ? c.AsString : null))
            .ToList();
    }

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        _collection.Indexes.CreateOneAsync(
            new CreateIndexModel<NumberedRecordType>(Builders<NumberedRecordType>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Module),
                new CreateIndexOptions { Name = "ix_platform_numbering_record_type_module" }),
            cancellationToken: cancellationToken);
}
