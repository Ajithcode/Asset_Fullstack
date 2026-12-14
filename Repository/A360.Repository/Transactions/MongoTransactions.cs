using MongoDB.Driver;

namespace A360.Repository.Transactions;

/// <summary>
/// Runs work in one transaction that repositories (and the outbox) join through <see cref="MongoAmbientSession"/>.
/// Inside an already running transaction it just runs the work. On a standalone server (no transactions) the work
/// runs without one, as before.
/// </summary>
public static class MongoTransactions
{
    /// <remarks><paramref name="work"/> may run more than once when the driver retries after a write conflict.</remarks>
    public static async Task<T> RunAsync<T>(IMongoClient client, Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken = default)
    {
        if (MongoAmbientSession.Current is not null)
        {
            return await work(cancellationToken);
        }

        using var session = await client.StartSessionAsync(cancellationToken: cancellationToken);
        try
        {
            return await session.WithTransactionAsync(async (transaction, token) =>
            {
                using var scope = MongoAmbientSession.Enter(transaction);
                return await work(token);
            }, cancellationToken: cancellationToken);
        }
        catch (MongoException exception) when (IsTransactionsUnsupported(exception))
        {
            return await work(cancellationToken);
        }
        catch (NotSupportedException exception) when (IsTransactionsUnsupported(exception))
        {
            // The driver refuses before the work starts when it already knows the server is standalone.
            return await work(cancellationToken);
        }
    }

    public static Task RunAsync(IMongoClient client, Func<CancellationToken, Task> work, CancellationToken cancellationToken = default) =>
        RunAsync(client, async token => { await work(token); return true; }, cancellationToken);

    public static bool IsTransactionsUnsupported(MongoException exception) =>
        exception is MongoCommandException { Code: 20 }
        || exception.Message.Contains("only allowed on a replica set member", StringComparison.OrdinalIgnoreCase);

    public static bool IsTransactionsUnsupported(NotSupportedException exception) =>
        exception.Message.Contains("do not support transactions", StringComparison.OrdinalIgnoreCase);
}
