using A360.MovementCustody.Api.Contracts;
using A360.MovementCustody.Api.Endpoints;
using A360.MovementCustody.Api.Integration;
using A360.MovementCustody.Domain.Entities;
using A360.MovementCustody.Integration.Administration;
using A360.MovementCustody.Integration.Assets;
using A360.MovementCustody.Integration.Availability;
using A360.MovementCustody.Repository.Repositories;
using A360.MovementCustody.Tests.Infrastructure;
using A360.Repository.Repositories;
using A360.Repository.Sequences;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using MongoDB.Driver;

namespace A360.MovementCustody.Tests.Integration;

[Collection(MongoCollection.Name)]
public sealed class AssetLifecycleIntegrationTests(MongoFixture mongo)
{
    private sealed class World
    {
        public required IMongoDatabase Database { get; init; }
        public required AssetReservationRepository Reservations { get; init; }
        public required AssetMovementRepository Movements { get; init; }
        public required AssetCheckOutRepository CheckOuts { get; init; }
        public required CustodyRecordRepository Custody { get; init; }
        public required AvailabilityGuard Guard { get; init; }
        public required MovementCustodyIntegration Integration { get; init; }
        public required INumberingService Numbering { get; init; }
        public required RecordingEventLogger Events { get; init; }
        public required AssetLifecycleEnforcer Enforcer { get; init; }
    }

    private async Task<World> WorldAsync()
    {
        var database = mongo.NewDatabase();
        var reservations = new AssetReservationRepository(database);
        var movements = new AssetMovementRepository(database);
        var checkOuts = new AssetCheckOutRepository(database);
        var custody = new CustodyRecordRepository(database);
        foreach (var configurator in new IMongoIndexConfigurator[] { reservations, movements, checkOuts, custody })
        {
            await configurator.CreateIndexesAsync();
        }

        // Collections must exist before a transaction writes to them on older servers.
        foreach (var name in new[] { AvailabilityGuard.LockCollection, "custody_records", "asset_check_outs", "asset_reservations", "asset_movements" })
        {
            try { await database.CreateCollectionAsync(name); } catch (MongoCommandException) { }
        }

        var catalog = new MongoAssetCatalog(database);
        var events = new RecordingEventLogger();
        var policies = new MongoPolicyProvider(database);
        var numbering = new NumberingService(database, new MongoSequenceGenerator(database));
        var guard = new AvailabilityGuard(mongo.Client, database, [new AssetLifecycleRule(catalog), new PolicyRule(policies, catalog)],
            new AvailabilityGuardSettings { RequireTransactions = true }, NullLogger<AvailabilityGuard>.Instance);
        return new World
        {
            Database = database,
            Reservations = reservations,
            Movements = movements,
            CheckOuts = checkOuts,
            Custody = custody,
            Events = events,
            Guard = guard,
            Integration = new MovementCustodyIntegration(guard, policies, new MongoMasterListProvider(database), catalog, numbering),
            Numbering = numbering,
            Enforcer = new AssetLifecycleEnforcer(mongo.Client, catalog, reservations, movements, events,
                NullLogger<AssetLifecycleEnforcer>.Instance)
        };
    }

    private static AssetReservation Reservation(string number, string status, params string[] assetIds) => new()
    {
        ReservationNumber = number,
        Status = status,
        StartAt = DateTime.UtcNow.AddDays(1),
        EndAt = DateTime.UtcNow.AddDays(2),
        Items = assetIds.Select(id => new ReservationItem { AssetId = id, AssetCode = id }).ToList()
    };

    private static AssetMovement Movement(string number, string status, params string[] assetIds) => new()
    {
        MovementNumber = number,
        Status = status,
        Assets = assetIds.Select(id => new MovementAsset { AssetId = id }).ToList()
    };

    [Fact]
    public async Task Disposing_an_asset_cancels_its_open_bookings_and_trims_shared_ones()
    {
        var world = await WorldAsync();
        var drill = await Seed.AssetAsync(world.Database, "AR000100", "Drill");
        var saw = await Seed.AssetAsync(world.Database, "AR000101", "Saw");

        var onlyDrill = await world.Reservations.CreateAsync(Reservation("RSV-1", ReservationStatus.Booked, drill));
        var both = await world.Reservations.CreateAsync(Reservation("RSV-2", ReservationStatus.PendingApproval, drill, saw));
        var inUse = await world.Reservations.CreateAsync(Reservation("RSV-3", ReservationStatus.InUse, drill));
        var unrelated = await world.Reservations.CreateAsync(Reservation("RSV-4", ReservationStatus.Booked, saw));
        var move = await world.Movements.CreateAsync(Movement("MOV-1", AssetMovementStatus.Requested, drill));
        var moving = await world.Movements.CreateAsync(Movement("MOV-2", AssetMovementStatus.InTransit, drill));

        Assert.Empty((await world.Enforcer.RunAsync(CancellationToken.None)).CancelledReservations);

        await Seed.SetAssetStatusAsync(world.Database, drill, "Disposed");
        var result = await world.Enforcer.RunAsync(CancellationToken.None);

        var cancelled = (await world.Reservations.GetByIdAsync(onlyDrill.Id))!;
        Assert.Equal(ReservationStatus.Cancelled, cancelled.Status);
        Assert.Equal(AssetLifecycleEnforcer.Actor, cancelled.CancelledBy);
        Assert.Contains("AR000100 is Disposed", cancelled.CancellationReason);

        var trimmed = (await world.Reservations.GetByIdAsync(both.Id))!;
        Assert.Equal(ReservationStatus.PendingApproval, trimmed.Status);
        Assert.Equal(saw, Assert.Single(trimmed.Items).AssetId);

        Assert.Equal(ReservationStatus.InUse, (await world.Reservations.GetByIdAsync(inUse.Id))!.Status);
        Assert.Equal(ReservationStatus.Booked, (await world.Reservations.GetByIdAsync(unrelated.Id))!.Status);
        Assert.Equal(AssetMovementStatus.Cancelled, (await world.Movements.GetByIdAsync(move.Id))!.Status);
        Assert.Equal(AssetMovementStatus.InTransit, (await world.Movements.GetByIdAsync(moving.Id))!.Status);

        Assert.Equal(["RSV-1"], result.CancelledReservations);
        Assert.Equal(["RSV-2"], result.TrimmedReservations);
        Assert.Equal(["MOV-1"], result.CancelledMovements);
        Assert.Equal(2, result.NeedsAttention.Count);
        Assert.All(world.Events.Events, e => Assert.Equal(AssetLifecycleEnforcer.Actor, e.By));

        // Idempotent: a second run changes nothing more.
        var again = await world.Enforcer.RunAsync(CancellationToken.None);
        Assert.Empty(again.CancelledReservations);
        Assert.Empty(again.TrimmedReservations);
        Assert.Empty(again.CancelledMovements);
    }

