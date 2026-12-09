using A360.MovementCustody.Api.Integration;
using A360.MovementCustody.Api.Location;
using A360.MovementCustody.Domain.Entities;
using A360.MovementCustody.Integration.Assets;
using A360.MovementCustody.Integration.Tracking;
using A360.MovementCustody.Repository.Repositories;
using A360.MovementCustody.Tests.Infrastructure;
using A360.MovementCustody.Tests.SharedServices;
using A360.Repository.Sequences;
using Microsoft.Extensions.Logging.Abstractions;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.MovementCustody.Tests.Tracking;

[Collection(MongoCollection.Name)]
public sealed class TrackingIntegrationTests(MongoFixture mongo)
{
    private static readonly DateTime T0 = new(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);

    private sealed class World
    {
        public required IMongoDatabase Database { get; init; }
        public required AssetCurrentLocationRepository Locations { get; init; }
        public required MovementCustodyExceptionRepository Exceptions { get; init; }
        public required AssetMovementRepository Movements { get; init; }
        public required AssetCheckOutRepository CheckOuts { get; init; }
        public required TrackingMonitor Monitor { get; init; }
        public required CurrentLocationUpdater Updater { get; init; }
        public required RecordingEventLogger Events { get; init; }
        public required ManualClock Clock { get; init; }
    }

    private async Task<World> WorldAsync(params string[] exitGates)
    {
        var database = mongo.NewDatabase();
        var locations = new AssetCurrentLocationRepository(database);
        var exceptions = new MovementCustodyExceptionRepository(database);
        await exceptions.CreateIndexesAsync();
        var movements = new AssetMovementRepository(database);
        var checkOuts = new AssetCheckOutRepository(database);
        var settings = new TrackingSettings { ExitGates = [.. exitGates] };
        var events = new RecordingEventLogger();
        var clock = new ManualClock(new DateTimeOffset(T0.AddHours(1)));
        var monitor = new TrackingMonitor(database, exceptions, movements, checkOuts, new MongoGeofenceAlertFeed(database),
            new MongoAssetCatalog(database), new NumberingService(database, new MongoSequenceGenerator(database)), events, settings, clock);
        var updater = new CurrentLocationUpdater(new TrackedLocationReader(database), new RegisteredAssetReader(database), locations,
            new CurrentLocationSettings(), NullLogger<CurrentLocationUpdater>.Instance, monitor);
        return new World
        {
            Database = database, Locations = locations, Exceptions = exceptions, Movements = movements, CheckOuts = checkOuts,
            Monitor = monitor, Updater = updater, Events = events, Clock = clock
        };
    }

    private static Task TagAsync(IMongoDatabase database, string tagId, string mac, string assetCode) =>
        database.GetCollection<BsonDocument>("TrackingTag").InsertOneAsync(new BsonDocument
        {
            { "tag_id", tagId }, { "value", mac }, { "technology", "BLE" }, { "asset_registration_id", assetCode }, { "is_deleted", false }
        });

    private static Task ReadingAsync(IMongoDatabase database, string mac, string gateway, DateTime at,
        double? lat = null, double? lng = null, string status = "online", double battery = 80) =>
        database.GetCollection<BsonDocument>("NetworkTimeSeries").InsertOneAsync(new BsonDocument
        {
            { "meta", new BsonDocument { { "tagid", mac }, { "gatewayid", gateway } } },
            { "timestamp", at }, { "status", status }, { "battery", battery }, { "rssi", -60 },
            { "latitude", lat is null ? BsonNull.Value : lat.Value }, { "longitude", lng is null ? BsonNull.Value : lng.Value }
        });

    // ------------------------------------------------------------------ observed location

