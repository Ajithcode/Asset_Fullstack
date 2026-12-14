using A360.MovementCustody.Api.Contracts;
using A360.MovementCustody.Api.Integration;
using A360.MovementCustody.Api.Transfers;
using A360.MovementCustody.Api.Workflow;
using A360.MovementCustody.Domain.Entities;
using A360.MovementCustody.Integration.Administration;
using A360.MovementCustody.Integration.Assets;
using A360.MovementCustody.Integration.Availability;
using A360.MovementCustody.Integration.Transfers;
using A360.MovementCustody.Integration.Verification;
using A360.MovementCustody.Repository.Repositories;
using A360.MovementCustody.Tests.Infrastructure;
using A360.Repository.Repositories;
using A360.Repository.Sequences;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Logging.Abstractions;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.MovementCustody.Tests.Transfers;

[Collection(MongoCollection.Name)]
public sealed class TemporaryTransferTests(MongoFixture mongo)
{
    private static readonly DateTime Today = DateTime.UtcNow.Date;

    private sealed record World(
        IMongoDatabase Database,
        TemporaryTransferService Service,
        AssetMovementRepository Movements,
        AvailabilityGuard Guard,
        RecordingEventLogger Events,
        string AssetId,
        string SecondAssetId,
        string HomeSiteId,
        string WarehouseId);

    private async Task<World> SetUpAsync()
    {
        var database = mongo.NewDatabase();
        var home = ObjectId.GenerateNewId();
        var warehouse = ObjectId.GenerateNewId();

        await database.GetCollection<BsonDocument>(MongoVerificationSourceReader.Sites).InsertManyAsync(
        [
            new BsonDocument { { "_id", home }, { "site_name", "Riverside Plant" }, { "code", "RSP" } },
            new BsonDocument { { "_id", warehouse }, { "site_name", "Central Warehouse" }, { "code", "CWH" } }
        ]);
        await database.GetCollection<BsonDocument>(MongoVerificationSourceReader.Zones).InsertManyAsync(
        [
            new BsonDocument { { "name", "Zone A" }, { "code", "CWH-A" }, { "site", new BsonDocument { { "id", warehouse.ToString() }, { "name", "Central Warehouse" } } } },
            new BsonDocument { { "name", "Bay 2" }, { "code", "RSP-B2" }, { "site", new BsonDocument { { "id", home.ToString() }, { "name", "Riverside Plant" } } } }
        ]);
        await database.GetCollection<BsonDocument>(MongoVerificationSourceReader.Users).InsertManyAsync(
        [
            new BsonDocument { { "user_id", "USR-7" }, { "name", "Priya Nair" }, { "username", "priya" }, { "department", "Projects" }, { "status", "Active" } },
            new BsonDocument { { "user_id", "USR-8" }, { "name", "Gone Away" }, { "username", "gone" }, { "status", "Suspended" } }
        ]);
        await database.GetCollection<BsonDocument>(MongoTransferSourceReader.Departments).InsertOneAsync(
            new BsonDocument { { "department_name", "Quality Control" }, { "code", "QC" } });
        await database.GetCollection<BsonDocument>(MongoTransferSourceReader.Projects).InsertManyAsync(
        [
            new BsonDocument { { "project_name", "Orion" }, { "project_code", "PRJ-0001" }, { "status", "Active" }, { "site_id", warehouse.ToString() }, { "site_name", "Central Warehouse" } },
            new BsonDocument { { "project_name", "Atlas" }, { "project_code", "PRJ-0002" }, { "status", "Completed" } }
        ]);
        await database.GetCollection<BsonDocument>(MongoTransferSourceReader.Suppliers).InsertOneAsync(
            new BsonDocument { { "supplier_name", "Al Naboodah Contracting" }, { "code", "SUP-9" }, { "category", "Contractor" } });

        var assetId = await Seed.AssetAsync(database, "AR000101", "Diesel Generator 250 kVA", siteId: home.ToString());
        var secondId = await Seed.AssetAsync(database, "AR000102", "Laser Level", siteId: home.ToString());
        await database.GetCollection<BsonDocument>("AssetRegistration").UpdateManyAsync(
            Builders<BsonDocument>.Filter.Empty,
            Builders<BsonDocument>.Update.Set("location_assignment.location.site_name", "Riverside Plant")
                .Set("location_assignment.location.zone_name", "Bay 2"));

        foreach (var name in new[] { AvailabilityGuard.LockCollection, "asset_movements", TemporaryTransferRepository.CollectionName, "asset_check_outs", "asset_reservations" })
        {
            try { await database.CreateCollectionAsync(name); } catch (MongoCommandException) { }
        }

        var movements = new AssetMovementRepository(database);
        var transfers = new TemporaryTransferRepository(database);
        await transfers.CreateIndexesAsync();
        var checkOuts = new AssetCheckOutRepository(database);
        var reservations = new AssetReservationRepository(database);
        var catalog = new MongoAssetCatalog(database);
        var policies = new MongoPolicyProvider(database);
        var numbering = new NumberingService(database, new MongoSequenceGenerator(database));
        var guard = new AvailabilityGuard(mongo.Client, database,
            [new AssetLifecycleRule(catalog), new OpenMovementRule(movements), new TemporaryTransferRule(transfers)],
            new AvailabilityGuardSettings { RequireTransactions = true }, NullLogger<AvailabilityGuard>.Instance);
        var integration = new MovementCustodyIntegration(guard, policies, new MongoMasterListProvider(database), catalog, numbering);
        var events = new RecordingEventLogger();
        var service = new TemporaryTransferService(transfers, movements, new AssetHoldings(checkOuts, reservations, transfers), new AssetCurrentLocationRepository(database),
            integration, mongo.Client, new MovementApprovalSettings(), new MongoVerificationSourceReader(database),
            new MongoTransferSourceReader(database), new TemporaryTransferSettings(), new FakeCurrentUser(), events);

        return new World(database, service, movements, guard, events, assetId, secondId, home.ToString(), warehouse.ToString());
    }

