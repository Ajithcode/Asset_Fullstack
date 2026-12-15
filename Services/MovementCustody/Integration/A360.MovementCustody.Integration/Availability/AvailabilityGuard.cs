using A360.Repository.Transactions;
using Microsoft.Extensions.Logging;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.MovementCustody.Integration.Availability;

public sealed class AvailabilityGuardSettings
{
    public const string SectionName = "AvailabilityGuard";

    /// <summary>
    /// Refuse to save when the database cannot run transactions (a standalone mongod). Off by default so a local
    /// standalone database still works; Atlas and replica sets always run the checks and the save in one transaction.
    /// </summary>
    public bool RequireTransactions { get; set; }
}

/// <summary>
/// Runs every availability rule again inside the transaction that saves a booking, check-out or movement.
/// Each save first bumps one lock document per asset, so two saves for the same asset always write the same
/// document: the second gets a write conflict, the driver retries it, and its re-run of the rules then sees the first
/// booking. A blocked or failed save aborts the transaction, so nothing is written.
/// </summary>
public sealed class AvailabilityGuard
{
    public const string LockCollection = "movement_custody_asset_locks";

    private static int _standaloneWarned;

    private readonly IMongoClient _client;
    private readonly IMongoCollection<BsonDocument> _locks;
    private readonly IReadOnlyList<IAvailabilityRule> _rules;
    private readonly AvailabilityGuardSettings _settings;
    private readonly ILogger<AvailabilityGuard> _logger;

    public AvailabilityGuard(
        IMongoClient client,
        IMongoDatabase database,
        IEnumerable<IAvailabilityRule> rules,
        AvailabilityGuardSettings settings,
        ILogger<AvailabilityGuard> logger)
    {
        _client = client;
        _locks = database.GetCollection<BsonDocument>(LockCollection);
        _rules = rules.OrderBy(rule => rule.Order).ToList();
        _settings = settings;
        _logger = logger;
    }

    /// <summary>Runs the rules without saving (for previews and early validation). Not a guarantee: SaveAsync re-checks.</summary>
    public async Task<IReadOnlyList<AvailabilityBlock>> CheckAsync(AvailabilityRequest request, CancellationToken cancellationToken = default)
    {
        var blocks = new List<AvailabilityBlock>();
        foreach (var rule in _rules)
        {
            blocks.AddRange(await rule.CheckAsync(request, cancellationToken));
        }

        return blocks;
    }

    /// <summary>
    /// Checks and saves in one transaction. <paramref name="save"/> writes through the repositories, which join the
    /// transaction on their own; it may run more than once when the driver retries after a write conflict, so it must
    /// rebuild its state on each call. When <paramref name="commitWhen"/> returns false for the result (the save
    /// found a problem of its own), the transaction is aborted and the result returned.
    /// </summary>
    /// <exception cref="AvailabilityBlockedException">A rule blocked one of the assets.</exception>
    /// <exception cref="SourceModuleUnavailableException">A source module could not be read.</exception>
    public async Task<T> SaveAsync<T>(
        AvailabilityRequest request,
        Func<CancellationToken, Task<T>> save,
        Func<T, bool>? commitWhen = null,
        CancellationToken cancellationToken = default)
    {
        using var session = await _client.StartSessionAsync(cancellationToken: cancellationToken);
        try
        {
            return await session.WithTransactionAsync(async (transaction, token) =>
            {
                using var scope = MongoAmbientSession.Enter(transaction);
                await RunAsync(request, transaction, token);
                var result = await save(token);
                if (commitWhen is not null && !commitWhen(result))
                {
                    throw new RollBack<T>(result);
                }

                return result;
            }, cancellationToken: cancellationToken);
        }
        catch (RollBack<T> rollBack)
        {
            return rollBack.Result;
        }
        catch (MongoException exception) when (MongoTransactions.IsTransactionsUnsupported(exception))
        {
            return await SaveWithoutTransactionAsync(request, save, exception, cancellationToken);
        }
        catch (NotSupportedException exception) when (MongoTransactions.IsTransactionsUnsupported(exception))
        {
            // The driver refuses before the work starts once it knows the server is standalone.
            return await SaveWithoutTransactionAsync(request, save, exception, cancellationToken);
        }
    }

    private async Task<T> SaveWithoutTransactionAsync<T>(
        AvailabilityRequest request,
        Func<CancellationToken, Task<T>> save,
        Exception cause,
        CancellationToken cancellationToken)
    {
        if (_settings.RequireTransactions)
        {
            throw new InvalidOperationException(
                "The database does not support transactions (standalone mongod); AvailabilityGuard:RequireTransactions is on.", cause);
        }

        if (Interlocked.Exchange(ref _standaloneWarned, 1) == 0)
        {
            _logger.LogWarning("MongoDB is a standalone server: availability checks run just before each save instead of in its transaction. Use a replica set or Atlas in production.");
        }

        await RunAsync(request, null, cancellationToken);
        return await save(cancellationToken);
    }

    private async Task RunAsync(AvailabilityRequest request, IClientSessionHandle? session, CancellationToken cancellationToken)
    {
        var assetIds = request.AssetIds.Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.Ordinal).Order().ToList();
        if (session is not null)
        {
            var now = DateTime.UtcNow;
            foreach (var assetId in assetIds)
            {
                await _locks.UpdateOneAsync(session,
                    Builders<BsonDocument>.Filter.Eq("_id", assetId),
                    Builders<BsonDocument>.Update.Inc("version", 1).Set("touched_at", now).Set("operation", request.Operation.ToString()),
                    new UpdateOptions { IsUpsert = true },
                    cancellationToken);
            }
        }

        var blocks = await CheckAsync(request with { AssetIds = assetIds }, cancellationToken);
        if (blocks.Count > 0)
        {
            throw new AvailabilityBlockedException(blocks);
        }
    }

    private sealed class RollBack<TResult>(TResult result) : Exception("Save rolled back by its own validation")
    {
        public TResult Result { get; } = result;
    }
}
