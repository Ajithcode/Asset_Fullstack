using A360.MovementCustody.Domain.Entities;
using A360.Repository.Repositories;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.MovementCustody.Repository.Repositories;

public sealed record MovementCustodyExceptionFilter(string? Status, string? Type, string? AssetId, string? ClientId);

public interface IMovementCustodyExceptionRepository : IMongoRepository<MovementCustodyException>
{
    /// <summary>
    /// Opens the exception, or, when one with the same dedupe key is still open, counts one more occurrence.
    /// Returns the new exception's id when one was opened (it then gets its number from <paramref name="number"/>),
    /// else null. Safe to call again with the same signal.
    /// </summary>
    Task<string?> RaiseAsync(
        MovementCustodyException exception, Func<CancellationToken, Task<string>> number, CancellationToken cancellationToken = default);

    /// <summary>Whether an exception with this key was ever raised (open or resolved).</summary>
    Task<bool> ExistsAsync(string dedupeKey, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<MovementCustodyException>> SearchAsync(MovementCustodyExceptionFilter filter, CancellationToken cancellationToken = default);

    /// <summary>Resolves the open (or acknowledged) exception with this key, if any; returns the ones resolved.</summary>
    Task<IReadOnlyList<MovementCustodyException>> ResolveActiveAsync(
        string dedupeKey, string resolvedBy, string resolution, DateTime at, CancellationToken cancellationToken = default);
}

public sealed class MovementCustodyExceptionRepository(IMongoDatabase database)
    : MongoRepository<MovementCustodyException>(database.GetCollection<MovementCustodyException>(CollectionName)),
        IMovementCustodyExceptionRepository, IMongoIndexConfigurator
{
    public const string CollectionName = "movement_custody_exceptions";

    public async Task<string?> RaiseAsync(
        MovementCustodyException exception, Func<CancellationToken, Task<string>> number, CancellationToken cancellationToken = default)
    {
        var filter = Builders<MovementCustodyException>.Filter;
        var update = Builders<MovementCustodyException>.Update
            .SetOnInsert(x => x.ExceptionType, exception.ExceptionType)
            .SetOnInsert(x => x.Severity, exception.Severity)
            .SetOnInsert(x => x.AssetId, exception.AssetId)
            .SetOnInsert(x => x.AssetCode, exception.AssetCode)
            .SetOnInsert(x => x.AssetName, exception.AssetName)
            .SetOnInsert(x => x.Title, exception.Title)
            .SetOnInsert(x => x.Details, exception.Details)
            .SetOnInsert(x => x.SourceModule, exception.SourceModule)
            .SetOnInsert(x => x.SourceReference, exception.SourceReference)
            .SetOnInsert(x => x.Location, exception.Location)
            .SetOnInsert(x => x.DetectedAt, exception.DetectedAt)
            .SetOnInsert(x => x.RelatedMovementId, exception.RelatedMovementId)
            .SetOnInsert(x => x.RelatedCustodyId, exception.RelatedCustodyId)
            .SetOnInsert(x => x.Status, MovementCustodyExceptionStatus.Open)
            .SetOnInsert(x => x.ClientId, exception.ClientId)
            .SetOnInsert(x => x.TenantId, exception.TenantId)
            .SetOnInsert(x => x.CreatedAt, DateTime.UtcNow)
            .SetOnInsert(x => x.CreatedBy, exception.CreatedBy)
            .SetOnInsert(x => x.IsDeleted, false)
            .Max(x => x.LastDetectedAt, exception.LastDetectedAt == default ? exception.DetectedAt : exception.LastDetectedAt)
            .Inc(x => x.Occurrences, 1);

        try
        {
            var result = await Collection.UpdateOneAsync(
                filter.Eq(x => x.DedupeKey, exception.DedupeKey) & filter.Eq(x => x.Active, true),
                update, new UpdateOptions { IsUpsert = true }, cancellationToken);
            if (result.UpsertedId is null)
            {
                return null;
            }

            // Numbered only when really opened, so repeats of a signal leave no gaps in the numbers.
            var id = result.UpsertedId.AsObjectId.ToString();
            await Collection.UpdateOneAsync(filter.Eq(x => x.Id, id),
                Builders<MovementCustodyException>.Update.Set(x => x.ExceptionNumber, await number(cancellationToken)),
                cancellationToken: cancellationToken);
            return id;
        }
        catch (MongoWriteException error) when (error.WriteError.Category == ServerErrorCategory.DuplicateKey)
        {
            return null; // opened at the same moment by another run
        }
    }

    public async Task<IReadOnlyList<MovementCustodyException>> ResolveActiveAsync(
        string dedupeKey, string resolvedBy, string resolution, DateTime at, CancellationToken cancellationToken = default)
    {
        var filter = Builders<MovementCustodyException>.Filter;
        var resolved = new List<MovementCustodyException>();
        foreach (var open in await Find(filter.Eq(x => x.DedupeKey, dedupeKey) & filter.Eq(x => x.Active, true)).ToListAsync(cancellationToken))
        {
            var result = await Collection.UpdateOneAsync(
                filter.Eq(x => x.Id, open.Id) & filter.Eq(x => x.Active, true),
                Builders<MovementCustodyException>.Update
                    .Set(x => x.Status, MovementCustodyExceptionStatus.Resolved)
                    .Set(x => x.Active, false)
                    .Set(x => x.ResolvedBy, resolvedBy)
                    .Set(x => x.ResolvedAt, at)
                    .Set(x => x.Resolution, resolution)
                    .Set(x => x.UpdatedAt, at)
                    .Set(x => x.UpdatedBy, resolvedBy),
                cancellationToken: cancellationToken);
            if (result.ModifiedCount > 0)
            {
                resolved.Add(open);
            }
        }

        return resolved;
    }

    public Task<bool> ExistsAsync(string dedupeKey, CancellationToken cancellationToken = default) =>
        Find(Builders<MovementCustodyException>.Filter.Eq(x => x.DedupeKey, dedupeKey)).AnyAsync(cancellationToken);

    public async Task<IReadOnlyList<MovementCustodyException>> SearchAsync(MovementCustodyExceptionFilter filter, CancellationToken cancellationToken = default)
    {
        var builder = Builders<MovementCustodyException>.Filter;
        var query = builder.Ne(x => x.IsDeleted, true);
        if (!string.IsNullOrWhiteSpace(filter.Status)) query &= builder.Eq(x => x.Status, filter.Status.Trim());
        if (!string.IsNullOrWhiteSpace(filter.Type)) query &= builder.Eq(x => x.ExceptionType, filter.Type.Trim());
        if (!string.IsNullOrWhiteSpace(filter.AssetId)) query &= builder.Eq(x => x.AssetId, filter.AssetId.Trim());
        if (!string.IsNullOrWhiteSpace(filter.ClientId)) query &= builder.Eq(x => x.ClientId, filter.ClientId);

        return await Find(query).SortByDescending(x => x.LastDetectedAt).Limit(1000).ToListAsync(cancellationToken);
    }

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            new CreateIndexModel<MovementCustodyException>(
                Builders<MovementCustodyException>.IndexKeys.Ascending(x => x.DedupeKey),
                new CreateIndexOptions<MovementCustodyException>
                {
                    Name = "ux_mc_exception_active_key",
                    Unique = true,
                    PartialFilterExpression = Builders<MovementCustodyException>.Filter.Eq(x => x.Active, true)
                }),
            new CreateIndexModel<MovementCustodyException>(
                Builders<MovementCustodyException>.IndexKeys.Ascending(x => x.Status).Descending(x => x.LastDetectedAt),
                new CreateIndexOptions { Name = "ix_mc_exception_status" }),
            new CreateIndexModel<MovementCustodyException>(
                Builders<MovementCustodyException>.IndexKeys.Ascending(x => x.AssetId),
                new CreateIndexOptions { Name = "ix_mc_exception_asset" })
        ], cancellationToken);
}
