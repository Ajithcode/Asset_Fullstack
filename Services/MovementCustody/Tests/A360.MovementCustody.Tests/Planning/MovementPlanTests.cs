using A360.MovementCustody.Api.Contracts;
using A360.MovementCustody.Api.Integration;
using A360.MovementCustody.Api.Planning;
using A360.MovementCustody.Api.Workflow;
using A360.MovementCustody.Domain.Entities;
using A360.MovementCustody.Integration.Administration;
using A360.MovementCustody.Integration.Assets;
using A360.MovementCustody.Integration.Availability;
using A360.MovementCustody.Integration.Planning;
using A360.MovementCustody.Integration.Verification;
using A360.MovementCustody.Repository.Repositories;
using A360.MovementCustody.Tests.Infrastructure;
using A360.Repository.Sequences;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Logging.Abstractions;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.MovementCustody.Tests.Planning;

[Collection(MongoCollection.Name)]
public sealed class MovementPlanTests(MongoFixture mongo)
{
    private static readonly DateTime Today = DateTime.UtcNow.Date;

    private sealed record World(
        IMongoDatabase Database, MovementPlanService Service, AssetMovementRepository Movements, RecordingEventLogger Events,
        string Crane, string Pump, string Truck, string Forklift, string RiversideId, string WarehouseId);

    private async Task<World> SetUpAsync()
    {
        var database = mongo.NewDatabase();
        var riverside = ObjectId.GenerateNewId();
        var warehouse = ObjectId.GenerateNewId();
        var blockB = ObjectId.GenerateNewId();
        var bay = ObjectId.GenerateNewId();
        var ground = ObjectId.GenerateNewId();
        BsonDocument SiteRef(ObjectId id, string name) => new() { { "id", id.ToString() }, { "name", name } };

        await database.GetCollection<BsonDocument>(MongoVerificationSourceReader.Sites).InsertManyAsync(
        [
            new BsonDocument { { "_id", riverside }, { "site_name", "Riverside Plant" }, { "code", "RSP" } },
            new BsonDocument { { "_id", warehouse }, { "site_name", "Central Warehouse" }, { "code", "CWH" } }
        ]);
        await database.GetCollection<BsonDocument>(MongoPlanningSourceReader.Buildings).InsertManyAsync(
        [
            new BsonDocument { { "_id", blockB }, { "name", "Block B" }, { "code", "RSP-B" }, { "site", SiteRef(riverside, "Riverside Plant") } },
            new BsonDocument { { "_id", bay }, { "name", "Bay 1" }, { "code", "CWH-B1" }, { "site", SiteRef(warehouse, "Central Warehouse") } }
        ]);
        await database.GetCollection<BsonDocument>(MongoPlanningSourceReader.Floors).InsertOneAsync(
            new BsonDocument { { "_id", ground }, { "name", "Ground" }, { "building_id", blockB.ToString() }, { "building_name", "Block B" }, { "site", SiteRef(riverside, "Riverside Plant") } });
        await database.GetCollection<BsonDocument>(MongoPlanningSourceReader.Zones).InsertManyAsync(
        [
            new BsonDocument { { "name", "Zone C" }, { "code", "RSP-C" }, { "building_id", blockB.ToString() }, { "building_name", "Block B" },
                { "floor_id", ground.ToString() }, { "floor_name", "Ground" }, { "site", SiteRef(riverside, "Riverside Plant") } },
            new BsonDocument { { "name", "Zone A" }, { "code", "CWH-A" }, { "building_id", bay.ToString() }, { "site", SiteRef(warehouse, "Central Warehouse") } }
        ]);
        await database.GetCollection<BsonDocument>(MongoVerificationSourceReader.Users).InsertManyAsync(
        [
            new BsonDocument { { "user_id", "USR-D1" }, { "name", "Ravi Kumar" }, { "username", "ravi" }, { "job_title", "Driver" }, { "status", "Active" } },
            new BsonDocument { { "user_id", "USR-C1" }, { "name", "Sanjay Patil" }, { "username", "sanjay" }, { "status", "Active" } },
            new BsonDocument { { "user_id", "USR-X" }, { "name", "Left Company" }, { "username", "left" }, { "status", "Suspended" } }
        ]);

        var crane = await Seed.AssetAsync(database, "AR000201", "Overhead Crane Hoist", siteId: riverside.ToString());
        var pump = await Seed.AssetAsync(database, "AR000202", "Hydraulic Pump", siteId: riverside.ToString());
        var truck = await Seed.AssetAsync(database, "AR000900", "Tata 1613 Truck", tag: "MH-12-AB-1234", category: "Vehicles & Material Handling");
        var forklift = await Seed.AssetAsync(database, "AR000901", "Forklift 3T", category: "Vehicles & Material Handling");

        foreach (var name in new[] { AvailabilityGuard.LockCollection, "asset_movements", MovementPlanRepository.CollectionName, "asset_check_outs", "asset_reservations" })
        {
            try { await database.CreateCollectionAsync(name); } catch (MongoCommandException) { }
        }

        var movements = new AssetMovementRepository(database);
        var plans = new MovementPlanRepository(database);
        await plans.CreateIndexesAsync();
        var transfers = new TemporaryTransferRepository(database);
        var catalog = new MongoAssetCatalog(database);
        var numbering = new NumberingService(database, new MongoSequenceGenerator(database));
        var guard = new AvailabilityGuard(mongo.Client, database,
            [new AssetLifecycleRule(catalog), new OpenMovementRule(movements), new TemporaryTransferRule(transfers)],
            new AvailabilityGuardSettings { RequireTransactions = true }, NullLogger<AvailabilityGuard>.Instance);
        var integration = new MovementCustodyIntegration(guard, new MongoPolicyProvider(database), new MongoMasterListProvider(database), catalog, numbering);
        var events = new RecordingEventLogger();
        var service = new MovementPlanService(plans, movements,
            new AssetHoldings(new AssetCheckOutRepository(database), new AssetReservationRepository(database), transfers),
            integration, new MovementApprovalSettings(), new MongoVerificationSourceReader(database), new MongoPlanningSourceReader(database),
            new MovementPlanningSettings(), new FakeCurrentUser(), events);

        return new World(database, service, movements, events, crane, pump, truck, forklift, riverside.ToString(), warehouse.ToString());
    }

