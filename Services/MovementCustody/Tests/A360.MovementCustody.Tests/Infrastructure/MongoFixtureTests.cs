using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.MovementCustody.Tests.Infrastructure;

[Collection(MongoCollection.Name)]
public sealed class MongoFixtureTests(MongoFixture mongo)
{
    [Fact]
    public async Task Aborted_transaction_leaves_no_writes()
    {
        var database = mongo.NewDatabase();
        await database.CreateCollectionAsync("probe");
        var collection = database.GetCollection<BsonDocument>("probe");

        using (var session = await mongo.Client.StartSessionAsync())
        {
            session.StartTransaction();
            await collection.InsertOneAsync(session, new BsonDocument("x", 1));
            await session.AbortTransactionAsync();
        }

        Assert.Equal(0, await collection.CountDocumentsAsync(FilterDefinition<BsonDocument>.Empty));
    }
}
