using System.Net;
using System.Text.Json;
using A360.Maintenance.Api.Integration;
using A360.Maintenance.Domain.Entities;
using A360.Maintenance.Repository.Repositories;
using A360.MovementCustody.Api.Contracts;
using A360.MovementCustody.Api.Endpoints;
using A360.MovementCustody.Api.Integration;
using A360.MovementCustody.Domain.Entities;
using A360.MovementCustody.Integration;
using A360.MovementCustody.Integration.Assets;
using A360.MovementCustody.Integration.Availability;
using A360.MovementCustody.Integration.Maintenance;
using A360.MovementCustody.Repository.Repositories;
using A360.MovementCustody.Tests.Infrastructure;
using A360.Repository.Outbox;
using A360.Repository.Repositories;
using A360.Repository.Sequences;
using Microsoft.Extensions.Logging.Abstractions;
using MongoDB.Bson;
using MongoDB.Driver;
using MeterReadingEntity = A360.Maintenance.Domain.Entities.MeterReading;

namespace A360.MovementCustody.Tests.Maintenance;

[Collection(MongoCollection.Name)]
public sealed class MaintenanceIntegrationTests(MongoFixture mongo)
{
    private static readonly DateTime Now = DateTime.UtcNow;

    private static Task WorkOrderAsync(IMongoDatabase database, string assetTag, string number, string status,
        DateTime? plannedStart = null, DateTime? plannedEnd = null, DateTime? actualStart = null, DateTime? actualEnd = null) =>
        database.GetCollection<BsonDocument>("work_orders").InsertOneAsync(new BsonDocument
        {
            { "work_order_id", number }, { "asset_id", assetTag }, { "title", $"Service {assetTag}" }, { "status", status },
            { "planned_start_date", plannedStart is null ? BsonNull.Value : plannedStart.Value },
            { "planned_end_date", plannedEnd is null ? BsonNull.Value : plannedEnd.Value },
            { "actual_start_date", actualStart is null ? BsonNull.Value : actualStart.Value },
            { "actual_end_date", actualEnd is null ? BsonNull.Value : actualEnd.Value },
            { "is_deleted", false }
        });

    private static MaintenanceRule Rule(IMongoDatabase database, MaintenanceIntegrationSettings? settings = null) =>
        new(new MaintenanceWindowReader(database), new MongoAssetCatalog(database), settings ?? new MaintenanceIntegrationSettings());

    // ------------------------------------------------------------------ availability

    [Fact]
    public async Task An_asset_under_maintenance_cannot_be_checked_out_reserved_or_moved()
    {
        var database = mongo.NewDatabase();
        var asset = await Seed.AssetAsync(database, "AR000701", tag: "CNC-00701");
        // Maintenance names assets by tag.
        await WorkOrderAsync(database, "CNC-00701", "WO-2026-101", "In Progress", actualStart: Now.AddHours(-2));

        foreach (var operation in new[] { AvailabilityOperation.CheckOut, AvailabilityOperation.Reservation, AvailabilityOperation.Movement })
        {
            var blocks = await Rule(database).CheckAsync(new AvailabilityRequest(operation, [asset], Now, Now.AddHours(4),
                MovementTypeByAsset: new Dictionary<string, string> { [asset] = "Transfer" }), default);
            var block = Assert.Single(blocks);
            Assert.Equal(SourceModules.Maintenance, block.Source);
            Assert.Equal("WO-2026-101", block.Reference);
            Assert.Contains("under maintenance", block.Reason);
        }
    }

    [Fact]
    public async Task A_repair_movement_may_take_an_asset_under_maintenance_to_the_workshop()
    {
        var database = mongo.NewDatabase();
        var asset = await Seed.AssetAsync(database, "AR000702", tag: "CNC-00702");
        await WorkOrderAsync(database, "CNC-00702", "WO-2026-102", "In Progress", actualStart: Now.AddHours(-1));

        Assert.Empty(await Rule(database).CheckAsync(new AvailabilityRequest(AvailabilityOperation.Movement, [asset], Now, Now.AddHours(1),
            MovementTypeByAsset: new Dictionary<string, string> { [asset] = "Repair / Service" }), default));
    }