    private static TemporaryTransferRequest Request(
        World world, string? assetId = null, string type = "Inter-site", string? to = "Central Warehouse › Zone A",
        string? borrower = "priya", int startIn = 1, int days = 7, bool? gatePass = null) =>
        new(assetId ?? world.AssetId, type, new TransferDestinationRequest(Text: to), new TransferBorrowerRequest(Name: borrower),
            Today.AddDays(startIn), Today.AddDays(startIn + days), "Standby power for the shutdown", gatePass);

    private static int StatusOf(IResult result) => ((IStatusCodeHttpResult)result).StatusCode ?? 200;

    private static T ValueOf<T>(IResult result) => (T)((IValueHttpResult)result).Value!;

    private static IDictionary<string, string[]> ErrorsOf(IResult result) =>
        (result as ProblemHttpResult)?.ProblemDetails is HttpValidationProblemDetails details ? details.Errors : new Dictionary<string, string[]>();

    private static async Task<TemporaryTransferResponse> CreateAsync(World world, TemporaryTransferRequest request)
    {
        var result = await world.Service.CreateAsync(request, default);
        Assert.True(StatusOf(result) == 201, string.Join("; ", ErrorsOf(result).SelectMany(e => e.Value)));
        return ValueOf<TemporaryTransferResponse>(result);
    }

    /// <summary>What Asset Movement's approve / reject does to the linked Movement Request.</summary>
    private static async Task DecideMovementAsync(World world, string movementId, bool approve)
    {
        var movement = (await world.Movements.GetByIdAsync(movementId))!;
        movement.Status = approve ? AssetMovementStatus.Approved : AssetMovementStatus.Rejected;
        movement.ApprovedBy = "manager";
        movement.ApprovedAt = DateTime.UtcNow;
        movement.RejectionReason = approve ? null : "Needed on site";
        await world.Movements.UpdateAsync(movement.Id, movement);
    }

    private async Task<TemporaryTransferResponse> GetAsync(World world, string id) =>
        ValueOf<TemporaryTransferResponse>(await world.Service.GetAsync(id, default));