    private static MovementPlanRequest Request(
        World world, List<string>? assets = null, string? vehicle = null, string? driver = "ravi", int startIn = 2, int days = 1,
        string type = "Site Relocation", string mode = "Truck", string? saveAs = null, string from = "Block B › Zone C",
        string to = "Central Warehouse › Bay 1 › Zone A") =>
        new("Zone C relocation to Central Warehouse", type, mode, "RSP", from, null, to,
            Today.AddDays(startIn), Today.AddDays(startIn + days), vehicle ?? world.Truck, driver, "Sanjay Patil, Riggers ×2", 68500m,
            assets ?? [world.Crane], "Crane needs a lowboy trailer", saveAs);

    private static int StatusOf(IResult result) => ((IStatusCodeHttpResult)result).StatusCode ?? 200;

    private static T ValueOf<T>(IResult result) => (T)((IValueHttpResult)result).Value!;

    private static IDictionary<string, string[]> ErrorsOf(IResult result) =>
        (result as ProblemHttpResult)?.ProblemDetails is HttpValidationProblemDetails details ? details.Errors : new Dictionary<string, string[]>();

    private static async Task<MovementPlanResponse> CreateAsync(World world, MovementPlanRequest request)
    {
        var result = await world.Service.CreateAsync(request, default);
        Assert.True(StatusOf(result) == 201, $"{StatusOf(result)}: {string.Join("; ", ErrorsOf(result).SelectMany(e => e.Value))}");
        return ValueOf<MovementPlanResponse>(result);
    }

