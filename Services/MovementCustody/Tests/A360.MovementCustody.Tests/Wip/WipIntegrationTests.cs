using A360.MovementCustody.Integration;
using A360.MovementCustody.Integration.Assets;
using A360.MovementCustody.Integration.Availability;
using A360.MovementCustody.Integration.Wip;
using A360.MovementCustody.Repository.Repositories;
using A360.MovementCustody.Domain.Entities;
using A360.MovementCustody.Tests.Infrastructure;
using A360.Wip.Domain.Entities;
using A360.Wip.Repository.Repositories;
using Microsoft.Extensions.Logging.Abstractions;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.MovementCustody.Tests.Wip;

[Collection(MongoCollection.Name)]
public sealed class WipIntegrationTests(MongoFixture mongo)
{
    private static readonly DateTime Now = DateTime.UtcNow;

    private static WipRule Rule(IMongoDatabase database, WipIntegrationSettings? settings = null)
    {
        settings ??= new WipIntegrationSettings();
        return new WipRule(new MongoWipUsageReader(database, settings), new MongoAssetCatalog(database), settings);
    }

    private static AvailabilityRequest Request(AvailabilityOperation operation, string asset, DateTime from, DateTime to, string movementType = "Transfer") =>
        new(operation, [asset], from, to, MovementTypeByAsset: new Dictionary<string, string> { [asset] = movementType });

    private static Task<WipAssetAllocation> AllocateAsync(IMongoDatabase database, string assetId, DateTime from, DateTime? to,
        string status = WipAllocationStatus.Active, string number = "ALC-000001") =>
        new WipAssetAllocationRepository(database).CreateAsync(new WipAssetAllocation
        {
            AllocationNumber = number, AssetId = assetId, JobId = "JOB-7", ProjectId = "PRJ-0001",
            AllocatedFrom = from, AllocatedTo = to, Status = status
        });

    [Fact]
    public async Task An_active_allocation_blocks_check_out_reservation_and_movement_in_its_period_only()
    {
        var database = mongo.NewDatabase();
        var asset = await Seed.AssetAsync(database, "AR000901", tag: "GEN-901");
        await AllocateAsync(database, "GEN-901", Now.AddDays(2), Now.AddDays(5));

        foreach (var operation in new[] { AvailabilityOperation.CheckOut, AvailabilityOperation.Reservation, AvailabilityOperation.Movement })
        {
            var block = Assert.Single(await Rule(database).CheckAsync(Request(operation, asset, Now.AddDays(4), Now.AddDays(6)), default));
            Assert.Equal(SourceModules.Wip, block.Source);
            Assert.Equal("ALC-000001", block.Reference);
            Assert.Contains("allocated to JOB-7", block.Reason);
        }

        Assert.Empty(await Rule(database).CheckAsync(Request(AvailabilityOperation.CheckOut, asset, Now, Now.AddDays(1)), default));
        Assert.Empty(await Rule(database).CheckAsync(Request(AvailabilityOperation.CheckOut, asset, Now.AddDays(5), Now.AddDays(6)), default));
    }

    [Fact]
    public async Task An_open_ended_allocation_blocks_until_released_and_a_deployment_may_still_move_the_asset()
    {
        var database = mongo.NewDatabase();
        var asset = await Seed.AssetAsync(database, "AR000902");
        var allocation = await AllocateAsync(database, "ar000902", Now.AddDays(-1), null);  // WIP may differ in case

        Assert.Single(await Rule(database).CheckAsync(Request(AvailabilityOperation.Reservation, asset, Now.AddDays(30), Now.AddDays(31)), default));
        Assert.Empty(await Rule(database).CheckAsync(Request(AvailabilityOperation.Movement, asset, Now, Now.AddHours(2), "Deployment"), default));

        allocation.Status = WipAllocationStatus.Released;
        await new WipAssetAllocationRepository(database).UpdateAsync(allocation.Id, allocation);
        Assert.Empty(await Rule(database).CheckAsync(Request(AvailabilityOperation.Reservation, asset, Now.AddDays(30), Now.AddDays(31)), default));
    }