    [Fact]
    public async Task Create_reads_the_source_modules_and_opens_a_linked_movement_request()
    {
        var world = await SetUpAsync();

        var created = await CreateAsync(world, Request(world));

        Assert.Equal($"TT-{DateTime.UtcNow.Year}-0001", created.TransferNumber);
        Assert.Equal(TemporaryTransferStatus.Requested, created.Status);
        Assert.Equal("AR000101", created.Asset.AssetCode);
        Assert.Equal("Diesel Generator 250 kVA", created.Asset.AssetName);
        // From: where the asset register has it.
        Assert.Equal(world.HomeSiteId, created.FromLocation.SiteId);
        Assert.Equal("Riverside Plant", created.FromLocation.SiteName);
        Assert.Equal("Asset Register", created.FromLocation.Source);
        // To: "Central Warehouse › Zone A" resolved in Master Data.
        Assert.Equal(world.WarehouseId, created.To.SiteId);
        Assert.Equal("Zone A", created.To.ZoneName);
        Assert.Equal("Central Warehouse › Zone A", created.To.Label);
        // Borrower: a user in User Management.
        Assert.Equal("USR-7", created.Borrower.UserId);
        Assert.Equal("Priya Nair", created.Borrower.Name);
        Assert.Equal("Projects", created.Borrower.Department);
        Assert.True(created.GenerateGatePass);
        Assert.Equal("Inter-Site Transfer", created.MovementType);

        var movement = (await world.Movements.GetByIdAsync(created.MovementId))!;
        Assert.Equal(created.MovementNumber, movement.MovementNumber);
        Assert.StartsWith($"MR-{DateTime.UtcNow.Year}-", movement.MovementNumber);
        Assert.Equal(AssetMovementStatus.Requested, movement.Status);
        Assert.Equal("Inter-Site Transfer", movement.MovementType);
        Assert.Equal(world.AssetId, movement.Assets.Single().AssetId);
        Assert.Equal(world.WarehouseId, movement.ToLocation.SiteId);
        Assert.NotEmpty(movement.ApprovalSteps);
        Assert.Contains(world.Events.Events, e => e.EntityType == TemporaryTransferService.EntityName && e.Action == "Created");
    }

    [Fact]
    public async Task Create_rejects_what_the_source_modules_do_not_allow()
    {
        var world = await SetUpAsync();

        Assert.Contains("AssetId", ErrorsOf(await world.Service.CreateAsync(Request(world, assetId: "AR999999"), default)).Keys);
        Assert.Contains("To", ErrorsOf(await world.Service.CreateAsync(Request(world, to: "Riverside Plant"), default)).Keys);
        Assert.Contains("To", ErrorsOf(await world.Service.CreateAsync(Request(world, to: "Central Warehouse › Zone Z"), default)).Keys);
        Assert.Contains("To", ErrorsOf(await world.Service.CreateAsync(Request(world, to: "Nowhere Depot"), default)).Keys);
        Assert.Contains("To", ErrorsOf(await world.Service.CreateAsync(Request(world, type: "Intra-site", to: "Central Warehouse › Zone A"), default)).Keys);
        Assert.Contains("To", ErrorsOf(await world.Service.CreateAsync(Request(world, type: "Department", to: "Finance"), default)).Keys);
        Assert.Contains("To", ErrorsOf(await world.Service.CreateAsync(Request(world, type: "Project", to: "Project Atlas"), default)).Keys);
        Assert.Contains("Borrower", ErrorsOf(await world.Service.CreateAsync(Request(world, borrower: null), default)).Keys);
        Assert.Contains("Borrower", ErrorsOf(await world.Service.CreateAsync(Request(world, borrower: "gone"), default)).Keys);
        Assert.Contains("ExpectedReturnDate", ErrorsOf(await world.Service.CreateAsync(Request(world, days: 200), default)).Keys);
        Assert.Contains("StartDate", ErrorsOf(await world.Service.CreateAsync(Request(world, startIn: -5), default)).Keys);

        var invalid = await world.Service.CreateAsync(
            new TemporaryTransferRequest(world.AssetId, "Weekend", null, null, Today.AddDays(5), Today.AddDays(2), null), default);
        var errors = ErrorsOf(invalid);
        Assert.Contains("TransferType", errors.Keys);
        Assert.Contains("ExpectedReturnDate", errors.Keys);
        Assert.Contains("Purpose", errors.Keys);
        Assert.Contains("Borrower", errors.Keys);

        Assert.Empty(await world.Movements.GetByStatusesAsync(AssetMovementStatus.All));
    }

