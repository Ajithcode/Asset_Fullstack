using System.Text.RegularExpressions;
using MongoDB.Bson;
using MongoDB.Driver;
using A360.Domain.MasterData;
using A360.Repository.Repositories;

namespace A360.MasterDataManagement.Repository.Repositories;

public sealed record MovementCustodyLookupFilter(string? Search, string? Status, string? AppliesTo, string? ClientId);

/// <summary>Movement type, custody type and reason code lists share this repository; each list has its own collection.</summary>
public abstract class MovementCustodyLookupRepository : MongoRepository<MovementCustodyLookup>, IMongoIndexConfigurator
{
    protected MovementCustodyLookupRepository(IMongoDatabase database, string collectionName)
        : base(database.GetCollection<MovementCustodyLookup>(collectionName))
    {
        CollectionName = collectionName;
    }

    public string CollectionName { get; }

    public async Task<IReadOnlyCollection<MovementCustodyLookup>> SearchAsync(
        MovementCustodyLookupFilter filter, CancellationToken cancellationToken = default)
    {
        var builder = Builders<MovementCustodyLookup>.Filter;
        var query = builder.Ne(item => item.IsDeleted, true);

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var pattern = new BsonRegularExpression(Regex.Escape(filter.Search.Trim()), "i");
            query &= builder.Or(builder.Regex(item => item.Name, pattern), builder.Regex(item => item.Code, pattern));
        }

        if (!string.IsNullOrWhiteSpace(filter.Status))
        {
            query &= builder.Regex(item => item.Status, ExactIgnoreCase(filter.Status));
        }

        if (!string.IsNullOrWhiteSpace(filter.AppliesTo))
        {
            // A reason with no uses listed applies to everything.
            query &= builder.Or(builder.Size(item => item.AppliesTo, 0),
                builder.Regex("applies_to", ExactIgnoreCase(filter.AppliesTo)));
        }

        if (!string.IsNullOrWhiteSpace(filter.ClientId))
        {
            query &= builder.Or(builder.Eq(item => item.ClientId, filter.ClientId), builder.Eq(item => item.ClientId, null));
        }

        return await Find(query)
            .SortBy(item => item.SortOrder)
            .ThenBy(item => item.Name)
            .ToListAsync(cancellationToken);
    }

    public async Task<MovementCustodyLookup?> GetByCodeAsync(string code, string? clientId, CancellationToken cancellationToken = default)
    {
        var builder = Builders<MovementCustodyLookup>.Filter;
        return await Find(builder.Ne(item => item.IsDeleted, true)
                & builder.Regex(item => item.Code, ExactIgnoreCase(code))
                & builder.Eq(item => item.ClientId, clientId))
            .FirstOrDefaultAsync(cancellationToken);
    }

    /// <summary>Unsets the default flag on every other entry of the list for the client.</summary>
    public Task ClearDefaultAsync(string? clientId, string exceptId, CancellationToken cancellationToken = default)
    {
        var builder = Builders<MovementCustodyLookup>.Filter;
        return Collection.UpdateManyAsync(
            builder.Eq(item => item.ClientId, clientId) & builder.Eq(item => item.IsDefault, true) & builder.Ne(item => item.Id, exceptId),
            Builders<MovementCustodyLookup>.Update.Set(item => item.IsDefault, false),
            cancellationToken: cancellationToken);
    }

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateOneAsync(new CreateIndexModel<MovementCustodyLookup>(
            Builders<MovementCustodyLookup>.IndexKeys.Ascending(item => item.ClientId).Ascending(item => item.Code),
            new CreateIndexOptions { Name = $"ix_{CollectionName}_client_code" }), cancellationToken: cancellationToken);

    private static BsonRegularExpression ExactIgnoreCase(string value) => new($"^{Regex.Escape(value.Trim())}$", "i");
}

public sealed class MovementTypeRepository(IMongoDatabase database)
    : MovementCustodyLookupRepository(database, MovementCustodyLookupLists.MovementTypes);

public sealed class CustodyTypeRepository(IMongoDatabase database)
    : MovementCustodyLookupRepository(database, MovementCustodyLookupLists.CustodyTypes);

public sealed class ReasonCodeRepository(IMongoDatabase database)
    : MovementCustodyLookupRepository(database, MovementCustodyLookupLists.ReasonCodes);
