using A360.Domain.Entities;
using A360.Repository.Repositories;
using MongoDB.Driver;

namespace A360.Wip.Repository.Repositories.Operations;

/// <summary>
/// Generic, client-scoped store for the WIP execution entities (process masters, stage / task instances, WIP items,
/// carrier links, execution / device / traceability events, allocations, output, work centers …).
/// "Not deleted" is is_deleted != true so documents written without the flag still count.
/// </summary>
public interface IWipStore<TEntity> : IMongoRepository<TEntity>
    where TEntity : BaseEntity
{
    IMongoCollection<TEntity> Collection { get; }

    FilterDefinitionBuilder<TEntity> Filter { get; }

    /// <summary>Client filter (none when clientId is blank) and is_deleted != true.</summary>
    FilterDefinition<TEntity> Scope(string? clientId);

    /// <summary>The entity when it exists, is not deleted and belongs to the client (any client when clientId is blank).</summary>
    Task<TEntity?> GetScopedAsync(string id, string? clientId, CancellationToken cancellationToken = default);

    Task<List<TEntity>> FindAsync(
        FilterDefinition<TEntity> filter,
        SortDefinition<TEntity>? sort = null,
        int? skip = null,
        int? limit = null,
        CancellationToken cancellationToken = default);

    Task<TEntity?> FirstOrDefaultAsync(FilterDefinition<TEntity> filter, SortDefinition<TEntity>? sort = null, CancellationToken cancellationToken = default);

    Task<long> CountAsync(FilterDefinition<TEntity> filter, CancellationToken cancellationToken = default);

    Task InsertManyAsync(IReadOnlyCollection<TEntity> entities, CancellationToken cancellationToken = default);

    Task<long> UpdateManyAsync(FilterDefinition<TEntity> filter, UpdateDefinition<TEntity> update, CancellationToken cancellationToken = default);

    /// <summary>Next number of the form PREFIX-NNNNNN for a code field (deleted rows count, so numbers are never reused).</summary>
    Task<string> NextNumberAsync(string? clientId, string field, string prefix, int digits = 6, CancellationToken cancellationToken = default);
}

public sealed class WipStore<TEntity> : MongoRepository<TEntity>, IWipStore<TEntity>, IMongoIndexConfigurator
    where TEntity : BaseEntity
{
    private readonly IReadOnlyList<CreateIndexModel<TEntity>> _indexes;

    public WipStore(IMongoDatabase database, string collectionName, IReadOnlyList<CreateIndexModel<TEntity>>? indexes = null)
        : base(database.GetCollection<TEntity>(collectionName))
    {
        _indexes = indexes ?? [];
    }

    IMongoCollection<TEntity> IWipStore<TEntity>.Collection => Collection;

    public FilterDefinitionBuilder<TEntity> Filter => Builders<TEntity>.Filter;

    public FilterDefinition<TEntity> Scope(string? clientId)
    {
        var notDeleted = Filter.Ne(x => x.IsDeleted, true);
        return string.IsNullOrWhiteSpace(clientId) ? notDeleted : notDeleted & Filter.Eq(x => x.ClientId, clientId);
    }

    public async Task<TEntity?> GetScopedAsync(string id, string? clientId, CancellationToken cancellationToken = default)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return null;
        }

        return await Collection.Find(Scope(clientId) & Filter.Eq(x => x.Id, id)).FirstOrDefaultAsync(cancellationToken);
    }

    public Task<List<TEntity>> FindAsync(
        FilterDefinition<TEntity> filter,
        SortDefinition<TEntity>? sort = null,
        int? skip = null,
        int? limit = null,
        CancellationToken cancellationToken = default)
    {
        var find = Collection.Find(filter);

        if (sort is not null) find = find.Sort(sort);
        if (skip is > 0) find = find.Skip(skip);
        if (limit is > 0) find = find.Limit(limit);

        return find.ToListAsync(cancellationToken);
    }

    public async Task<TEntity?> FirstOrDefaultAsync(FilterDefinition<TEntity> filter, SortDefinition<TEntity>? sort = null, CancellationToken cancellationToken = default)
    {
        var find = Collection.Find(filter);
        if (sort is not null) find = find.Sort(sort);
        return await find.Limit(1).FirstOrDefaultAsync(cancellationToken);
    }

    public Task<long> CountAsync(FilterDefinition<TEntity> filter, CancellationToken cancellationToken = default) =>
        Collection.CountDocumentsAsync(filter, cancellationToken: cancellationToken);

    public async Task InsertManyAsync(IReadOnlyCollection<TEntity> entities, CancellationToken cancellationToken = default)
    {
        if (entities.Count == 0)
        {
            return;
        }

        foreach (var entity in entities.Where(e => string.IsNullOrWhiteSpace(e.Id)))
        {
            entity.Id = MongoObjectId.Create();
        }

        await Collection.InsertManyAsync(entities, cancellationToken: cancellationToken);
    }

    public async Task<long> UpdateManyAsync(FilterDefinition<TEntity> filter, UpdateDefinition<TEntity> update, CancellationToken cancellationToken = default)
    {
        var result = await Collection.UpdateManyAsync(filter, update, cancellationToken: cancellationToken);
        return result.IsAcknowledged ? result.ModifiedCount : 0;
    }

    public async Task<string> NextNumberAsync(string? clientId, string field, string prefix, int digits = 6, CancellationToken cancellationToken = default)
    {
        var filter = (string.IsNullOrWhiteSpace(clientId) ? Filter.Empty : Filter.Eq(x => x.ClientId, clientId))
            & Filter.Regex(field, new MongoDB.Bson.BsonRegularExpression($"^{System.Text.RegularExpressions.Regex.Escape(prefix)}\\d+$", "i"));

        var values = await Collection
            .Find(filter)
            .Project(Builders<TEntity>.Projection.Include(field).Exclude("_id"))
            .ToListAsync(cancellationToken);

        var highest = values
            .Select(doc => doc.TryGetValue(field, out var v) && v.IsString ? v.AsString : string.Empty)
            .Select(text => text.Length > prefix.Length && long.TryParse(text[prefix.Length..], out var n) ? n : 0)
            .DefaultIfEmpty(0)
            .Max();

        return $"{prefix}{(highest + 1).ToString($"D{digits}")}";
    }

    public async Task CreateIndexesAsync(CancellationToken cancellationToken = default)
    {
        if (_indexes.Count > 0)
        {
            await Collection.Indexes.CreateManyAsync(_indexes, cancellationToken);
        }
    }
}
