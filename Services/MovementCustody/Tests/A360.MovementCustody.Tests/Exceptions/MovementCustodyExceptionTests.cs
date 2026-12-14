using A360.MovementCustody.Api.Contracts;
using A360.MovementCustody.Api.Exceptions;
using A360.MovementCustody.Domain.Entities;
using A360.MovementCustody.Integration.Assets;
using A360.MovementCustody.Integration.Compliance;
using A360.MovementCustody.Integration.Maintenance;
using A360.MovementCustody.Integration.Transfers;
using A360.MovementCustody.Integration.Verification;
using A360.MovementCustody.Repository.Repositories;
using A360.MovementCustody.Tests.Infrastructure;
using A360.Repository.Sequences;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.MovementCustody.Tests.Exceptions;

internal sealed class FakeMaintenance(params MaintenanceWindow[] windows) : IMaintenanceWindowReader
{
    public List<MaintenanceWindow> Windows { get; } = [.. windows];

    public Task<IReadOnlyList<MaintenanceWindow>> GetAsync(
        IReadOnlyCollection<string>? assetReferences, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<MaintenanceWindow>>(Windows.Where(window => window.Start <= toUtc && window.End >= fromUtc).ToList());
}

[Collection(MongoCollection.Name)]
public sealed class MovementCustodyExceptionTests(MongoFixture mongo)
{
    private sealed record World(
        IMongoDatabase Database, MovementCustodyExceptionService Service, ExceptionScanner Scanner, MovementCustodyExceptionRepository Exceptions,
        AssetCheckOutRepository CheckOuts, string Forklift, string Camera, string Pump, string SiteId);

