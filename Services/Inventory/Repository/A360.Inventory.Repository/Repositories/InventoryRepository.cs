using MongoDB.Driver;
using A360.Domain.Entities;
using A360.Repository.Repositories;

namespace A360.Inventory.Repository.Repositories;

/// <summary>Filtered, paged reads shared by every Inventory collection. Reads join the current transaction, if any.</summary>
public interface IInventoryRepository<TEntity> : IMongoRepository<TEntity>
    where TEntity : BaseEntity
{
    Task<List<TEntity>> FindAsync(FilterDefinition<TEntity> filter, SortDefinition<TEntity>? sort = null, int? skip = null, int? limit = null,
        CancellationToken cancellationToken = default);

    Task<TEntity?> FindOneAsync(FilterDefinition<TEntity> filter, CancellationToken cancellationToken = default);

    Task<long> CountAsync(FilterDefinition<TEntity> filter, CancellationToken cancellationToken = default);
}

public abstract class InventoryRepository<TEntity> : MongoRepository<TEntity>, IInventoryRepository<TEntity>
    where TEntity : BaseEntity
{
    protected InventoryRepository(IMongoCollection<TEntity> collection)
        : base(collection)
    {
    }

    public async Task<List<TEntity>> FindAsync(FilterDefinition<TEntity> filter, SortDefinition<TEntity>? sort = null, int? skip = null, int? limit = null,
        CancellationToken cancellationToken = default)
    {
        var find = Find(filter);
        if (sort is not null) find = find.Sort(sort);
        if (skip is > 0) find = find.Skip(skip);
        if (limit is > 0) find = find.Limit(limit);
        return await find.ToListAsync(cancellationToken);
    }

    public async Task<TEntity?> FindOneAsync(FilterDefinition<TEntity> filter, CancellationToken cancellationToken = default) =>
        await Find(filter).FirstOrDefaultAsync(cancellationToken);

    public async Task<long> CountAsync(FilterDefinition<TEntity> filter, CancellationToken cancellationToken = default) =>
        Session is { } session
            ? await Collection.CountDocumentsAsync(session, filter, cancellationToken: cancellationToken)
            : await Collection.CountDocumentsAsync(filter, cancellationToken: cancellationToken);

    protected static CreateIndexModel<TEntity> Index(string name, IndexKeysDefinition<TEntity> keys, bool unique = false,
        FilterDefinition<TEntity>? partial = null) =>
        new(keys, new CreateIndexOptions<TEntity> { Name = name, Unique = unique, PartialFilterExpression = partial });
}