    [Fact]
    public async Task Other_destination_types_are_resolved_in_their_modules()
    {
        var world = await SetUpAsync();

        var department = await CreateAsync(world, Request(world, type: "Department", to: "QC"));
        Assert.Equal("Quality Control", department.To.DepartmentName);
        Assert.Equal("Transfer", department.MovementType);
        Assert.False(department.GenerateGatePass);

        var project = await CreateAsync(world, Request(world, world.SecondAssetId, type: "Project", to: "Project Orion"));
        Assert.Equal("PRJ-0001", project.To.ProjectCode);
        Assert.Equal(world.WarehouseId, project.To.SiteId);
        Assert.Equal("Deployment", project.MovementType);
    }

    [Fact]
    public async Task External_parties_come_from_suppliers_or_as_typed()
    {
        var world = await SetUpAsync();

        var known = await CreateAsync(world, Request(world, type: "External", to: "Al Naboodah Contracting (Contractor)", borrower: "Omar Saeed") with
        {
            Borrower = new TransferBorrowerRequest(Name: "Omar Saeed", Type: "External", Company: "Al Naboodah", Phone: "+971 50 000 0000")
        });
        Assert.NotNull(known.To.PartyId);
        Assert.Equal("Al Naboodah Contracting", known.To.Label);
        Assert.Equal(TransferBorrowerTypes.External, known.Borrower.Type);
        Assert.Null(known.Borrower.UserId);
        Assert.Equal("Loan", known.MovementType);
        Assert.True(known.GenerateGatePass);

        var typed = await CreateAsync(world, Request(world, world.SecondAssetId, type: "External", to: "Orion Steel Fabrication", borrower: "Site foreman"));
        Assert.Null(typed.To.PartyId);
        Assert.Equal("Orion Steel Fabrication", typed.To.Label);
    }

    [Fact]
    public async Task An_asset_cannot_be_promised_twice()
    {
        var world = await SetUpAsync();
        var first = await CreateAsync(world, Request(world, startIn: 1, days: 7));

        // The open Movement Request holds the asset.
        var again = await world.Service.CreateAsync(Request(world, startIn: 20, days: 2), default);
        Assert.Equal(409, StatusOf(again));
        Assert.Contains(first.MovementNumber, string.Join(" ", ErrorsOf(again)["AssetId"]));

        // Check-outs and reservations of the loaned asset are refused for the loan days, not after.
        var during = await world.Guard.CheckAsync(new AvailabilityRequest(AvailabilityOperation.CheckOut, [world.AssetId], Today.AddDays(3), Today.AddDays(4)));
        Assert.Contains(during, block => block.Reference == first.TransferNumber);
        var after = await world.Guard.CheckAsync(new AvailabilityRequest(AvailabilityOperation.Reservation, [world.AssetId], Today.AddDays(30), Today.AddDays(31)));
        Assert.DoesNotContain(after, block => block.Reference == first.TransferNumber);

        // An open check-out blocks a new transfer.
        await world.Database.GetCollection<AssetCheckOut>("asset_check_outs").InsertOneAsync(new AssetCheckOut
        {
            TransactionNumber = "CO-2026-0001", AssetId = world.SecondAssetId, Status = CheckOutStatus.CheckedOut
        });
        var checkedOut = await world.Service.CreateAsync(Request(world, world.SecondAssetId), default);
        Assert.Equal(409, StatusOf(checkedOut));
        Assert.Contains("CO-2026-0001", string.Join(" ", ErrorsOf(checkedOut)["AssetId"]));

        var source = ValueOf<TransferAssetSourceResponse>(await world.Service.AssetSourceAsync(world.SecondAssetId, null, null, null, default));
        Assert.False(source.Available);
        Assert.Equal("Riverside Plant", source.FromLocation.SiteName);
    }