    [Theory]
    [InlineData("Disposed")]
    [InlineData("Lost")]
    public async Task Check_out_of_a_disposed_or_lost_asset_is_blocked_and_nothing_is_written(string status)
    {
        var world = await WorldAsync();
        var drill = await Seed.AssetAsync(world.Database, "AR000200", "Drill", status: status);

        var (created, problem) = await CheckOutEndpoints.CreateCheckOutsAsync(
            new CheckOutAssetsRequest([drill], new Custodian { CustodianType = "Employee", CustodianName = "Asha" },
                DateTime.UtcNow.AddDays(1), null, "Site work", null, null, null),
            null, world.CheckOuts, world.Custody, new RegisteredAssetReader(world.Database), world.Reservations, world.Integration,
            world.Numbering, new FakeCurrentUser(), world.Events, CancellationToken.None);

        Assert.Empty(created);
        var http = Assert.IsAssignableFrom<IStatusCodeHttpResult>(problem);
        Assert.Equal(StatusCodes.Status409Conflict, http.StatusCode);
        Assert.Equal(0, await world.Database.GetCollection<AssetCheckOut>("asset_check_outs").CountDocumentsAsync(FilterDefinition<AssetCheckOut>.Empty));
        Assert.Equal(0, await world.Database.GetCollection<CustodyRecord>("custody_records").CountDocumentsAsync(FilterDefinition<CustodyRecord>.Empty));
        Assert.Empty(world.Events.Events);
    }

    [Fact]
    public async Task Check_out_of_an_active_asset_commits_check_out_and_custody_together()
    {
        var world = await WorldAsync();
        var drill = await Seed.AssetAsync(world.Database, "AR000300", "Drill");

        var (created, problem) = await CheckOutEndpoints.CreateCheckOutsAsync(
            new CheckOutAssetsRequest([drill], new Custodian { CustodianType = "Employee", CustodianName = "Asha" },
                DateTime.UtcNow.AddDays(1), null, "Site work", null, null, null),
            null, world.CheckOuts, world.Custody, new RegisteredAssetReader(world.Database), world.Reservations, world.Integration,
            world.Numbering, new FakeCurrentUser(), world.Events, CancellationToken.None);

        Assert.Null(problem);
        var checkOut = Assert.Single(created);
        Assert.Equal("AR000300", checkOut.AssetCode);
        Assert.Equal("Drill", checkOut.AssetName);
        Assert.NotNull((await world.CheckOuts.GetByIdAsync(checkOut.Id))!.CustodyRecordId);
        Assert.NotNull(await world.Custody.GetCurrentForAssetAsync(drill));
        Assert.Single(world.Events.Events);
    }

    [Fact]
    public async Task Check_out_longer_than_the_policy_allows_is_refused_with_409_and_nothing_is_written()
    {
        var world = await WorldAsync();
        var drill = await Seed.AssetAsync(world.Database, "AR000400", "Drill", siteId: "SITE-1");
        await SeedAdministration.PolicyAsync(world.Database, A360.Domain.Policies.MovementCustodyPolicyTypes.CheckOut,
            A360.Domain.Policies.PolicyScopeLevels.Site, "SITE-1", new() { MaxDurationHours = 8 }, "Site 1: same day");

        var (created, problem) = await CheckOutEndpoints.CreateCheckOutsAsync(
            new CheckOutAssetsRequest([drill], new Custodian { CustodianType = "Employee", CustodianName = "Asha" },
                DateTime.UtcNow.AddDays(2), null, "Site work", null, null, null),
            null, world.CheckOuts, world.Custody, new RegisteredAssetReader(world.Database), world.Reservations, world.Integration,
            world.Numbering, new FakeCurrentUser(), world.Events, CancellationToken.None);

        Assert.Empty(created);
        Assert.Equal(StatusCodes.Status409Conflict, Assert.IsAssignableFrom<IStatusCodeHttpResult>(problem).StatusCode);
        Assert.Equal(0, await world.Database.GetCollection<AssetCheckOut>("asset_check_outs").CountDocumentsAsync(FilterDefinition<AssetCheckOut>.Empty));
        Assert.Equal(0, await world.Database.GetCollection<CustodyRecord>("custody_records").CountDocumentsAsync(FilterDefinition<CustodyRecord>.Empty));
    }
}