    [Fact]
    public async Task A_running_job_on_the_asset_blocks_but_a_planned_or_finished_one_does_not()
    {
        var database = mongo.NewDatabase();
        var asset = await Seed.AssetAsync(database, "AR000903", tag: "PMP-903");
        var jobs = database.GetCollection<BsonDocument>("job_masters");
        await jobs.InsertOneAsync(new BsonDocument { { "job_id", "JOB-1" }, { "job_name", "Line 2 rebuild" }, { "asset_id", "PMP-903" }, { "status", "Planned" }, { "is_deleted", false } });
        await jobs.InsertOneAsync(new BsonDocument { { "job_id", "JOB-2" }, { "job_name", "Old job" }, { "asset_id", "PMP-903" }, { "status", "Completed" }, { "is_deleted", false } });
        Assert.Empty(await Rule(database).CheckAsync(Request(AvailabilityOperation.CheckOut, asset, Now, Now.AddDays(1)), default));

        await jobs.InsertOneAsync(new BsonDocument
        {
            { "job_id", "JOB-3" }, { "job_name", "Pump overhaul" }, { "asset_id", "PMP-903" }, { "status", "In Progress" },
            { "planned_end_date", Now.AddDays(3) }, { "is_deleted", false }
        });
        var block = Assert.Single(await Rule(database).CheckAsync(Request(AvailabilityOperation.CheckOut, asset, Now, Now.AddDays(1)), default));
        Assert.Equal("JOB-3", block.Reference);
        Assert.Contains("Pump overhaul", block.Reason);

        // Past its planned end: no longer blocks a later period.
        Assert.Empty(await Rule(database).CheckAsync(Request(AvailabilityOperation.CheckOut, asset, Now.AddDays(4), Now.AddDays(5)), default));
    }

    [Fact]
    public async Task The_guard_refuses_a_reservation_of_an_allocated_asset_and_writes_nothing()
    {
        var database = mongo.NewDatabase();
        foreach (var name in new[] { AvailabilityGuard.LockCollection, "asset_reservations" })
        {
            try { await database.CreateCollectionAsync(name); } catch (MongoCommandException) { }
        }

        var asset = await Seed.AssetAsync(database, "AR000904");
        await AllocateAsync(database, "AR000904", Now, Now.AddDays(10));
        var reservations = new AssetReservationRepository(database);
        var guard = new AvailabilityGuard(mongo.Client, database, [Rule(database)],
            new AvailabilityGuardSettings { RequireTransactions = true }, NullLogger<AvailabilityGuard>.Instance);

        await Assert.ThrowsAsync<AvailabilityBlockedException>(() => guard.SaveAsync(
            new AvailabilityRequest(AvailabilityOperation.Reservation, [asset], Now.AddDays(1), Now.AddDays(2)),
            async token => await reservations.CreateAsync(new AssetReservation { ReservationNumber = "RSV-1" }, token)));
        Assert.Empty(await reservations.GetAllAsync());
    }

    [Fact]
    public async Task Wip_finds_overlapping_active_allocations_of_an_asset()
    {
        var database = mongo.NewDatabase();
        var repository = new WipAssetAllocationRepository(database);
        var first = await AllocateAsync(database, "GEN-1", Now, Now.AddDays(3));
        await AllocateAsync(database, "GEN-1", Now.AddDays(10), null, number: "ALC-000002");
        await AllocateAsync(database, "GEN-1", Now.AddDays(-9), Now.AddDays(-8), WipAllocationStatus.Released, "ALC-000003");

        Assert.Equal("ALC-000001", Assert.Single(await repository.GetActiveOverlappingAsync("GEN-1", Now.AddDays(2), Now.AddDays(4), null)).AllocationNumber);
        Assert.Empty(await repository.GetActiveOverlappingAsync("GEN-1", Now.AddDays(2), Now.AddDays(4), first.Id));
        Assert.Equal("ALC-000002", Assert.Single(await repository.GetActiveOverlappingAsync("GEN-1", Now.AddDays(20), null, null)).AllocationNumber);
        Assert.Empty(await repository.GetActiveOverlappingAsync("GEN-1", Now.AddDays(-9), Now.AddDays(-8), null));
    }
}
