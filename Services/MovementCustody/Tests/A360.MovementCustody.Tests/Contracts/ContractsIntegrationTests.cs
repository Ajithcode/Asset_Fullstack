using System.Net;
using System.Text.Json;
using A360.Contracts.Api.Erp;
using A360.Contracts.Domain.Entities;
using A360.Contracts.Repository.Repositories;
using A360.Domain.Erp;
using A360.MovementCustody.Api.Integration;
using A360.MovementCustody.Domain.Entities;
using A360.MovementCustody.Integration;
using A360.MovementCustody.Integration.Assets;
using A360.MovementCustody.Integration.Availability;
using A360.MovementCustody.Integration.Contracts;
using A360.MovementCustody.Tests.Infrastructure;
using A360.Repository.Outbox;
using Microsoft.Extensions.Logging.Abstractions;
using MongoDB.Driver;

namespace A360.MovementCustody.Tests.Contracts;

[Collection(MongoCollection.Name)]
public sealed class ContractsIntegrationTests(MongoFixture mongo)
{
    private static readonly DateTime Now = DateTime.UtcNow;

    private static ContractRule Rule(IMongoDatabase database, ContractIntegrationSettings? settings = null) =>
        new(new MongoContractTermsReader(database), new MongoAssetCatalog(database), settings ?? new ContractIntegrationSettings());

    private static AvailabilityRequest Request(AvailabilityOperation operation, string asset, DateTime from, DateTime to,
        string movementType = "Transfer", string? site = null) =>
        new(operation, [asset], from, to,
            MovementTypeByAsset: new Dictionary<string, string> { [asset] = movementType },
            DestinationSiteByAsset: site is null ? null : new Dictionary<string, string> { [asset] = site });

    private static Task<AssetContract> ContractAsync(IMongoDatabase database, string assetReference, string type = "Lease",
        string direction = ContractDirections.In, string status = ContractStatuses.Active, DateTime? end = null, DateTime? due = null,
        List<string>? sites = null) =>
        new AssetContractRepository(database).CreateAsync(new AssetContract
        {
            ContractNumber = "CTR-000001", ContractType = type, Direction = direction, Title = "Generator lease", Counterparty = "PowerRent",
            AssetIds = [assetReference], StartDate = Now.AddDays(-30), EndDate = end, ReturnDueDate = due, AllowedSiteIds = sites ?? [],
            Status = status
        });

    [Fact]
    public async Task A_leased_in_asset_cannot_be_booked_past_its_return_date_but_may_be_returned()
    {
        var database = mongo.NewDatabase();
        var asset = await Seed.AssetAsync(database, "AR000951", tag: "GEN-951");
        await ContractAsync(database, "gen-951", end: Now.AddDays(20), due: Now.AddDays(10));  // Contracts may use another case

        foreach (var operation in new[] { AvailabilityOperation.CheckOut, AvailabilityOperation.Reservation, AvailabilityOperation.Movement })
        {
            var block = Assert.Single(await Rule(database).CheckAsync(Request(operation, asset, Now.AddDays(5), Now.AddDays(12)), default));
            Assert.Equal(SourceModules.ContractsErp, block.Source);
            Assert.Equal("CTR-000001", block.Reference);
            Assert.Contains("must be back with PowerRent", block.Reason);
        }

        Assert.Empty(await Rule(database).CheckAsync(Request(AvailabilityOperation.CheckOut, asset, Now, Now.AddDays(9)), default));
        Assert.Empty(await Rule(database).CheckAsync(Request(AvailabilityOperation.Movement, asset, Now.AddDays(5), Now.AddDays(12), "Return"), default));
        Assert.Contains("was due back", Assert.Single(
            await Rule(database).CheckAsync(Request(AvailabilityOperation.Reservation, asset, Now.AddDays(11), Now.AddDays(12)), default)).Reason);
    }

    [Fact]
    public async Task Outbound_draft_terminated_and_warranty_contracts_set_no_return_date()
    {
        var database = mongo.NewDatabase();
        var asset = await Seed.AssetAsync(database, "AR000952");
        await ContractAsync(database, "AR000952", direction: ContractDirections.Out, end: Now.AddDays(1));
        await ContractAsync(database, "AR000952", type: "Warranty", end: Now.AddDays(1));
        await ContractAsync(database, "AR000952", status: ContractStatuses.Draft, end: Now.AddDays(1));
        await ContractAsync(database, "AR000952", status: ContractStatuses.Terminated, end: Now.AddDays(1));

        Assert.Empty(await Rule(database).CheckAsync(Request(AvailabilityOperation.Reservation, asset, Now.AddDays(5), Now.AddDays(6)), default));
        Assert.Empty(await Rule(database, new ContractIntegrationSettings { EnforceReturnDates = false })
            .CheckAsync(Request(AvailabilityOperation.Reservation, asset, Now.AddDays(5), Now.AddDays(6)), default));
    }