    private async Task<World> SetUpAsync()
    {
        var database = mongo.NewDatabase();
        var now = DateTime.UtcNow;
        var site = ObjectId.GenerateNewId();
        await database.GetCollection<BsonDocument>(MongoVerificationSourceReader.Sites).InsertOneAsync(
            new BsonDocument { { "_id", site }, { "site_name", "Riverside Plant" }, { "code", "RSP" } });
        await database.GetCollection<BsonDocument>(MongoVerificationSourceReader.Users).InsertManyAsync(
        [
            new BsonDocument { { "user_id", "USR-1" }, { "name", "Neha Kulkarni" }, { "username", "neha" }, { "status", "Active" } },
            new BsonDocument { { "user_id", "USR-2" }, { "name", "Aarav Mehta" }, { "username", "aarav" }, { "status", "Suspended" } },
            new BsonDocument { { "user_id", "USR-3" }, { "name", "Rohan Desai" }, { "username", "rohan" }, { "status", "Active" }, { "department", "Security" } }
        ]);

        var s = site.ToString();
        var forklift = await Seed.AssetAsync(database, "AST-0012", "Electric Forklift 2 Ton", siteId: s);
        var camera = await Seed.AssetAsync(database, "AST-0028", "CCTV Camera - Dome", siteId: s);
        var laptop = await Seed.AssetAsync(database, "AST-0049", "Business Laptop", siteId: s);
        var trolley = await Seed.AssetAsync(database, "AST-0017", "Platform Trolley", siteId: s);
        var pump = await Seed.AssetAsync(database, "AST-0046", "Fire Pump", siteId: s);
        var drill = await Seed.AssetAsync(database, "AST-0044", "Drill", siteId: s);

        Custodian Person(string id, string name) => new() { CustodianType = "Employee", CustodianId = id, CustodianName = name };
        var checkOuts = new AssetCheckOutRepository(database);
        await checkOuts.CreateAsync(new AssetCheckOut
        {
            TransactionNumber = "CO-2026-0455", AssetId = forklift, AssetCode = "AST-0012", CheckedOutTo = Person("USR-1", "Neha Kulkarni"), Purpose = "Loading",
            CheckedOutAt = now.AddDays(-4), ExpectedReturnAt = now.AddDays(-2), Status = CheckOutStatus.CheckedOut
        });
        await checkOuts.CreateAsync(new AssetCheckOut
        {
            TransactionNumber = "CO-2026-0456", AssetId = pump, AssetCode = "AST-0046", CheckedOutTo = Person("USR-1", "Neha Kulkarni"), Purpose = "Drill",
            CheckedOutAt = now.AddDays(-3), ExpectedReturnAt = now.AddDays(-1), CheckedInAt = now.AddDays(-1), ConditionIn = "Damaged - cracked housing",
            Status = CheckOutStatus.CheckedIn
        });
        await checkOuts.CreateAsync(new AssetCheckOut
        {
            TransactionNumber = "CO-2026-0457", AssetId = drill, AssetCode = "AST-0044", CheckedOutTo = Person("USR-1", "Neha Kulkarni"), Purpose = "Fit-out",
            CheckedOutAt = now.AddHours(-5), ExpectedReturnAt = now.AddDays(1), Status = CheckOutStatus.CheckedOut
        });

        var custody = new CustodyRecordRepository(database);
        await custody.CreateAsync(new CustodyRecord
        {
            CustodyNumber = "CUS-1", AssetId = camera, AssetTag = "AST-0028", Custodian = Person("USR-2", "Aarav Mehta"), CheckedOutAt = now.AddDays(-10),
            Acknowledged = true, AcknowledgedAt = now.AddDays(-10), Status = CustodyStatus.CheckedOut
        });
        await custody.CreateAsync(new CustodyRecord
        {
            CustodyNumber = "CUS-2", AssetId = laptop, AssetTag = "AST-0049", Custodian = Person("USR-1", "Neha Kulkarni"), CheckedOutAt = now.AddHours(-30),
            Status = CustodyStatus.CheckedOut
        });

        var movements = new AssetMovementRepository(database);
        await movements.CreateAsync(new AssetMovement
        {
            MovementNumber = "MR-2026-0101", MovementType = "Transfer", Status = AssetMovementStatus.InTransit, DispatchedAt = now.AddDays(-5), RequiredBy = now.AddDays(-1),
            Assets = [new MovementAsset { AssetId = trolley, AssetTag = "AST-0017", AssetName = "Platform Trolley" }],
            ToLocation = new MovementLocation { SiteName = "Central Warehouse", LocationPath = "Central Warehouse › Store" }
        });

        var reservations = new AssetReservationRepository(database);
        await reservations.CreateAsync(new AssetReservation
        {
            ReservationNumber = "RV-2026-0145", Status = ReservationStatus.Booked, StartAt = now.AddHours(-1), EndAt = now.AddHours(5),
            Items = [new ReservationItem { AssetId = drill, AssetCode = "AST-0044", AssetName = "Drill" }]
        });

        var exceptions = new MovementCustodyExceptionRepository(database);
        await exceptions.CreateIndexesAsync();
        var catalog = new MongoAssetCatalog(database);
        var places = new MongoVerificationSourceReader(database);
        var numbering = new NumberingService(database, new MongoSequenceGenerator(database));
        var settings = new MovementCustodyExceptionSettings();
        var scanner = new ExceptionScanner(exceptions, checkOuts, custody, new TemporaryTransferRepository(database), movements, reservations,
            new AssetCurrentLocationRepository(database), catalog, new MongoComplianceSourceReader(database), new MongoTransferSourceReader(database),
            places, new FakeMaintenance(new MaintenanceWindow(forklift, "Work Order", "WO-2026-103", "Brake overhaul", now.AddHours(-1), now.AddHours(6), true)),
            numbering, settings, new RecordingEventLogger());
        var service = new MovementCustodyExceptionService(exceptions, catalog, custody, places, database, numbering, scanner, settings,
            new FakeCurrentUser(), new RecordingEventLogger());
        return new World(database, service, scanner, exceptions, checkOuts, forklift, camera, pump, s);
    }

    private static int StatusOf(IResult result) => ((IStatusCodeHttpResult)result).StatusCode ?? 200;

    private static T ValueOf<T>(IResult result) => (T)((IValueHttpResult)result).Value!;

    private static IDictionary<string, string[]> ErrorsOf(IResult result) =>
        (result as ProblemHttpResult)?.ProblemDetails is HttpValidationProblemDetails details ? details.Errors : new Dictionary<string, string[]>();

    private static async Task<ExceptionListResponse> ListAsync(World world, string? status = null, string? type = null, string? severity = null, string? search = null) =>
        ValueOf<ExceptionListResponse>(await world.Service.ListAsync(new MovementCustodyExceptionFilter(status, type, null, null, severity, null, search), default));

