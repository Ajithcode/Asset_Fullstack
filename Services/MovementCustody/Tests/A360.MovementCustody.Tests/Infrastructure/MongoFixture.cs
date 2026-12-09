using EphemeralMongo;
using MongoDB.Driver;

namespace A360.MovementCustody.Tests.Infrastructure;

/// <summary>
/// One throw-away mongod per test run, started as a single-node replica set so multi-document transactions work
/// (the availability re-check and the booking save share one transaction). Each test asks for its own database.
/// </summary>
public sealed class MongoFixture : IAsyncLifetime
{
    private IMongoRunner? _runner;

    public IMongoClient Client { get; private set; } = null!;

    public string ConnectionString => _runner!.ConnectionString;

    public Task InitializeAsync()
    {
        _runner = MongoRunner.Run(new MongoRunnerOptions { UseSingleNodeReplicaSet = true });
        Client = new MongoClient(_runner.ConnectionString);
        return Task.CompletedTask;
    }

    public IMongoDatabase NewDatabase() => Client.GetDatabase("mc_test_" + Guid.NewGuid().ToString("N")[..12]);

    public Task DisposeAsync()
    {
        _runner?.Dispose();
        return Task.CompletedTask;
    }
}

[CollectionDefinition(Name)]
public sealed class MongoCollection : ICollectionFixture<MongoFixture>
{
    public const string Name = "mongo";
}
