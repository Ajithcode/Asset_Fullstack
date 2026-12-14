using System.Text.RegularExpressions;
using A360.MovementCustody.Domain.Entities;
using A360.Repository.Repositories;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.MovementCustody.Repository.Repositories;

/// <param name="Status">A stage, several joined by "," or "+", "open" / "All Open" (still being worked), "finished", or null for all.</param>
public sealed record MovementCustodyExceptionFilter(
    string? Status, string? Type, string? AssetId, string? ClientId,
    string? Severity = null, string? SiteId = null, string? Search = null, int Limit = 1000);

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
        var definition = ExceptionTypeCatalogue.Find(exception.ExceptionType);
        var sla = exception.SlaHours ?? definition?.SlaHours;
        var update = Builders<MovementCustodyException>.Update
            .SetOnInsert(x => x.ExceptionType, definition?.Type ?? exception.ExceptionType)
            .SetOnInsert(x => x.Severity, string.IsNullOrWhiteSpace(exception.Severity) ? definition?.DefaultSeverity ?? MovementCustodyExceptionSeverity.Medium : exception.Severity)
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
            .SetOnInsert(x => x.Status, MovementCustodyExceptionStatus.Detected)
            .SetOnInsert(x => x.SiteId, exception.SiteId)
            .SetOnInsert(x => x.SiteName, exception.SiteName)
            .SetOnInsert(x => x.DetectedBy, exception.DetectedBy)
            .SetOnInsert(x => x.Sources, exception.Sources.Count > 0 ? exception.Sources : definition?.DetectedFrom.ToList() ?? [])
            .SetOnInsert(x => x.ExpectedLocation, exception.ExpectedLocation)
            .SetOnInsert(x => x.ObservedLocation, exception.ObservedLocation ?? exception.Location)
            .SetOnInsert(x => x.LinkedType, exception.LinkedType)
            .SetOnInsert(x => x.LinkedId, exception.LinkedId)
            .SetOnInsert(x => x.LinkedNumber, exception.LinkedNumber)
            .SetOnInsert(x => x.LinkedNote, exception.LinkedNote)
            .SetOnInsert(x => x.CurrentCustodian, exception.CurrentCustodian)
            .SetOnInsert(x => x.SlaHours, sla)
            .SetOnInsert(x => x.DueAt, sla is null ? null : exception.DetectedAt.AddHours(sla.Value))
            .SetOnInsert(x => x.Manual, exception.Manual)
            .SetOnInsert(x => x.History, new List<ExceptionActivity>
            {
                new() { At = exception.DetectedAt, By = exception.DetectedBy ?? exception.SourceModule, Action = "Detected", ToStatus = MovementCustodyExceptionStatus.Detected, Remarks = exception.Title }
            })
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
        var status = filter.Status?.Trim();
        if (!string.IsNullOrWhiteSpace(status) && !status.Equals("all", StringComparison.OrdinalIgnoreCase))
        {
            if (status.Equals("open", StringComparison.OrdinalIgnoreCase) || status.Equals("all open", StringComparison.OrdinalIgnoreCase)
                || status.Equals("active", StringComparison.OrdinalIgnoreCase))
            {
                query &= builder.Eq(x => x.Active, true);
            }
            else if (status.Equals("finished", StringComparison.OrdinalIgnoreCase))
            {
                query &= builder.Ne(x => x.Active, true);
            }
            else
            {
                var stages = status.Split([',', '+'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .SelectMany(value => MovementCustodyExceptionStatus.Normalize(value) is { } stage ? MovementCustodyExceptionStatus.StoredAs(stage) : [value])
                    .Distinct().ToList();
                query &= builder.In(x => x.Status, stages);
            }
        }

        if (!string.IsNullOrWhiteSpace(filter.Type))
        {
            var types = filter.Type.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .SelectMany(value => MovementCustodyExceptionType.Normalize(value) is { } type ? MovementCustodyExceptionType.StoredAs(type) : [value])
                .Distinct().ToList();
            query &= builder.In(x => x.ExceptionType, types);
        }

        if (!string.IsNullOrWhiteSpace(filter.AssetId)) query &= builder.Eq(x => x.AssetId, filter.AssetId.Trim());
        if (!string.IsNullOrWhiteSpace(filter.ClientId)) query &= builder.Eq(x => x.ClientId, filter.ClientId);
        if (!string.IsNullOrWhiteSpace(filter.Severity))
        {
            query &= builder.Regex(x => x.Severity, new BsonRegularExpression($"^{Regex.Escape(filter.Severity.Trim())}$", "i"));
        }

        if (!string.IsNullOrWhiteSpace(filter.SiteId)) query &= builder.Eq(x => x.SiteId, filter.SiteId.Trim());
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var pattern = new BsonRegularExpression(Regex.Escape(filter.Search.Trim()), "i");
            query &= builder.Regex(x => x.ExceptionNumber, pattern) | builder.Regex(x => x.AssetCode, pattern) | builder.Regex(x => x.AssetName, pattern)
                     | builder.Regex(x => x.LinkedNumber, pattern) | builder.Regex(x => x.Title, pattern) | builder.Regex("current_custodian.custodian_name", pattern)
                     | builder.Regex("assigned_to.name", pattern);
        }

        return await Find(query).SortByDescending(x => x.LastDetectedAt).Limit(Math.Clamp(filter.Limit, 1, 5000)).ToListAsync(cancellationToken);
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