    [Fact]
    public async Task Create_resolves_route_vehicle_driver_and_crew_in_their_modules()
    {
        var world = await SetUpAsync();

        var plan = await CreateAsync(world, Request(world));

        Assert.Equal($"MP-{DateTime.UtcNow.Year}-0001", plan.PlanNumber);
        Assert.Equal(MovementPlanStatus.Planned, plan.Status);
        Assert.Equal(world.RiversideId, plan.FromLocation.SiteId);
        Assert.Equal("Riverside Plant › Block B › Ground › Zone C", plan.FromLocation.LocationPath);
        Assert.Equal(world.WarehouseId, plan.ToLocation.SiteId);
        Assert.Equal("Bay 1", plan.ToLocation.BuildingName);
        Assert.Equal("Zone A", plan.ToLocation.ZoneName);
        Assert.Equal("Tata 1613 Truck", plan.Vehicle!.Name);
        Assert.Equal("MH-12-AB-1234", plan.Vehicle.Registration);
        Assert.Equal("USR-D1", plan.Driver!.UserId);
        Assert.Equal(2, plan.Crew.Count);
        Assert.Equal("USR-C1", plan.Crew[0].UserId);
        Assert.Equal(("Riggers", 2), (plan.Crew[1].Name, plan.Crew[1].Count));
        Assert.Equal(4, plan.CrewSize);
        Assert.Equal(68500m, plan.EstimatedCost);
        Assert.Equal("INR", plan.Currency);
        Assert.True(plan.ReadyToConvert);
        Assert.Contains(world.Events.Events, e => e.EntityType == MovementPlanService.EntityName && e.Action == "Planned");
    }

    [Fact]
    public async Task Create_rejects_what_the_source_modules_do_not_know()
    {
        var world = await SetUpAsync();

        Assert.Contains("FromLocation", ErrorsOf(await world.Service.CreateAsync(Request(world, from: "Block Z"), default)).Keys);
        Assert.Contains("ToLocation", ErrorsOf(await world.Service.CreateAsync(Request(world, to: "Nowhere Depot › Bay 1"), default)).Keys);
        Assert.Contains("ToLocation", ErrorsOf(await world.Service.CreateAsync(Request(world, to: "Central Warehouse › Zone C"), default)).Keys);
        Assert.Contains("ToSiteId", ErrorsOf(await world.Service.CreateAsync(Request(world, to: "Riverside Plant › Block B"), default)).Keys);
        Assert.Contains("ToSiteId", ErrorsOf(await world.Service.CreateAsync(Request(world, type: "Intra-Site Move"), default)).Keys);
        Assert.Contains("VehicleId", ErrorsOf(await world.Service.CreateAsync(Request(world, vehicle: world.Pump), default)).Keys);
        Assert.Contains("VehicleId", ErrorsOf(await world.Service.CreateAsync(Request(world, mode: "Courier"), default)).Keys);
        Assert.Contains("DriverId", ErrorsOf(await world.Service.CreateAsync(Request(world, driver: "left"), default)).Keys);
        Assert.Contains("DriverId", ErrorsOf(await world.Service.CreateAsync(Request(world, driver: "nobody"), default)).Keys);
        Assert.Contains("AssetIds", ErrorsOf(await world.Service.CreateAsync(Request(world, assets: ["AR999999"]), default)).Keys);
        Assert.Contains("AssetIds", ErrorsOf(await world.Service.CreateAsync(Request(world, assets: [world.Truck]), default)).Keys);
        Assert.Contains("PlannedStart", ErrorsOf(await world.Service.CreateAsync(Request(world, startIn: -4), default)).Keys);

        var invalid = await world.Service.CreateAsync(new MovementPlanRequest(null, "Teleport", "Rocket", null, null, null, null,
            Today.AddDays(5), Today.AddDays(1), EstimatedCost: -5), default);
        var errors = ErrorsOf(invalid);
        foreach (var field in new[] { "Title", "PlanType", "TransportMode", "PlannedEnd", "EstimatedCost", "FromLocation", "ToLocation" })
        {
            Assert.Contains(field, errors.Keys);
        }
    }