    [Fact]
    public async Task A_late_location_event_does_not_overwrite_a_newer_one_and_a_duplicate_changes_nothing()
    {
        var world = await WorldAsync();
        var asset = await Seed.AssetAsync(world.Database, "AR000601");
        await TagAsync(world.Database, "BLE-1", "c30000000001", "AR000601");

        await ReadingAsync(world.Database, "c30000000001", "gw-dock", T0.AddMinutes(10));
        Assert.Equal(1, await world.Updater.ApplyAsync(T0, T0.AddMinutes(30), default));

        // An older reading (gw-store at minute 5) arrives late, in a later window.
        await ReadingAsync(world.Database, "c30000000001", "gw-store", T0.AddMinutes(5));
        Assert.Equal(0, await world.Updater.ApplyAsync(T0, T0.AddMinutes(30), default));

        // The same newest reading again (duplicate) is ignored too.
        Assert.False(await world.Locations.TryApplyObservationAsync(new AssetCurrentLocation
        {
            AssetId = asset, GatewayId = "gw-duplicate", LastSeenAt = T0.AddMinutes(10)
        }));

        var stored = (await world.Locations.GetAsync(asset))!;
        Assert.Equal("gw-dock", stored.GatewayId);
        Assert.Equal(T0.AddMinutes(10), stored.LastSeenAt);
    }

    [Fact]
    public async Task Device_readings_never_change_verified_location_custody_or_movements()
    {
        var world = await WorldAsync();
        var asset = await Seed.AssetAsync(world.Database, "AR000602");
        await TagAsync(world.Database, "BLE-2", "c30000000002", "AR000602");

        // A person verified the location; the asset is in someone's custody and in an approved movement.
        await world.Locations.SetVerificationAsync(asset, new AssetCurrentLocation
        {
            AssetId = asset, VerifiedLocation = "Store 2", VerificationMethod = "Manual", VerifiedBy = "asha", VerifiedAt = T0
        }, null);
        var custody = new CustodyRecordRepository(world.Database);
        await custody.CreateAsync(new CustodyRecord
        {
            AssetId = asset, CustodyNumber = "CUS-000001", Status = CustodyStatus.CheckedOut,
            Custodian = new Custodian { CustodianType = "Employee", CustodianName = "Asha" }, CheckedOutAt = T0
        });
        var movement = await world.Movements.CreateAsync(new AssetMovement
        {
            MovementNumber = "MR-1", Status = AssetMovementStatus.Approved, Assets = [new MovementAsset { AssetId = asset }],
            ToLocation = new MovementLocation { SiteName = "Plant B" }
        });

        await ReadingAsync(world.Database, "c30000000002", "gw-yard", T0.AddMinutes(20));
        await world.Updater.ApplyAsync(T0, T0.AddMinutes(30), default);

        var location = (await world.Locations.GetAsync(asset))!;
        Assert.Equal("gw-yard", location.GatewayId);
        Assert.Equal("Store 2", location.VerifiedLocation);
        Assert.Equal("asha", location.VerifiedBy);

        var stillCustody = Assert.Single(await custody.GetAllAsync());
        Assert.Equal(CustodyStatus.CheckedOut, stillCustody.Status);
        Assert.Equal("Asha", stillCustody.Custodian.CustodianName);
        var stillMovement = (await world.Movements.GetByIdAsync(movement.Id))!;
        Assert.Equal(AssetMovementStatus.Approved, stillMovement.Status);
        Assert.Equal("Plant B", stillMovement.ToLocation!.SiteName);

        // And a later verification keeps the tracked fields.
        await world.Locations.SetVerificationAsync(asset, null, null);
        Assert.Equal("gw-yard", (await world.Locations.GetAsync(asset))!.GatewayId);
    }

    [Fact]
    public async Task Gps_fixes_give_position_and_speed_and_the_device_health_is_reported()
    {
        var world = await WorldAsync();
        var asset = await Seed.AssetAsync(world.Database, "AR000603");
        await TagAsync(world.Database, "GPS-3", "c30000000003", "AR000603");

        await ReadingAsync(world.Database, "c30000000003", "gw-truck", T0, 12.9716, 77.5946);
        await world.Updater.ApplyAsync(T0, T0.AddMinutes(1), default);
        // 30 minutes later, about 20 km north.
        await ReadingAsync(world.Database, "c30000000003", "gw-truck", T0.AddMinutes(30), 13.1515, 77.5946, battery: 15);
        await world.Updater.ApplyAsync(T0.AddMinutes(1), T0.AddMinutes(31), default);

        var location = (await world.Locations.GetAsync(asset))!;
        Assert.Equal(13.1515, location.Latitude);
        Assert.InRange(location.SpeedKmh!.Value, 38, 42);
        Assert.Equal(T0.AddMinutes(30), location.FixAt);

        var settings = new TrackingSettings();
        Assert.Equal(DeviceConnectivity.Online, DeviceConnectivity.Of(location.LastSeenAt, location.DeviceStatus, T0.AddMinutes(31), settings));
        Assert.Equal(DeviceConnectivity.Idle, DeviceConnectivity.Of(location.LastSeenAt, location.DeviceStatus, T0.AddMinutes(38), settings));
        Assert.Equal(DeviceConnectivity.Offline, DeviceConnectivity.Of(location.LastSeenAt, location.DeviceStatus, T0.AddHours(2), settings));
        Assert.Equal(DeviceConnectivity.Offline, DeviceConnectivity.Of(location.LastSeenAt, "offline", T0.AddMinutes(31), settings));
        Assert.Equal(BatteryState.Low, BatteryState.Of(location.Battery, settings));
    }