    [Fact]
    public async Task The_transfer_follows_its_movement_request_through_the_loan()
    {
        var world = await SetUpAsync();
        var created = await CreateAsync(world, Request(world, startIn: 0, days: 5));

        var early = await world.Service.IssueAsync(created.Id, null, default);
        Assert.Equal(409, StatusOf(early));

        await DecideMovementAsync(world, created.MovementId, approve: true);
        var approved = await GetAsync(world, created.Id);
        Assert.Equal(TemporaryTransferStatus.Approved, approved.Status);
        Assert.Equal("manager", approved.ApprovedBy);

        var issued = ValueOf<TemporaryTransferResponse>(await world.Service.IssueAsync(created.Id, new IssueTransferRequest("good"), default));
        Assert.Equal(TemporaryTransferStatus.Active, issued.Status);
        Assert.Equal("Good", issued.ConditionOut);
        Assert.StartsWith($"GP-{DateTime.UtcNow.Year}-", issued.GatePass!.Number);
        Assert.Equal(TransferGatePassStatus.Open, issued.GatePass.Status);
        Assert.Equal(AssetMovementStatus.InTransit, (await world.Movements.GetByIdAsync(created.MovementId))!.Status);

        // Extension: requested, then approved; the Movement Request's dates follow.
        Assert.Equal(400, StatusOf(await world.Service.RequestExtensionAsync(created.Id, new ExtensionRequest(Today.AddDays(2), "More work"), default)));
        var asked = ValueOf<TemporaryTransferResponse>(await world.Service.RequestExtensionAsync(created.Id, new ExtensionRequest(Today.AddDays(9), "Shutdown extended"), default));
        Assert.True(asked.ExtensionRequested);
        Assert.Equal(409, StatusOf(await world.Service.RequestExtensionAsync(created.Id, new ExtensionRequest(Today.AddDays(12), "Again"), default)));
        var extended = ValueOf<TemporaryTransferResponse>(await world.Service.DecideExtensionAsync(created.Id, true, null, default));
        Assert.Equal(Today.AddDays(9), extended.ExpectedReturnDate);
        Assert.False(extended.ExtensionRequested);
        Assert.Single(extended.Extensions);
        Assert.Equal(Today.AddDays(10).AddMilliseconds(-1), (await world.Movements.GetByIdAsync(created.MovementId))!.RequiredBy);

        Assert.Equal(409, StatusOf(await world.Service.CancelAsync(created.Id, new CancelTransferRequest("no"), default)));
        Assert.Equal(409, StatusOf(await world.Service.DeleteAsync(created.Id, default)));

        var returning = ValueOf<TemporaryTransferResponse>(await world.Service.InitiateReturnAsync(created.Id, new InitiateReturnRequest("Collect Friday"), default));
        Assert.Equal(TemporaryTransferStatus.ReturnInitiated, returning.Status);

        Assert.Contains("ConditionIn", ErrorsOf(await world.Service.ReturnAsync(created.Id, new ReturnTransferRequest(), default)).Keys);
        var returned = ValueOf<TemporaryTransferResponse>(await world.Service.ReturnAsync(created.Id, new ReturnTransferRequest("Fair", null, "Scratched panel"), default));
        Assert.Equal(TemporaryTransferStatus.Returned, returned.Status);
        Assert.Equal(TransferGatePassStatus.Closed, returned.GatePass!.Status);
        Assert.Null(returned.DaysRemaining);
        var movement = (await world.Movements.GetByIdAsync(created.MovementId))!;
        Assert.Equal(AssetMovementStatus.Received, movement.Status);
        Assert.Equal("Fair", movement.ReceivedCondition);

        // The asset is free again.
        await CreateAsync(world, Request(world, startIn: 1, days: 1));

        var summary = ValueOf<TemporaryTransferSummaryResponse>(await world.Service.SummaryAsync(null, default));
        Assert.Equal(1, summary.ReturnedThisMonth);
        Assert.Equal(0, summary.ActiveLoans);
        Assert.NotNull(summary.AverageLoanDays);
        Assert.Equal(1, summary.ByStatus[TemporaryTransferStatus.Requested]);
    }