    [Fact]
    public async Task Planned_maintenance_blocks_check_outs_and_reservations_in_its_window_only()
    {
        var database = mongo.NewDatabase();
        var asset = await Seed.AssetAsync(database, "AR000703", tag: "CNC-00703");
        await WorkOrderAsync(database, "CNC-00703", "WO-2026-103", "Open", plannedStart: Now.AddDays(2), plannedEnd: Now.AddDays(2).AddHours(6));
        await WorkOrderAsync(database, "CNC-00703", "WO-2026-104", "Completed", actualStart: Now.AddDays(-3), actualEnd: Now.AddDays(-2));

        var overlapping = new AvailabilityRequest(AvailabilityOperation.Reservation, [asset], Now.AddDays(2).AddHours(-1), Now.AddDays(2).AddHours(1));
        var block = Assert.Single(await Rule(database).CheckAsync(overlapping, default));
        Assert.Equal("WO-2026-103", block.Reference);
        Assert.Contains("planned", block.Reason);

        Assert.Empty(await Rule(database).CheckAsync(overlapping with { FromUtc = Now, ToUtc = Now.AddDays(1) }, default));
        Assert.Empty(await Rule(database).CheckAsync(overlapping with { Operation = AvailabilityOperation.Movement }, default));
        Assert.Empty(await Rule(database, new MaintenanceIntegrationSettings { BlockPlannedMaintenance = false }).CheckAsync(overlapping, default));
    }

    [Fact]
    public async Task The_guard_blocks_a_check_out_of_an_asset_in_maintenance_and_writes_nothing()
    {
        var database = mongo.NewDatabase();
        try { await database.CreateCollectionAsync(AvailabilityGuard.LockCollection); } catch (MongoCommandException) { }
        var asset = await Seed.AssetAsync(database, "AR000704", tag: "CNC-00704");
        await database.GetCollection<BsonDocument>("downtime_records").InsertOneAsync(new BsonDocument
        {
            { "asset_id", "CNC-00704" }, { "downtime_start", Now.AddHours(-3) }, { "downtime_end", BsonNull.Value },
            { "reason_for_downtime", "Spindle failure" }, { "is_deleted", false }
        });
        var checkOuts = new AssetCheckOutRepository(database);
        var guard = new AvailabilityGuard(mongo.Client, database, [Rule(database)],
            new AvailabilityGuardSettings { RequireTransactions = true }, NullLogger<AvailabilityGuard>.Instance);

        var error = await Assert.ThrowsAsync<AvailabilityBlockedException>(() => guard.SaveAsync(
            new AvailabilityRequest(AvailabilityOperation.CheckOut, [asset], Now, Now.AddDays(1)),
            async token => await checkOuts.CreateAsync(new AssetCheckOut { AssetId = asset, TransactionNumber = "CO-9" }, token)));

        Assert.Contains("Spindle failure", Assert.Single(error.Blocks).Reason);
        Assert.Empty(await checkOuts.GetAllAsync());
    }

    // ------------------------------------------------------------------ check-in → Maintenance

    private async Task<(IMongoDatabase Database, AssetCheckOutRepository CheckOuts, CustodyRecordRepository Custody, MaintenanceHandoff Handoff, AssetCheckOut Open)>
        CheckedOutAsync(string code)
    {
        var database = mongo.NewDatabase();
        foreach (var name in new[] { MongoOutbox.CollectionName, "asset_check_outs", "custody_records" })
        {
            try { await database.CreateCollectionAsync(name); } catch (MongoCommandException) { }
        }

        var asset = await Seed.AssetAsync(database, code, tag: $"CNC-{code[2..]}");
        var checkOuts = new AssetCheckOutRepository(database);
        var open = await checkOuts.CreateAsync(new AssetCheckOut
        {
            AssetId = asset, AssetCode = code, AssetTag = $"CNC-{code[2..]}", AssetName = "Lathe", TransactionNumber = $"CO-{code}",
            Status = CheckOutStatus.CheckedOut, CheckedOutAt = Now.AddDays(-1), ExpectedReturnAt = Now.AddDays(1),
            CheckedOutTo = new Custodian { CustodianType = "Employee", CustodianName = "Ravi" }
        });
        var handoff = new MaintenanceHandoff(mongo.Client, new MongoOutbox(database, "MovementCustody"), new MaintenanceIntegrationSettings());
        return (database, checkOuts, new CustodyRecordRepository(database), handoff, open);
    }