    [Fact]
    public async Task Eta_is_worked_out_from_the_last_fix_and_speed_to_the_destination_building()
    {
        var world = await WorldAsync();
        var asset = await Seed.AssetAsync(world.Database, "AR000604");
        var building = ObjectId.GenerateNewId();
        await world.Database.GetCollection<BsonDocument>("master_buildings").InsertOneAsync(new BsonDocument
        {
            { "_id", building }, { "name", "Plant B" }, { "latitude", 13.1515 }, { "longitude", 77.5946 }
        });
        await world.Locations.TryApplyObservationAsync(new AssetCurrentLocation
        {
            AssetId = asset, LastSeenAt = T0, Latitude = 12.9716, Longitude = 77.5946, FixAt = T0, SpeedKmh = 40, DeviceStatus = "online"
        });
        var movement = new AssetMovement
        {
            Id = ObjectId.GenerateNewId().ToString(), MovementNumber = "MR-9", Status = AssetMovementStatus.InTransit,
            Assets = [new MovementAsset { AssetId = asset }],
            ToLocation = new MovementLocation { BuildingId = building.ToString(), BuildingName = "Plant B" }
        };

        var tracking = await new MovementTracking(world.Locations, new MongoSiteCoordinates(world.Database), new TrackingSettings())
            .GetAsync(movement, T0.AddMinutes(1), default);

        var row = Assert.Single(tracking.Assets);
        Assert.InRange(row.DistanceKm!.Value, 19.5, 20.5);
        Assert.InRange((tracking.Eta!.Value - T0).TotalMinutes, 29, 31);

        // Not in transit: no ETA.
        movement.Status = AssetMovementStatus.Approved;
        Assert.Null((await new MovementTracking(world.Locations, new MongoSiteCoordinates(world.Database), new TrackingSettings())
            .GetAsync(movement, T0, default)).Eta);
    }

    // ------------------------------------------------------------------ exit gates

    [Fact]
    public async Task Reading_at_an_exit_gate_without_a_movement_or_check_out_raises_one_exception()
    {
        var world = await WorldAsync("GW-GATE-1");
        var asset = await Seed.AssetAsync(world.Database, "AR000605");
        await TagAsync(world.Database, "BLE-5", "c30000000005", "AR000605");

        await ReadingAsync(world.Database, "c30000000005", "gw-gate-1", T0.AddMinutes(1));
        await world.Updater.ApplyAsync(T0, T0.AddMinutes(2), default);
        await ReadingAsync(world.Database, "c30000000005", "gw-gate-1", T0.AddMinutes(3));
        await world.Updater.ApplyAsync(T0.AddMinutes(2), T0.AddMinutes(4), default);

        var exception = Assert.Single(await world.Exceptions.SearchAsync(new MovementCustodyExceptionFilter(null, null, asset, null)));
        Assert.Equal(MovementCustodyExceptionType.UnauthorizedExit, exception.ExceptionType);
        Assert.Equal(MovementCustodyExceptionStatus.Open, exception.Status);
        Assert.Equal(2, exception.Occurrences);
        Assert.Equal("EXC-000001", exception.ExceptionNumber);
        Assert.Single(world.Events.Events, e => e.By == TrackingMonitor.Actor);
    }