    [Fact]
    public async Task Scan_raises_from_the_source_modules_and_resolves_cleared_conditions()
    {
        var world = await SetUpAsync();

        var scan = await world.Scanner.ScanAsync();

        Assert.Equal(7, scan.Raised);
        var list = await ListAsync(world);
        Assert.Equal(7, list.Total);
        Assert.Equal(1, list.CountsByType["Overdue Return"]);
        Assert.Equal(1, list.CountsByType["Invalid Custodian"]);
        Assert.Equal(1, list.CountsByType["Unaccepted Custody"]);
        Assert.Equal(1, list.CountsByType["Transit Delay"]);
        Assert.Equal(1, list.CountsByType["Asset Damage"]);
        Assert.Equal(1, list.CountsByType["Reservation Conflict"]);
        Assert.Equal(1, list.CountsByType["Maintenance Violation"]);
        Assert.Equal(0, list.CountsByType["Missing Asset"]);
        Assert.Equal("Maintenance Violation", list.Items[0].ExceptionType); // Critical first

        var overdue = list.Items.Single(item => item.ExceptionType == "Overdue Return");
        Assert.Equal(("AST-0012", "Electric Forklift 2 Ton", "Riverside Plant"), (overdue.AssetCode, overdue.AssetName, overdue.SiteName));
        Assert.Equal(("Check-Out", "CO-2026-0455"), (overdue.LinkedTransaction!.Type, overdue.LinkedTransaction.Number));
        Assert.Equal("Neha Kulkarni", overdue.CurrentCustodian!.Name);
        Assert.Equal((48, "Medium", "Detected"), (overdue.SlaHours, overdue.Severity, overdue.Status));
        Assert.True(overdue.SlaBreached); // overdue for 2 days against a 48h SLA
        Assert.Matches("^EXC-\\d{6}$", overdue.ExceptionNumber);
        Assert.Contains("Suspended", list.Items.Single(item => item.ExceptionType == "Invalid Custodian").Title);
        Assert.Equal("Aarav Mehta", list.Items.Single(item => item.ExceptionType == "Invalid Custodian").CurrentCustodian!.Name);
        Assert.Equal("RV-2026-0145", list.Items.Single(item => item.ExceptionType == "Reservation Conflict").LinkedTransaction!.Number);
        Assert.Equal("In transit", list.Items.Single(item => item.ExceptionType == "Transit Delay").ObservedLocation);
        Assert.Equal(["FE"], list.Items.Single(item => item.ExceptionType == "Asset Damage").Sources);
        Assert.Single(list.Items.Single(item => item.ExceptionType == "Asset Damage").History);

        Assert.Equal(0, (await world.Scanner.ScanAsync()).Raised);

        // Forklift checked in: no longer overdue, no longer out while locked for maintenance.
        var checkOut = (await world.CheckOuts.GetOpenForAssetAsync(world.Forklift))!;
        checkOut.Status = CheckOutStatus.CheckedIn;
        checkOut.CheckedInAt = DateTime.UtcNow;
        await world.CheckOuts.UpdateAsync(checkOut.Id, checkOut);
        var next = await world.Scanner.ScanAsync();
        Assert.Equal((0, 2), (next.Raised, next.Resolved));
        Assert.Equal(5, (await ListAsync(world)).Total);
        Assert.Equal(2, (await ListAsync(world, "Resolved")).Total);

        // An event (damage) is not raised again once it was worked.
        var damage = (await ListAsync(world, type: "asset damage")).Items.Single();
        await world.Service.CorrectiveActionAsync(damage.Id, new CorrectiveActionRequest("Dropped during use", "Sent for repair"), default);
        await world.Service.ResolveAsync(damage.Id, new ExceptionDecisionRequest("Repaired"), default);
        Assert.Equal(0, (await world.Scanner.ScanAsync()).Raised);

        var triggers = ValueOf<List<ExceptionTriggerResponse>>(await world.Service.TriggersAsync(null, null, null, default));
        Assert.Equal(15, triggers.Count);
        Assert.Equal(1, triggers.Single(item => item.Type == "Transit Delay").InCurrentView);
        Assert.Equal((4, "Critical"), (triggers.Single(item => item.Type == "Unauthorized Movement").SlaHours, triggers.Single(item => item.Type == "Unauthorized Movement").DefaultSeverity));
    }