    private static Task<List<OutboxMessage>> OutboxAsync(IMongoDatabase database) =>
        database.GetCollection<OutboxMessage>(MongoOutbox.CollectionName).Find(FilterDefinition<OutboxMessage>.Empty).SortBy(m => m.Type).ToListAsync();

    [Fact]
    public async Task A_damaged_return_sends_one_work_order_and_the_meter_readings_to_maintenance()
    {
        var (database, checkOuts, custody, handoff, open) = await CheckedOutAsync("AR000705");

        await CheckOutEndpoints.CompleteCheckInAsync(open, Now, "Ravi", "Damaged", null, "Chuck cracked",
            checkOuts, custody, new FakeCurrentUser(), new RecordingEventLogger(), default,
            [new MeterReadingInput(null, "Running Hours", 1250.5, "h"), new MeterReadingInput("someone-else", "Odometer", 9, "km")], handoff);

        Assert.Equal(CheckOutStatus.CheckedIn, (await checkOuts.GetByIdAsync(open.Id))!.Status);
        var messages = await OutboxAsync(database);
        Assert.Equal([MaintenanceHandoff.MeterReadingMessage, MaintenanceHandoff.WorkOrderMessage], messages.Select(m => m.Type));

        var order = messages[1].PayloadAs<MaintenanceWorkOrderMessage>();
        Assert.Equal("CNC-000705", order.AssetId);
        Assert.Equal("Corrective", order.WorkType);
        Assert.Equal("CO-AR000705", order.SourceReference);
        Assert.Equal($"mc-check-in:{open.Id}", order.IdempotencyKey);
        Assert.Contains("Chuck cracked", order.Description);

        var meter = messages[0].PayloadAs<MaintenanceMeterReadingMessage>();
        Assert.Equal(("Running Hours", 1250.5, "CO-AR000705:Running Hours"), (meter.Meter, meter.Value, meter.SourceReference));

        // Queued again (a retried request): still one of each.
        await handoff.AfterCheckInAsync(open, [new MeterReadingInput(null, "Running Hours", 1250.5, "h")], "x", default);
        Assert.Equal(2, (await OutboxAsync(database)).Count);
    }

    [Fact]
    public async Task A_return_in_good_condition_opens_no_work_order()
    {
        var (database, checkOuts, custody, handoff, open) = await CheckedOutAsync("AR000706");

        await CheckOutEndpoints.CompleteCheckInAsync(open, Now, null, "Good", null, null,
            checkOuts, custody, new FakeCurrentUser(), new RecordingEventLogger(), default, null, handoff);

        Assert.Empty(await OutboxAsync(database));
        Assert.Equal(CheckOutStatus.CheckedIn, (await checkOuts.GetByIdAsync(open.Id))!.Status);
    }

    [Fact]
    public void Meter_readings_are_validated()
    {
        var errors = new Dictionary<string, string[]>();
        A360.MovementCustody.Api.Validation.MovementCustodyValidationExtensions.ValidateMeterReadings(
            [new MeterReadingInput(null, "", -1, null), new MeterReadingInput(null, "Hours", 1, null)], 2, errors);
        var problems = errors["MeterReadings"];
        Assert.Contains(problems, p => p.Contains("meter name"));
        Assert.Contains(problems, p => p.Contains("zero or more"));
        Assert.Contains(problems, p => p.Contains("which asset"));
    }