    [Fact]
    public async Task A_movement_may_only_go_to_the_sites_the_contract_allows()
    {
        var database = mongo.NewDatabase();
        var asset = await Seed.AssetAsync(database, "AR000953");
        await ContractAsync(database, "AR000953", type: "Rental", sites: ["SITE-A", "SITE-B"]);

        var block = Assert.Single(await Rule(database).CheckAsync(Request(AvailabilityOperation.Movement, asset, Now, Now.AddHours(4), site: "SITE-C"), default));
        Assert.Contains("may not be moved to this site", block.Reason);
        Assert.Empty(await Rule(database).CheckAsync(Request(AvailabilityOperation.Movement, asset, Now, Now.AddHours(4), site: "site-b"), default));
        Assert.Empty(await Rule(database).CheckAsync(Request(AvailabilityOperation.Movement, asset, Now, Now.AddHours(4), "Return", "SITE-C"), default));
        Assert.Empty(await Rule(database).CheckAsync(Request(AvailabilityOperation.CheckOut, asset, Now, Now.AddHours(4)), default));
    }

    [Fact]
    public async Task Cost_center_sync_adds_updates_and_deactivates_erp_ones_and_leaves_manual_ones()
    {
        var database = mongo.NewDatabase();
        var repository = new CostCenterRepository(database);
        await repository.CreateIndexesAsync();
        await repository.CreateAsync(new CostCenter { Code = "MAN-1", Name = "Manual", Source = CostCenterSources.Manual });

        var first = await repository.SyncFromErpAsync(
            [new ErpCostCenter("CC100", "Plant", "ACME", true), new ErpCostCenter("CC200", "Fleet", "ACME", true)], null, Now);
        Assert.Equal(new CostCenterSyncResult(2, 0, 0), first);

        var second = await repository.SyncFromErpAsync([new ErpCostCenter("CC100", "Plant & Works", "ACME", true)], null, Now.AddHours(1));
        Assert.Equal(new CostCenterSyncResult(0, 1, 1), second);

        Assert.Equal("Plant & Works", (await repository.GetByCodeAsync("CC100", null))!.Name);
        Assert.False((await repository.GetByCodeAsync("CC200", null))!.IsActive);
        Assert.True((await repository.GetByCodeAsync("MAN-1", null))!.IsActive);
    }

    [Fact]
    public void The_cost_center_response_is_read_with_the_configured_field_names()
    {
        var settings = new ErpSettings
        {
            CostCentersItemsField = "value", CostCenterCodeField = "CostCenterID", CostCenterNameField = "Description",
            CostCenterCompanyField = "CompanyCode", CostCenterActiveField = "Blocked"
        };
        using var json = JsonDocument.Parse("""
            { "value": [
                { "CostCenterID": "4100", "Description": "Workshop", "CompanyCode": 1000, "Blocked": "0" },
                { "costcenterid": "4200", "Description": "Closed" , "Blocked": false },
                { "Description": "no code" } ] }
            """);

        var items = ErpClient.ParseCostCenters(json.RootElement, settings);
        Assert.Equal(2, items.Count);
        Assert.Equal(new ErpCostCenter("4100", "Workshop", "1000", false), items[0]);
        Assert.Equal("4200", items[1].Code);
        Assert.Throws<InvalidOperationException>(() => ErpClient.ParseCostCenters(JsonDocument.Parse("{}").RootElement, new ErpSettings()));
    }