    [Fact]
    public async Task Planned_refuses_double_bookings_but_drafts_are_saved()
    {
        var world = await SetUpAsync();
        var first = await CreateAsync(world, Request(world, startIn: 2, days: 2));

        // Same truck, same driver, same asset on overlapping days.
        var clash = await world.Service.CreateAsync(Request(world, startIn: 3, days: 1), default);
        Assert.Equal(409, StatusOf(clash));

        var check = ValueOf<PlanConflictsResponse>(await world.Service.CheckAsync(Request(world, startIn: 3, days: 1), null, default));
        Assert.True(check.HasConflicts);
        Assert.Contains(check.Conflicts, c => c.Kind == "Asset" && c.Reference == first.PlanNumber);
        Assert.Contains(check.Conflicts, c => c.Kind == "Vehicle");
        Assert.Contains(check.Conflicts, c => c.Kind == "Driver");
        Assert.Contains(check.Conflicts, c => c.Kind == "Crew" && c.Subject == "Sanjay Patil");

        // A draft keeps the clash for later.
        var draft = await CreateAsync(world, Request(world, startIn: 3, days: 1, saveAs: "Draft"));
        Assert.Equal(MovementPlanStatus.Draft, draft.Status);
        Assert.Equal(409, StatusOf(await world.Service.UpdateAsync(draft.Id, Request(world, startIn: 3, days: 1), default)));

        // Other resources on the same days, or the same resources later, are fine.
        await CreateAsync(world, Request(world, [world.Pump], world.Forklift, driver: null, mode: "Forklift") with { Crew = null });
        await CreateAsync(world, Request(world, startIn: 10, days: 1));

        // An unusable asset is a conflict.
        await Seed.SetAssetStatusAsync(world.Database, world.Pump, "Disposed");
        var disposed = ValueOf<PlanConflictsResponse>(await world.Service.CheckAsync(Request(world, [world.Pump], startIn: 20), null, default));
        Assert.Contains(disposed.Conflicts, c => c.Kind == "Asset" && c.Message.Contains("Disposed"));
    }

    [Fact]
    public async Task Convert_creates_the_movement_request_and_the_plan_follows_it()
    {
        var world = await SetUpAsync();
        var noAssets = await CreateAsync(world, Request(world, assets: []));
        Assert.False(noAssets.ReadyToConvert);
        Assert.Contains("Plan", ErrorsOf(await world.Service.ConvertAsync(noAssets.Id, default)).Keys);

        var draft = await CreateAsync(world, Request(world, [world.Pump], startIn: 30, saveAs: "Draft"));
        Assert.Equal(409, StatusOf(await world.Service.ConvertAsync(draft.Id, default)));

        var plan = await CreateAsync(world, Request(world, [world.Crane, world.Pump], startIn: 5));
        var converted = ValueOf<MovementPlanResponse>(await world.Service.ConvertAsync(plan.Id, default));
        Assert.Equal(MovementPlanStatus.Converted, converted.Status);
        Assert.StartsWith($"MR-{DateTime.UtcNow.Year}-", converted.MovementNumber);
        Assert.Equal(AssetMovementStatus.Requested, converted.MovementStatus);

        var movement = (await world.Movements.GetByIdAsync(converted.MovementId!))!;
        Assert.Equal("Relocation", movement.MovementType);
        Assert.Equal(2, movement.Assets.Count);
        Assert.Equal(world.WarehouseId, movement.ToLocation.SiteId);
        Assert.Equal("Zone A", movement.ToLocation.ZoneName);
        Assert.Equal(plan.PlanNumber, movement.TrackingReference);
        Assert.Contains("Ravi Kumar", movement.Carrier);
        Assert.Contains("Riggers ×2", movement.Remarks);
        Assert.NotEmpty(movement.ApprovalSteps);

        // Converted plans cannot be edited or deleted; the open request holds the assets.
        Assert.Equal(409, StatusOf(await world.Service.UpdateAsync(plan.Id, Request(world, startIn: 5), default)));
        Assert.Equal(409, StatusOf(await world.Service.DeleteAsync(plan.Id, default)));
        var held = ValueOf<PlanConflictsResponse>(await world.Service.CheckAsync(Request(world, [world.Crane], world.Forklift, driver: null, mode: "Forklift", startIn: 40) with { Crew = null }, null, default));
        Assert.Contains(held.Conflicts, c => c.Reference == movement.MovementNumber);

        // Received on Asset Movement → Completed here.
        movement.Status = AssetMovementStatus.Received;
        movement.ReceivedAt = DateTime.UtcNow;
        await world.Movements.UpdateAsync(movement.Id, movement);
        var completed = ValueOf<MovementPlanResponse>(await world.Service.GetAsync(plan.Id, default));
        Assert.Equal(MovementPlanStatus.Completed, completed.Status);

        var summary = ValueOf<MovementPlanSummaryResponse>(await world.Service.SummaryAsync(null, null, default));
        Assert.Equal(1, summary.ConvertedToRequests);
        Assert.Equal(1, summary.Completed);
        Assert.Equal(2 * 68500m, summary.EstimatedCostActive); // the planned one and the draft
    }