    [Fact]
    public async Task Exceptions_are_raised_by_hand_and_worked_through_the_stages()
    {
        var world = await SetUpAsync();

        var invalid = await world.Service.CreateAsync(new CreateExceptionRequest("Teleport", "AR-NOPE", LinkedType: "Check-Out", LinkedNumber: "CO-2026-0455"), default);
        Assert.Contains("ExceptionType", ErrorsOf(invalid).Keys);
        Assert.Contains("AssetId", ErrorsOf(invalid).Keys);
        Assert.Contains("LinkedNumber", ErrorsOf(await world.Service.CreateAsync(
            new CreateExceptionRequest("Missing Asset", world.Camera, LinkedType: "Check-Out", LinkedNumber: "CO-2026-0455"), default)).Keys); // the forklift's
        Assert.Contains("LinkedNumber", ErrorsOf(await world.Service.CreateAsync(
            new CreateExceptionRequest("Missing Asset", world.Camera, LinkedType: "Reservation", LinkedNumber: "RV-0000"), default)).Keys);

        var created = await world.Service.CreateAsync(new CreateExceptionRequest("missing asset", "AST-0028", "Not found at cycle count",
            DetectedBy: "Cycle count (handheld RFID)", ExpectedLocation: "Riverside Plant › Store", ObservedLocation: "Not found",
            LinkedType: "custody record", LinkedNumber: "cus-1"), default);
        Assert.Equal(201, StatusOf(created));
        var exception = ValueOf<MovementCustodyExceptionResponse>(created);
        Assert.Equal(("Missing Asset", "High", 24, "Detected"), (exception.ExceptionType, exception.Severity, exception.SlaHours, exception.Status));
        Assert.Equal(("Custody Record", "CUS-1"), (exception.LinkedTransaction!.Type, exception.LinkedTransaction.Number));
        Assert.Equal(("Aarav Mehta", "Riverside Plant"), (exception.CurrentCustodian!.Name, exception.SiteName));
        Assert.Equal(["FE", "LM"], exception.Sources);

        var investigating = ValueOf<MovementCustodyExceptionResponse>(await world.Service.InvestigateAsync(exception.Id, null, default));
        Assert.Equal("Investigating", investigating.Status);
        Assert.Equal(409, StatusOf(await world.Service.InvestigateAsync(exception.Id, null, default)));

        Assert.Contains("AssignTo", ErrorsOf(await world.Service.AssignAsync(exception.Id, new AssignExceptionRequest("aarav"), default)).Keys);
        var team = ValueOf<MovementCustodyExceptionResponse>(await world.Service.AssignAsync(exception.Id, new AssignExceptionRequest("Security Desk – Riverside Plant"), default));
        Assert.Equal(("Assigned", "Team", "Security Desk – Riverside Plant"), (team.Status, team.AssignedTo!.Type, team.AssignedTo.Name));
        var user = ValueOf<MovementCustodyExceptionResponse>(await world.Service.AssignAsync(exception.Id, new AssignExceptionRequest("rohan"), default));
        Assert.Equal(("User", "USR-3", "Rohan Desai"), (user.AssignedTo!.Type, user.AssignedTo.Id, user.AssignedTo.Name));

        Assert.Contains("RootCause", ErrorsOf(await world.Service.ResolveAsync(exception.Id, new ExceptionDecisionRequest("Found it"), default)).Keys); // High needs a root cause
        Assert.Contains("CorrectiveAction", ErrorsOf(await world.Service.CorrectiveActionAsync(exception.Id, new CorrectiveActionRequest("Tag fell off", null), default)).Keys);
        var corrective = ValueOf<MovementCustodyExceptionResponse>(await world.Service.CorrectiveActionAsync(exception.Id, new CorrectiveActionRequest("Tag fell off", "Re-tagged and re-counted"), default));
        Assert.Equal("Corrective Action", corrective.Status);
        Assert.Equal("Corrective Action", ValueOf<MovementCustodyExceptionResponse>(await world.Service.AssignAsync(exception.Id, new AssignExceptionRequest("neha"), default)).Status);

        var resolved = ValueOf<MovementCustodyExceptionResponse>(await world.Service.ResolveAsync(exception.Id, new ExceptionDecisionRequest("Found in Bay 2"), default));
        Assert.Equal(("Resolved", false), (resolved.Status, resolved.Open));
        Assert.Equal(409, StatusOf(await world.Service.UpdateAsync(exception.Id, new UpdateExceptionRequest(Title: "x"), default)));
        var closed = ValueOf<MovementCustodyExceptionResponse>(await world.Service.CloseAsync(exception.Id, null, default));
        Assert.Equal("Closed", closed.Status);
        Assert.Equal(["Detected", "Investigation started", "Assigned to Security Desk – Riverside Plant", "Assigned to Rohan Desai", "Corrective action", "Assigned to Neha Kulkarni", "Resolved", "Closed"],
            closed.History.Select(entry => entry.Action));

        // Dismiss, reopen, update, delete.
        var second = ValueOf<MovementCustodyExceptionResponse>(await world.Service.CreateAsync(new CreateExceptionRequest("Asset Damage", world.Pump, Severity: "low"), default));
        Assert.Equal("Low", second.Severity);
        var updated = ValueOf<MovementCustodyExceptionResponse>(await world.Service.UpdateAsync(second.Id, new UpdateExceptionRequest(Severity: "Critical", SlaHours: 2), default));
        Assert.Equal(("Critical", 2), (updated.Severity, updated.SlaHours));
        Assert.Contains("Remarks", ErrorsOf(await world.Service.DismissAsync(second.Id, null, default)).Keys);
        Assert.Equal("Dismissed", ValueOf<MovementCustodyExceptionResponse>(await world.Service.DismissAsync(second.Id, new ExceptionDecisionRequest("False positive"), default)).Status);
        Assert.Equal("Investigating", ValueOf<MovementCustodyExceptionResponse>(await world.Service.ReopenAsync(second.Id, new ExceptionDecisionRequest("Damage confirmed"), default)).Status);
        Assert.Equal(409, StatusOf(await world.Service.DeleteAsync(second.Id, default))); // no longer Detected

        var third = ValueOf<MovementCustodyExceptionResponse>(await world.Service.CreateAsync(new CreateExceptionRequest("Location Mismatch", world.Forklift), default));
        Assert.Equal(204, StatusOf(await world.Service.DeleteAsync(third.Id, default)));
        Assert.Equal(404, StatusOf(await world.Service.GetAsync(third.Id, default)));

        await world.Scanner.ScanAsync();
        var scanned = (await ListAsync(world, type: "Overdue Return")).Items.Single();
        Assert.Equal(409, StatusOf(await world.Service.DeleteAsync(scanned.Id, default)));
    }