    [Fact]
    public async Task Rejection_cancellation_edit_and_delete()
    {
        var world = await SetUpAsync();

        // Rejected on the Movement Request → Rejected here, and deletable.
        var rejected = await CreateAsync(world, Request(world));
        await DecideMovementAsync(world, rejected.MovementId, approve: false);
        var afterReject = await GetAsync(world, rejected.Id);
        Assert.Equal(TemporaryTransferStatus.Rejected, afterReject.Status);
        Assert.Equal("Needed on site", afterReject.RejectionReason);
        Assert.Equal(204, StatusOf(await world.Service.DeleteAsync(rejected.Id, default)));
        Assert.Equal(404, StatusOf(await world.Service.GetAsync(rejected.Id, default)));

        // Edit while nobody has acted: the Movement Request changes with it.
        var requested = await CreateAsync(world, Request(world));
        var edited = await world.Service.UpdateAsync(requested.Id, Request(world, type: "Project", to: "PRJ-0001", days: 3), default);
        Assert.Equal(200, StatusOf(edited));
        var movement = (await world.Movements.GetByIdAsync(requested.MovementId))!;
        Assert.Equal("Deployment", movement.MovementType);
        Assert.Equal(requested.MovementNumber, ValueOf<TemporaryTransferResponse>(edited).MovementNumber);

        // Deleting a Requested transfer cancels its Movement Request.
        Assert.Equal(204, StatusOf(await world.Service.DeleteAsync(requested.Id, default)));
        Assert.Equal(AssetMovementStatus.Cancelled, (await world.Movements.GetByIdAsync(requested.MovementId))!.Status);

        // Approved: no more edits; cancel needs a reason and cancels the Movement Request.
        var approved = await CreateAsync(world, Request(world));
        await DecideMovementAsync(world, approved.MovementId, approve: true);
        Assert.Equal(409, StatusOf(await world.Service.UpdateAsync(approved.Id, Request(world), default)));
        Assert.Equal(409, StatusOf(await world.Service.DeleteAsync(approved.Id, default)));
        Assert.Contains("Reason", ErrorsOf(await world.Service.CancelAsync(approved.Id, new CancelTransferRequest(" "), default)).Keys);
        var cancelled = ValueOf<TemporaryTransferResponse>(await world.Service.CancelAsync(approved.Id, new CancelTransferRequest("Plan changed"), default));
        Assert.Equal(TemporaryTransferStatus.Cancelled, cancelled.Status);
        Assert.Equal(AssetMovementStatus.Cancelled, (await world.Movements.GetByIdAsync(approved.MovementId))!.Status);
    }

    [Fact]
    public async Task List_filters_and_overdue()
    {
        var world = await SetUpAsync();
        var loan = await CreateAsync(world, Request(world, startIn: 0, days: 1));
        await CreateAsync(world, Request(world, world.SecondAssetId, type: "Department", to: "QC"));
        await DecideMovementAsync(world, loan.MovementId, approve: true);
        await world.Service.IssueAsync(loan.Id, null, default);

        // Push the loan's return date into the past, as if it had not come back.
        await world.Database.GetCollection<TemporaryTransfer>(TemporaryTransferRepository.CollectionName).UpdateOneAsync(
            Builders<TemporaryTransfer>.Filter.Eq(x => x.Id, loan.Id),
            Builders<TemporaryTransfer>.Update.Set(x => x.ExpectedReturnDate, Today.AddDays(-3)));

        async Task<List<TemporaryTransferResponse>> ListAsync(TemporaryTransferFilter filter) =>
            ValueOf<List<TemporaryTransferResponse>>(await world.Service.ListAsync(filter, default));

        var overdue = Assert.Single(await ListAsync(new(null, "Overdue", null, null, null, null)));
        Assert.Equal(TemporaryTransferStatus.Overdue, overdue.DisplayStatus);
        Assert.Equal(-3, overdue.DaysRemaining);
        Assert.Single(await ListAsync(new(null, null, "department", null, null, null)));
        Assert.Single(await ListAsync(new("Diesel", null, null, null, null, null)));
        Assert.Single(await ListAsync(new(null, null, null, null, "AR000102", null)));
        Assert.Equal(2, (await ListAsync(new(null, null, null, world.HomeSiteId, null, null))).Count);
        Assert.Single(await ListAsync(new(null, null, null, world.WarehouseId, null, null)));

        var summary = ValueOf<TemporaryTransferSummaryResponse>(await world.Service.SummaryAsync(null, default));
        Assert.Equal(1, summary.ActiveLoans);
        Assert.Equal(1, summary.Overdue);

        var parties = new MongoTransferSourceReader(world.Database);
        Assert.Equal(["Orion"], (await parties.SearchAsync("Project", "ori", null, 10)).Select(p => p.Name));
        Assert.Equal(["Al Naboodah Contracting"], (await parties.SearchAsync("External Party", null, null, 10)).Select(p => p.Name));
    }
}