    [Fact]
    public async Task Cancel_delete_calendar_and_lists()
    {
        var world = await SetUpAsync();
        var a = await CreateAsync(world, Request(world, startIn: 1));
        var b = await CreateAsync(world, Request(world, [world.Pump], world.Forklift, driver: null, mode: "Forklift", startIn: 15) with { Crew = null, Title = "Pump to warehouse" });

        var converted = ValueOf<MovementPlanResponse>(await world.Service.ConvertAsync(a.Id, default));
        Assert.Contains("Reason", ErrorsOf(await world.Service.CancelAsync(a.Id, new CancelPlanRequest(""), default)).Keys);
        var cancelled = ValueOf<MovementPlanResponse>(await world.Service.CancelAsync(a.Id, new CancelPlanRequest("Warehouse not ready"), default));
        Assert.Equal(MovementPlanStatus.Cancelled, cancelled.Status);
        Assert.Equal(AssetMovementStatus.Cancelled, (await world.Movements.GetByIdAsync(converted.MovementId!))!.Status);
        Assert.Equal(204, StatusOf(await world.Service.DeleteAsync(a.Id, default)));

        var calendar = ValueOf<List<PlanCalendarEvent>>(await world.Service.CalendarAsync(Today, Today.AddDays(31), null, null, default));
        Assert.Equal([b.PlanNumber], calendar.Select(item => item.PlanNumber));
        Assert.Equal("Forklift 3T", calendar[0].VehicleName);

        async Task<List<MovementPlanResponse>> ListAsync(MovementPlanFilter filter) =>
            ValueOf<List<MovementPlanResponse>>(await world.Service.ListAsync(filter, default));
        Assert.Single(await ListAsync(new("pump to", null, null, null, null, null, null)));
        Assert.Single(await ListAsync(new(null, "planned", "site relocation", world.WarehouseId, null, null, null)));
        Assert.Empty(await ListAsync(new(null, null, null, null, Today.AddDays(20), null, null)));

        var places = await new MongoPlanningSourceReader(world.Database).GetPlacesAsync(world.RiversideId, "RSP", null);
        Assert.Equal(["Block B", "Ground", "Zone C"], places.Select(place => place.Name).Order());
        var vehicles = await new MongoPlanningSourceReader(world.Database).GetVehiclesAsync(["vehicles & material handling"], "truck", null, 10);
        Assert.Equal(["AR000900"], vehicles.Select(vehicle => vehicle.Code));
    }
}
