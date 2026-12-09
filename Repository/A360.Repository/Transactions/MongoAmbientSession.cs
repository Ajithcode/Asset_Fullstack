using MongoDB.Driver;

namespace A360.Repository.Transactions;

/// <summary>
/// The Mongo session of the transaction running on the current async flow, if any. Repositories built on
/// <see cref="Repositories.MongoRepository{TEntity}"/> read and write through it, so code that already saves through
/// repositories joins a transaction just by running inside <see cref="Enter"/>. With no session (the default) every
/// call behaves exactly as before.
/// </summary>
public static class MongoAmbientSession
{
    private static readonly AsyncLocal<IClientSessionHandle?> CurrentSession = new();

    public static IClientSessionHandle? Current => CurrentSession.Value;

    /// <summary>Makes the session current until the returned scope is disposed (scopes nest).</summary>
    public static IDisposable Enter(IClientSessionHandle session)
    {
        var previous = CurrentSession.Value;
        CurrentSession.Value = session;
        return new Scope(previous);
    }

    private sealed class Scope(IClientSessionHandle? previous) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            CurrentSession.Value = previous;
        }
    }
}