    [Fact]
    public async Task Earlier_statuses_and_types_read_as_the_new_ones()
    {
        var world = await SetUpAsync();
        await world.Exceptions.CreateAsync(new MovementCustodyException
        {
            ExceptionNumber = "EXC-000900", ExceptionType = "Unauthorized Exit", Severity = "High", AssetId = world.Forklift, Title = "Left via gate G1",
            SourceModule = "Tracking", DedupeKey = "exit:legacy", Active = true, Status = "Open", DetectedAt = DateTime.UtcNow.AddHours(-6), LastDetectedAt = DateTime.UtcNow
        });
        await world.Exceptions.CreateAsync(new MovementCustodyException
        {
            ExceptionNumber = "EXC-000901", ExceptionType = "Location Lost", Severity = "Medium", AssetId = world.Camera, Title = "Lost",
            SourceModule = "Tracking", DedupeKey = "lost:legacy", Active = true, Status = "Acknowledged", DetectedAt = DateTime.UtcNow, LastDetectedAt = DateTime.UtcNow
        });

        var detected = (await ListAsync(world, "Detected")).Items.Single();
        Assert.Equal(("Unexpected Site Exit", "Detected", 4), (detected.ExceptionType, detected.Status, detected.SlaHours));
        Assert.True(detected.SlaBreached); // 6h against 4h
        Assert.Equal("Stale Location", (await ListAsync(world, "investigating")).Items.Single().ExceptionType);
        Assert.Single((await ListAsync(world, type: "Unexpected Site Exit")).Items);
        Assert.Single((await ListAsync(world, search: "gate g1")).Items);
        Assert.Single((await ListAsync(world, severity: "high")).Items);

        var summary = ValueOf<MovementCustodyExceptionSummary>(await world.Service.SummaryAsync(null, null, default));
        Assert.Equal((2, 1, 1, 1, 2), (summary.Open, summary.Detected, summary.Investigating, summary.SlaBreached, summary.Unassigned));

        // The scan fills in site, custodian and SLA on them.
        var scan = await world.Scanner.ScanAsync();
        Assert.True(scan.Enriched >= 1);
        Assert.Equal("Riverside Plant", (await ListAsync(world, type: "Unexpected Site Exit")).Items.Single().SiteName);
    }
}