    [Fact]
    public async Task Erp_events_are_sent_once_with_retries_and_the_configured_credential()
    {
        var database = mongo.NewDatabase();
        var gateway = new ErpGateway(new MongoOutbox(database, "Contracts"));
        var erpEvent = new ErpEvent("contracts:1:activated", ErpEventTypes.ContractChanged, Now, "Contracts & ERP", "AR000001", null,
            new Dictionary<string, string?> { ["change"] = "activated" });
        await gateway.QueueAsync(erpEvent, default);
        await gateway.QueueAsync(erpEvent, default);  // the same event twice: one message

        var settings = new ErpSettings { Enabled = true, BaseUrl = "http://erp/", EventsPath = "/api/asset-events", AuthHeaderName = "x-api-key", AuthHeaderValue = "k-1" };
        var down = new CapturingHandler(HttpStatusCode.BadGateway);
        Assert.Equal(1, (await Dispatcher(database, new ErpOutboxHandler(new ErpClient(new Clients(down), settings))).RunOnceAsync(default)).Retrying);

        await database.GetCollection<OutboxMessage>(MongoOutbox.CollectionName).UpdateManyAsync(
            FilterDefinition<OutboxMessage>.Empty, Builders<OutboxMessage>.Update.Set(m => m.NextAttemptAt, DateTime.UtcNow.AddMinutes(-1)));
        var up = new CapturingHandler(HttpStatusCode.Accepted);
        Assert.Equal(1, (await Dispatcher(database, new ErpOutboxHandler(new ErpClient(new Clients(up), settings))).RunOnceAsync(default)).Delivered);
        Assert.Equal(0, (await Dispatcher(database, new ErpOutboxHandler(new ErpClient(new Clients(up), settings))).RunOnceAsync(default)).Delivered);

        var sent = Assert.Single(up.Requests);
        Assert.Equal("/api/asset-events", sent.Path);
        Assert.Equal("contracts:1:activated", sent.Key);
        Assert.Equal("k-1", sent.Credential);
        Assert.Equal("asset.contract-changed", JsonDocument.Parse(sent.Body).RootElement.GetProperty("eventType").GetString());
    }

    [Fact]
    public async Task An_approved_ownership_change_is_queued_once_and_posted_to_contracts()
    {
        var database = mongo.NewDatabase();
        await Seed.AssetAsync(database, "AR000954", tag: "VAN-954");
        var handoff = new ErpHandoff(mongo.Client, new MongoOutbox(database, "MovementCustody"), new MongoAssetCatalog(database));
        var change = new OwnershipChangeRequest
        {
            Id = MongoDB.Bson.ObjectId.GenerateNewId().ToString(), RequestNumber = "OCR-0001", AssetId = "AR000954", FromOwner = "ACME",
            ToOwner = "LeaseCo", ToOwnershipType = "Leased", EffectiveDate = Now, Reason = "Sale and leaseback", DecidedBy = "approver",
            DecidedAt = Now
        };
        await handoff.InTransactionAsync(token => handoff.OwnershipChangedAsync(change, token), default);
        await handoff.OwnershipChangedAsync(change, default);

        var message = Assert.Single(await database.GetCollection<OutboxMessage>(MongoOutbox.CollectionName).Find(FilterDefinition<OutboxMessage>.Empty).ToListAsync());
        Assert.Equal(ErpHandoff.MessageType, message.Type);

        var contracts = new CapturingHandler(HttpStatusCode.Accepted);
        Assert.Equal(1, (await Dispatcher(database, new ContractsErpHandler(new Clients(contracts))).RunOnceAsync(default)).Delivered);
        var sent = Assert.Single(contracts.Requests);
        Assert.Equal("/api/erp/events", sent.Path);
        Assert.Equal($"mc-ownership-change:{change.Id}", sent.Key);
        var json = JsonDocument.Parse(sent.Body).RootElement;
        Assert.Equal(ErpEventTypes.OwnershipChanged, json.GetProperty("eventType").GetString());
        Assert.Equal("AR000954", json.GetProperty("assetId").GetString());
        Assert.Equal("LeaseCo", json.GetProperty("data").GetProperty("to_owner").GetString());
        Assert.Equal("VAN-954", json.GetProperty("data").GetProperty("asset_tag").GetString());
    }

    private static OutboxDispatcher Dispatcher(IMongoDatabase database, IOutboxHandler handler) =>
        new(database, [handler], new OutboxSettings(), NullLogger<OutboxDispatcher>.Instance);

    private sealed class CapturingHandler(HttpStatusCode status) : HttpMessageHandler
    {
        public List<(string Path, string Body, string? Key, string? Credential)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add((request.RequestUri!.AbsolutePath, await request.Content!.ReadAsStringAsync(cancellationToken),
                request.Headers.TryGetValues("Idempotency-Key", out var keys) ? keys.Single() : null,
                request.Headers.TryGetValues("x-api-key", out var credentials) ? credentials.Single() : null));
            return new HttpResponseMessage(status);
        }
    }

    private sealed class Clients(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, false) { BaseAddress = new Uri("http://remote/") };
    }
}
