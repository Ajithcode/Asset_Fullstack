using MongoDB.Driver;
using A360.Domain.Entities;
using A360.Repository.Transactions;

namespace A360.Repository.Repositories;

public abstract class MongoRepository<TEntity> : IMongoRepository<TEntity>
    where TEntity : BaseEntity
{
    protected IMongoCollection<TEntity> Collection { get; }

    protected MongoRepository(IMongoCollection<TEntity> collection)
    {
        Collection = collection ?? throw new ArgumentNullException(nameof(collection));
    }

    /// <summary>The transaction session of the current flow (see <see cref="MongoAmbientSession"/>), or null.</summary>
    protected static IClientSessionHandle? Session => MongoAmbientSession.Current;

    /// <summary>A find that joins the current transaction when there is one.</summary>
    protected IFindFluent<TEntity, TEntity> Find(FilterDefinition<TEntity> filter, FindOptions? options = null) =>
        Session is { } session ? Collection.Find(session, filter, options) : Collection.Find(filter, options);

    /// <inheritdoc cref="Find(FilterDefinition{TEntity}, FindOptions?)"/>
    protected IFindFluent<TEntity, TEntity> Find(System.Linq.Expressions.Expression<Func<TEntity, bool>> filter, FindOptions? options = null) =>
        Find(Builders<TEntity>.Filter.Where(filter), options);

    public async Task<IReadOnlyCollection<TEntity>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        return await Find(Builders<TEntity>.Filter.Empty)
            .ToListAsync(cancellationToken);
    }

    public async Task<TEntity?> GetByIdAsync(string id, CancellationToken cancellationToken = default)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return null;
        }

        return await Find(Builders<TEntity>.Filter.Eq(entity => entity.Id, id))
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<TEntity> CreateAsync(TEntity entity, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entity);

        if (string.IsNullOrWhiteSpace(entity.Id))
        {
            entity.Id = MongoObjectId.Create();
        }

        if (Session is { } session)
        {
            await Collection.InsertOneAsync(session, entity, cancellationToken: cancellationToken);
        }
        else
        {
            await Collection.InsertOneAsync(entity, cancellationToken: cancellationToken);
        }

        return entity;
    }

    public async Task<bool> UpdateAsync(string id, TEntity entity, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entity);

        if (!MongoObjectId.IsValid(id))
        {
            return false;
        }

        entity.Id = id;

        var result = Session is { } session
            ? await Collection.ReplaceOneAsync(session, document => document.Id == id, entity, cancellationToken: cancellationToken)
            : await Collection.ReplaceOneAsync(document => document.Id == id, entity, cancellationToken: cancellationToken);

        return result.IsAcknowledged && result.MatchedCount > 0;
    }

    public async Task<bool> DeleteAsync(string id, CancellationToken cancellationToken = default)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return false;
        }

        var result = Session is { } session
            ? await Collection.DeleteOneAsync(session, entity => entity.Id == id, cancellationToken: cancellationToken)
            : await Collection.DeleteOneAsync(entity => entity.Id == id, cancellationToken);
        return result.IsAcknowledged && result.DeletedCount > 0;
    }
}