    [Theory]
    [InlineData(AssetMovementStatus.Approved)]
    [InlineData(AssetMovementStatus.InTransit)]
    public async Task An_approved_or_in_transit_movement_lets_the_asset_pass_the_gate(string status)
    {
        var world = await WorldAsync("gw-gate-1");
        var asset = await Seed.AssetAsync(world.Database, "AR000606");
        await world.Movements.CreateAsync(new AssetMovement
        {
            MovementNumber = "MR-2", Status = status, Assets = [new MovementAsset { AssetId = asset }]
        });

        Assert.False(await world.Monitor.CheckGatePassageAsync(asset, "AR000606", null, null, "gw-gate-1", T0, null, default));
    }

    [Fact]
    public async Task An_open_check_out_lets_the_asset_pass_but_a_requested_movement_does_not()
    {
        var world = await WorldAsync("gw-gate-1");
        var checkedOut = await Seed.AssetAsync(world.Database, "AR000607");
        var requested = await Seed.AssetAsync(world.Database, "AR000608");
        await world.CheckOuts.CreateAsync(new AssetCheckOut { AssetId = checkedOut, TransactionNumber = "CO-1", Status = CheckOutStatus.CheckedOut });
        await world.Movements.CreateAsync(new AssetMovement
        {
            MovementNumber = "MR-3", Status = AssetMovementStatus.Requested, Assets = [new MovementAsset { AssetId = requested }]
        });

        Assert.False(await world.Monitor.CheckGatePassageAsync(checkedOut, "AR000607", null, null, "gw-gate-1", T0, null, default));
        Assert.True(await world.Monitor.CheckGatePassageAsync(requested, "AR000608", null, null, "gw-gate-1", T0, null, default));
    }

    // ------------------------------------------------------------------ geofence alerts

    private static Task AlertAsync(IMongoDatabase database, string id, string type, string assetCode, DateTime at) =>
        database.GetCollection<BsonDocument>(MongoGeofenceAlertFeed.CollectionName).InsertOneAsync(new BsonDocument
        {
            { "alert_id", id }, { "event_type", type }, { "asset_registration_id", assetCode }, { "raised_at", at },
            { "geofence_name", "Clean Room" }, { "severity", "High" }, { "message", $"{type} for {assetCode}" }
        });

    [Fact]
    public async Task Geofence_alerts_become_exceptions_once_and_an_authorised_exit_is_skipped()
    {
        var world = await WorldAsync();
        var drill = await Seed.AssetAsync(world.Database, "AR000609");
        var moving = await Seed.AssetAsync(world.Database, "AR000610");
        await world.Movements.CreateAsync(new AssetMovement
        {
            MovementNumber = "MR-4", Status = AssetMovementStatus.InTransit, Assets = [new MovementAsset { AssetId = moving }]
        });
        await AlertAsync(world.Database, "AL000001", "Unauthorized Entry", "AR000609", T0.AddMinutes(5));
        await AlertAsync(world.Database, "AL000002", "Geofence Exit", "AR000610", T0.AddMinutes(6));
        await AlertAsync(world.Database, "AL000003", "Location Lost", "AR000609", T0.AddMinutes(7));
        await AlertAsync(world.Database, "AL000004", "Dwell Exceeded", "AR000609", T0.AddMinutes(8));

        Assert.Equal(2, await world.Monitor.SyncGeofenceAlertsAsync(default));

        var raised = await world.Exceptions.SearchAsync(new MovementCustodyExceptionFilter(null, null, null, null));
        Assert.Equal(
            [MovementCustodyExceptionType.GeofenceBreach, MovementCustodyExceptionType.LocationLost],
            raised.Select(e => e.ExceptionType).Order());
        Assert.All(raised, e => Assert.Equal(drill, e.AssetId));
        Assert.All(raised, e => Assert.Equal(MovementCustodyExceptionSeverity.High, e.Severity));

        // Resolved, then read again (the next run overlaps): the same alert does not reopen it.
        var first = raised[0];
        first.Status = MovementCustodyExceptionStatus.Resolved;
        first.Active = false;
        await world.Exceptions.UpdateAsync(first.Id, first);
        world.Clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(0, await world.Monitor.SyncGeofenceAlertsAsync(default));
    }
}
