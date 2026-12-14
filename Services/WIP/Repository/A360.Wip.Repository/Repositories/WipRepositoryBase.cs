using System.Text.RegularExpressions;
using A360.Domain.Entities;
using A360.Repository.Repositories;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.Wip.Repository.Repositories;

/// <summary>Client-scoped reads, numbering and soft delete shared by the WIP screen repositories.</summary>
public interface IWipRepository<TEntity> : IMongoRepository<TEntity>
    where TEntity : BaseEntity
{
    /// <summary>The client's records that are not deleted (all clients when clientId is blank), optionally created on or after <paramref name="since"/>.</summary>
    Task<IReadOnlyList<TEntity>> GetAllForClientAsync(string? clientId, DateTime? since = null, CancellationToken cancellationToken = default);

    /// <summary>The prefix plus the next number (zero-padded to <paramref name="digits"/>) after the highest such value of the field; deleted records count.</summary>
    Task<string> NextNumberAsync(string? clientId, string field, string prefix, int digits, CancellationToken cancellationToken = default);

    /// <summary>The highest number captured by the first group of <paramref name="pattern"/> (an anchored regex) in the field; 0 when none. Deleted records count.</summary>
    Task<int> HighestNumberAsync(string? clientId, string field, string pattern, CancellationToken cancellationToken = default);

    /// <summary>Whether a record that is not deleted has this value in the field (case ignored).</summary>
    Task<bool> ValueExistsAsync(string? clientId, string field, string value, string? excludeId, CancellationToken cancellationToken = default);

    Task<bool> SoftDeleteAsync(string id, string? deletedBy, CancellationToken cancellationToken = default);

    Task<long> SoftDeleteManyAsync(IReadOnlyCollection<string> ids, string? clientId, string? deletedBy, CancellationToken cancellationToken = default);
}

public abstract class WipRepositoryBase<TEntity> : MongoRepository<TEntity>, IWipRepository<TEntity>
    where TEntity : BaseEntity
{
    protected static readonly FilterDefinitionBuilder<TEntity> Filter = Builders<TEntity>.Filter;

    protected WipRepositoryBase(IMongoCollection<TEntity> collection)
        : base(collection)
    {
    }

    protected static FilterDefinition<TEntity> NotDeleted => Filter.Ne(x => x.IsDeleted, true);

    protected static FilterDefinition<TEntity> ClientFilter(string? clientId) =>
        string.IsNullOrWhiteSpace(clientId) ? Filter.Empty : Filter.Eq(x => x.ClientId, clientId);

    public async Task<IReadOnlyList<TEntity>> GetAllForClientAsync(string? clientId, DateTime? since = null, CancellationToken cancellationToken = default)
    {
        var filter = ClientFilter(clientId) & NotDeleted;

        if (since is { } from)
        {
            filter &= Filter.Gte(x => x.CreatedAt, from);
        }

        return await Collection.Find(filter).ToListAsync(cancellationToken);
    }

    public async Task<string> NextNumberAsync(string? clientId, string field, string prefix, int digits, CancellationToken cancellationToken = default)
    {
        var filter = ClientFilter(clientId)
            & Filter.Regex(field, new BsonRegularExpression($"^{Regex.Escape(prefix)}\\d+$", "i"));

        var values = await Collection.Find(filter)
            .Project(Builders<TEntity>.Projection.Include(field).Exclude("_id"))
            .ToListAsync(cancellationToken);

        var highest = values
            .Select(doc => doc.TryGetValue(field, out var v) && v.IsString && int.TryParse(v.AsString[prefix.Length..], out var n) ? n : 0)
            .DefaultIfEmpty(0)
            .Max();

        return prefix + (highest + 1).ToString($"D{digits}");
    }

    public async Task<int> HighestNumberAsync(string? clientId, string field, string pattern, CancellationToken cancellationToken = default)
    {
        var regex = new Regex(pattern, RegexOptions.IgnoreCase);
        var values = await Collection.Find(ClientFilter(clientId) & Filter.Regex(field, new BsonRegularExpression(pattern, "i")))
            .Project(Builders<TEntity>.Projection.Include(field).Exclude("_id"))
            .ToListAsync(cancellationToken);

        return values
            .Select(doc => doc.TryGetValue(field, out var v) && v.IsString && regex.Match(v.AsString) is { Success: true } m && int.TryParse(m.Groups[1].Value, out var n) ? n : 0)
            .DefaultIfEmpty(0)
            .Max();
    }

    public async Task<bool> ValueExistsAsync(string? clientId, string field, string value, string? excludeId, CancellationToken cancellationToken = default)
    {
        var filter = ClientFilter(clientId)
            & NotDeleted
            & Filter.Regex(field, new BsonRegularExpression($"^{Regex.Escape(value.Trim())}$", "i"));

        if (!string.IsNullOrWhiteSpace(excludeId))
        {
            filter &= Filter.Ne(x => x.Id, excludeId);
        }

        return await Collection.Find(filter).Limit(1).AnyAsync(cancellationToken);
    }

    public async Task<bool> SoftDeleteAsync(string id, string? deletedBy, CancellationToken cancellationToken = default)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return false;
        }

        var result = await Collection.UpdateOneAsync(Filter.Eq(x => x.Id, id) & NotDeleted, DeleteUpdate(deletedBy), cancellationToken: cancellationToken);
        return result.IsAcknowledged && result.ModifiedCount > 0;
    }

    public async Task<long> SoftDeleteManyAsync(IReadOnlyCollection<string> ids, string? clientId, string? deletedBy, CancellationToken cancellationToken = default)
    {
        var validIds = ids.Where(MongoObjectId.IsValid).Distinct().ToList();

        if (validIds.Count == 0)
        {
            return 0;
        }

        var result = await Collection.UpdateManyAsync(
            Filter.In(x => x.Id, validIds) & ClientFilter(clientId) & NotDeleted,
            DeleteUpdate(deletedBy),
            cancellationToken: cancellationToken);

        return result.IsAcknowledged ? result.ModifiedCount : 0;
    }

    private static UpdateDefinition<TEntity> DeleteUpdate(string? deletedBy) =>
        Builders<TEntity>.Update
            .Set(x => x.IsDeleted, true)
            .Set("deleted_at", DateTime.UtcNow)
            .Set(x => x.UpdatedAt, DateTime.UtcNow)
            .Set(x => x.UpdatedBy, deletedBy);
}
