using A360.MovementCustody.Integration.Availability;
using A360.MovementCustody.Tests.Infrastructure;
using A360.Repository.Transactions;
using Microsoft.Extensions.Logging.Abstractions;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.MovementCustody.Tests.Availability;

[Collection(MongoCollection.Name)]
public sealed class AvailabilityGuardTests(MongoFixture mongo)
{
    /// <summary>Blocks an asset that already has a booking overlapping the period, reading inside the transaction.</summary>
    private sealed class BookingRule(IMongoCollection<BsonDocument> bookings) : IAvailabilityRule
    {
        public int Order => 10;

        public async Task<IReadOnlyList<AvailabilityBlock>> CheckAsync(AvailabilityRequest request, CancellationToken cancellationToken)
        {
            var filter = Builders<BsonDocument>.Filter.In("asset_id", request.AssetIds)
                & Builders<BsonDocument>.Filter.Lt("from", request.ToUtc)
                & Builders<BsonDocument>.Filter.Gt("to", request.FromUtc);
            var session = MongoAmbientSession.Current!;
            var taken = await bookings.Find(session, filter).ToListAsync(cancellationToken);
            return taken.Select(doc => new AvailabilityBlock(doc["asset_id"].AsString, "Movement & Custody", "Already booked")).ToList();
        }
    }

    private static async Task<(AvailabilityGuard Guard, IMongoCollection<BsonDocument> Bookings)> SetUpAsync(
        MongoFixture mongo, params IAvailabilityRule[] extra)
    {
        var database = mongo.NewDatabase();
        await database.CreateCollectionAsync("bookings");
        await database.CreateCollectionAsync(AvailabilityGuard.LockCollection);
        var bookings = database.GetCollection<BsonDocument>("bookings");
        var guard = new AvailabilityGuard(mongo.Client, database, [new BookingRule(bookings), .. extra],
            new AvailabilityGuardSettings(), NullLogger<AvailabilityGuard>.Instance);
        return (guard, bookings);
    }

    private static Func<CancellationToken, Task<bool>> Book(IMongoCollection<BsonDocument> bookings, string assetId, DateTime from, DateTime to) =>
        async token =>
        {
            await bookings.InsertOneAsync(MongoAmbientSession.Current!,
                new BsonDocument { { "asset_id", assetId }, { "from", from }, { "to", to } }, cancellationToken: token);
            return true;
        };

    [Fact]
    public async Task Double_booking_is_prevented_when_two_saves_race_for_the_same_asset()
    {
        var (guard, bookings) = await SetUpAsync(mongo);
        var from = DateTime.UtcNow.AddDays(1);
        var to = from.AddHours(4);
        var request = new AvailabilityRequest(AvailabilityOperation.Reservation, ["A1"], from, to);

        // Both saves pass their first check (nothing booked yet) and then insert: without the lock document
        // snapshot isolation would let both commit.
        using var bothChecked = new Barrier(2);
        async Task<string> AttemptAsync()
        {
            try
            {
                var first = true;
                await guard.SaveAsync(request, async token =>
                {
                    if (first)
                    {
                        first = false;
                        await Task.Run(() => bothChecked.SignalAndWait(TimeSpan.FromSeconds(5)), token);
                    }

                    return await Book(bookings, "A1", from, to)(token);
                });
                return "saved";
            }
            catch (AvailabilityBlockedException)
            {
                return "blocked";
            }
        }

        var results = await Task.WhenAll(Task.Run(AttemptAsync), Task.Run(AttemptAsync));

        Assert.Equal(1, results.Count(result => result == "saved"));
        Assert.Equal(1, results.Count(result => result == "blocked"));
        Assert.Equal(1, await bookings.CountDocumentsAsync(FilterDefinition<BsonDocument>.Empty));
    }

    [Fact]
    public async Task A_blocked_save_writes_nothing()
    {
        var (guard, bookings) = await SetUpAsync(mongo);
        var from = DateTime.UtcNow.AddDays(1);
        await guard.SaveAsync(new AvailabilityRequest(AvailabilityOperation.Reservation, ["A1"], from, from.AddHours(2)), Book(bookings, "A1", from, from.AddHours(2)));

        await Assert.ThrowsAsync<AvailabilityBlockedException>(() =>
            guard.SaveAsync(new AvailabilityRequest(AvailabilityOperation.CheckOut, ["A1"], from.AddHours(1), from.AddHours(3)),
                Book(bookings, "A1", from.AddHours(1), from.AddHours(3))));

        Assert.Equal(1, await bookings.CountDocumentsAsync(FilterDefinition<BsonDocument>.Empty));
    }

    [Fact]
    public async Task A_save_that_fails_its_own_validation_is_rolled_back()
    {
        var (guard, bookings) = await SetUpAsync(mongo);
        var from = DateTime.UtcNow.AddDays(1);

        var saved = await guard.SaveAsync(new AvailabilityRequest(AvailabilityOperation.CheckOut, ["A2"], from, from.AddHours(1)),
            async token => { await Book(bookings, "A2", from, from.AddHours(1))(token); return false; },
            commitWhen: ok => ok);

        Assert.False(saved);
        Assert.Equal(0, await bookings.CountDocumentsAsync(FilterDefinition<BsonDocument>.Empty));
    }
}