    private sealed class CapturingHandler(HttpStatusCode status) : HttpMessageHandler
    {
        public List<(string Path, string Body, string? Key)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add((request.RequestUri!.AbsolutePath, await request.Content!.ReadAsStringAsync(cancellationToken),
                request.Headers.TryGetValues("Idempotency-Key", out var keys) ? keys.Single() : null));
            return new HttpResponseMessage(status);
        }
    }

    private sealed class Clients(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, false) { BaseAddress = new Uri("http://maintenance/") };
    }

    [Fact]
    public async Task The_outbox_delivers_to_maintenance_and_retries_when_it_is_unavailable()
    {
        var (database, checkOuts, custody, handoff, open) = await CheckedOutAsync("AR000707");
        await CheckOutEndpoints.CompleteCheckInAsync(open, Now, null, "Damaged", null, null,
            checkOuts, custody, new FakeCurrentUser(), new RecordingEventLogger(), default, null, handoff);

        var down = new CapturingHandler(HttpStatusCode.ServiceUnavailable);
        var dispatcher = new OutboxDispatcher(database,
            [new MaintenanceOutboxHandler(new Clients(down), MaintenanceHandoff.WorkOrderMessage)],
            new OutboxSettings(), NullLogger<OutboxDispatcher>.Instance);
        Assert.Equal(1, (await dispatcher.RunOnceAsync(default)).Retrying);

        await database.GetCollection<OutboxMessage>(MongoOutbox.CollectionName).UpdateManyAsync(
            FilterDefinition<OutboxMessage>.Empty, Builders<OutboxMessage>.Update.Set(m => m.NextAttemptAt, DateTime.UtcNow.AddMinutes(-1)));
        var up = new CapturingHandler(HttpStatusCode.Created);
        dispatcher = new OutboxDispatcher(database,
            [new MaintenanceOutboxHandler(new Clients(up), MaintenanceHandoff.WorkOrderMessage)],
            new OutboxSettings(), NullLogger<OutboxDispatcher>.Instance);
        Assert.Equal(1, (await dispatcher.RunOnceAsync(default)).Delivered);

        var (path, body, key) = Assert.Single(up.Requests);
        Assert.Equal("/api/work-orders", path);
        Assert.Equal($"mc-check-in:{open.Id}", key);
        using var json = JsonDocument.Parse(body);
        Assert.Equal($"mc-check-in:{open.Id}", json.RootElement.GetProperty("idempotencyKey").GetString());
        Assert.Equal("Movement & Custody", json.RootElement.GetProperty("source").GetString());
    }

    // ------------------------------------------------------------------ Maintenance service side

    [Fact]
    public async Task Maintenance_keeps_one_work_order_per_idempotency_key_and_numbers_after_existing_ones()
    {
        var database = mongo.NewDatabase();
        var workOrders = new WorkOrderRepository(database);
        await workOrders.CreateIndexesAsync();
        var year = DateTime.UtcNow.Year;
        await WorkOrderAsync(database, "CNC-1", $"WO-{year}-007", "Open");

        var numbers = new WorkOrderNumbers(database, new NumberingService(database, new MongoSequenceGenerator(database)));
        Assert.Equal($"WO-{year}-008", await numbers.NextAsync(null, DateTime.UtcNow, default));
        Assert.Equal($"WO-{year}-009", await numbers.NextAsync(null, DateTime.UtcNow, default));

        await workOrders.CreateAsync(new A360.Maintenance.Domain.Entities.WorkOrder
        {
            WorkOrderId = $"WO-{year}-010", AssetId = "CNC-1", AssetName = "Lathe", WorkType = "Corrective", Title = "x", Priority = "High",
            IdempotencyKey = "mc-check-in:1"
        });
        await Assert.ThrowsAsync<MongoWriteException>(() => workOrders.CreateAsync(new A360.Maintenance.Domain.Entities.WorkOrder
        {
            WorkOrderId = $"WO-{year}-011", AssetId = "CNC-1", AssetName = "Lathe", WorkType = "Corrective", Title = "x", Priority = "High",
            IdempotencyKey = "mc-check-in:1"
        }));
        Assert.Equal($"WO-{year}-010", (await workOrders.GetByIdempotencyKeyAsync("mc-check-in:1"))!.WorkOrderId);
    }

    [Fact]
    public async Task Maintenance_stores_a_resent_meter_reading_once()
    {
        var database = mongo.NewDatabase();
        var meters = new MeterReadingRepository(database);
        await meters.CreateIndexesAsync();
        MeterReadingEntity Reading(double value, string? reference) => new()
        {
            AssetId = "CNC-1", Meter = "Running Hours", Value = value, ReadAt = Now, Source = "Movement & Custody", SourceReference = reference
        };

        Assert.True((await meters.AddAsync(Reading(10, "CO-1:Running Hours"))).Created);
        var again = await meters.AddAsync(Reading(10, "CO-1:Running Hours"));
        Assert.False(again.Created);
        Assert.True((await meters.AddAsync(Reading(12, null))).Created); // manual readings have no reference

        var latest = Assert.Single(await meters.GetLatestAsync(["CNC-1"]));
        Assert.Equal(2, (await meters.GetForAssetAsync("CNC-1", null)).Count);
        Assert.Contains(latest.Value, new[] { 10d, 12d });
    }
}
