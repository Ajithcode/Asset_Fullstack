using A360.MovementCustody.Api.Contracts;
using A360.MovementCustody.Api.Verification;
using A360.MovementCustody.Domain.Entities;
using A360.MovementCustody.Integration.Verification;
using A360.MovementCustody.Repository.Repositories;
using A360.MovementCustody.Tests.Infrastructure;
using A360.Repository.Sequences;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.MovementCustody.Tests.Verification;

[Collection(MongoCollection.Name)]
public sealed class VerificationCampaignTests(MongoFixture mongo)
{
    private const string Client = "client-1";
    private static readonly DateTime Today = DateTime.UtcNow.Date;

    private sealed record World(IMongoDatabase Database, VerificationCampaignService Service, RecordingEventLogger Events,
        string SiteId, string OtherSiteId, string ZoneA, string ZoneB, string OtherZone);

    private async Task<World> SetUpAsync()
    {
        var database = mongo.NewDatabase();
        var siteId = ObjectId.GenerateNewId();
        var otherSiteId = ObjectId.GenerateNewId();
        var zoneA = ObjectId.GenerateNewId();
        var zoneB = ObjectId.GenerateNewId();
        var otherZone = ObjectId.GenerateNewId();

        await database.GetCollection<BsonDocument>(MongoVerificationSourceReader.Sites).InsertManyAsync(
        [
            new BsonDocument { { "_id", siteId }, { "site_name", "Riverside Plant" }, { "code", "RSP" }, { "client_id", Client } },
            new BsonDocument { { "_id", otherSiteId }, { "site_name", "Tech Park Office" }, { "code", "TPO" }, { "client_id", BsonNull.Value } },
            new BsonDocument { { "_id", ObjectId.GenerateNewId() }, { "site_name", "Closed Depot" }, { "code", "OLD" }, { "is_deleted", true } }
        ]);
        await database.GetCollection<BsonDocument>(MongoVerificationSourceReader.Zones).InsertManyAsync(
        [
            Zone(zoneA, "Zone A", "RSP-A", siteId.ToString()),
            Zone(zoneB, "Zone B", "RSP-B", siteId.ToString()),
            Zone(otherZone, "Reception", "TPO-R", otherSiteId.ToString())
        ]);
        await database.GetCollection<BsonDocument>(MongoVerificationSourceReader.Users).InsertManyAsync(
        [
            new BsonDocument { { "user_id", "USR-1" }, { "name", "Aarav Mehta" }, { "username", "aarav" }, { "department", "Operations" }, { "status", "Active" }, { "client_id", Client } },
            new BsonDocument { { "user_id", "USR-2" }, { "name", "Old Timer" }, { "username", "old" }, { "status", "Suspended" }, { "client_id", Client } }
        ]);
        // Zone A: 3 assets (one by zone code), Zone B: 2, no zone: 1, deleted: 1, other site: 1.
        var assets = new List<BsonDocument>
        {
            Asset(siteId.ToString(), zoneA.ToString()), Asset(siteId.ToString(), zoneA.ToString()), Asset("RSP", "RSP-A"),
            Asset(siteId.ToString(), zoneB.ToString()), Asset(siteId.ToString(), zoneB.ToString()),
            Asset(siteId.ToString(), null),
            Asset(siteId.ToString(), zoneA.ToString(), deleted: true),
            Asset(otherSiteId.ToString(), otherZone.ToString())
        };
        await database.GetCollection<BsonDocument>(MongoVerificationSourceReader.Assets).InsertManyAsync(assets);

        var repository = new VerificationCampaignRepository(database);
        await repository.CreateIndexesAsync();
        var events = new RecordingEventLogger();
        var service = new VerificationCampaignService(repository, new MongoVerificationSourceReader(database),
            new NumberingService(database, new MongoSequenceGenerator(database)), new FakeCurrentUser(Client), events);
        return new World(database, service, events, siteId.ToString(), otherSiteId.ToString(), zoneA.ToString(), zoneB.ToString(), otherZone.ToString());
    }

    private static BsonDocument Zone(ObjectId id, string name, string code, string siteId) => new()
    {
        { "_id", id }, { "name", name }, { "code", code }, { "site", new BsonDocument { { "id", siteId }, { "name", "site" } } },
        { "building_name", "Main" }, { "floor_name", "Ground" }
    };

    private static BsonDocument Asset(string siteId, string? zoneId, bool deleted = false)
    {
        var location = new BsonDocument("site_id", siteId);
        if (zoneId is not null)
        {
            location["zone_id"] = zoneId;
        }

        return new BsonDocument
        {
            { "client_id", Client }, { "is_deleted", deleted },
            { "location_assignment", new BsonDocument("location", location) }
        };
    }

    private static VerificationCampaignRequest Request(World world, List<string>? zones = null, int startIn = 1, int days = 2,
        string owner = "USR-1", string? status = null, string? reason = null, string name = "Riverside Plant – Warehouse cycle count") =>
        new(name, world.SiteId, "cycle count", zones ?? [world.ZoneA], ["Barcode", "rfid"], Today.AddDays(startIn), Today.AddDays(startIn + days),
            owner, "  Bring handhelds  ", status, reason);

    private static int StatusOf(IResult result) => ((IStatusCodeHttpResult)result).StatusCode ?? 200;

    private static T ValueOf<T>(IResult result) => (T)((IValueHttpResult)result).Value!;

    private static IDictionary<string, string[]> ErrorsOf(IResult result) =>
        ((ProblemHttpResult)result).ProblemDetails is Microsoft.AspNetCore.Http.HttpValidationProblemDetails details
            ? details.Errors
            : new Dictionary<string, string[]>();

    private static async Task<VerificationCampaignResponse> CreateAsync(World world, VerificationCampaignRequest request)
    {
        var result = await world.Service.CreateAsync(request, default);
        Assert.Equal(201, StatusOf(result));
        return ValueOf<VerificationCampaignResponse>(result);
    }

    [Fact]
    public async Task Create_checks_other_modules_and_snapshots_their_data()
    {
        var world = await SetUpAsync();

        var created = await CreateAsync(world, Request(world, ["RSP-A", world.ZoneB]));

        Assert.Equal($"PV-{DateTime.UtcNow.Year}-0001", created.CampaignNumber);
        Assert.Equal(VerificationCampaignStatus.Planned, created.Status);
        Assert.Equal("Riverside Plant", created.SiteName);
        Assert.Equal("RSP", created.SiteCode);
        Assert.Equal(VerificationScopes.CycleCount, created.Scope);
        Assert.Equal(["Barcode", "RFID"], created.ScanMethods);
        Assert.Equal("Aarav Mehta", created.Owner.Name);
        Assert.Equal("Operations", created.Owner.Department);
        Assert.Equal("Bring handhelds", created.Notes);
        Assert.False(created.WholeSite);
        // Zone A has 3 live assets (one tagged by zone code), Zone B 2.
        Assert.Equal(5, created.ExpectedAssets);
        Assert.Equal(3, created.Zones.Single(zone => zone.ZoneName == "Zone A").ExpectedAssets);
        Assert.Equal(2, created.Zones.Single(zone => zone.ZoneName == "Zone B").ExpectedAssets);
        Assert.Contains(world.Events.Events, e => e.Action == "Created" && e.EntityId == created.Id);

        var read = await world.Service.GetAsync(created.Id, default);
        Assert.Equal(created.CampaignNumber, ValueOf<VerificationCampaignResponse>(read).CampaignNumber);
    }

    [Fact]
    public async Task Whole_site_counts_every_live_asset_of_the_site()
    {
        var world = await SetUpAsync();

        var created = await CreateAsync(world, Request(world, []));

        Assert.True(created.WholeSite);
        Assert.Equal(6, created.ExpectedAssets);
    }

    [Fact]
    public async Task Create_rejects_references_the_other_modules_do_not_know()
    {
        var world = await SetUpAsync();

        var badSite = await world.Service.CreateAsync(Request(world) with { SiteId = "OLD" }, default);
        Assert.Equal(400, StatusOf(badSite));
        Assert.Contains("SiteId", ErrorsOf(badSite).Keys);

        var foreignZone = await world.Service.CreateAsync(Request(world, [world.ZoneA, world.OtherZone]), default);
        Assert.Equal(400, StatusOf(foreignZone));
        Assert.Contains("ZoneIds", ErrorsOf(foreignZone).Keys);

        var unknownOwner = await world.Service.CreateAsync(Request(world, owner: "nobody"), default);
        Assert.Contains("OwnerId", ErrorsOf(unknownOwner).Keys);

        var suspendedOwner = await world.Service.CreateAsync(Request(world, owner: "old"), default);
        Assert.Contains("OwnerId", ErrorsOf(suspendedOwner).Keys);

        var invalid = await world.Service.CreateAsync(
            new VerificationCampaignRequest("", world.SiteId, "Weekly", null, ["Laser"], Today.AddDays(3), Today.AddDays(1), "USR-1", null), default);
        var errors = ErrorsOf(invalid);
        Assert.Contains("CampaignName", errors.Keys);
        Assert.Contains("Scope", errors.Keys);
        Assert.Contains("ScanMethods", errors.Keys);
        Assert.Contains("EndDate", errors.Keys);

        var past = await world.Service.CreateAsync(Request(world, startIn: -5), default);
        Assert.Contains("StartDate", ErrorsOf(past).Keys);
    }

    [Fact]
    public async Task Overlapping_campaigns_may_not_share_zones()
    {
        var world = await SetUpAsync();
        var first = await CreateAsync(world, Request(world, [world.ZoneA], startIn: 1, days: 3));

        var clash = await world.Service.CreateAsync(Request(world, [world.ZoneA, world.ZoneB], startIn: 2, days: 3), default);
        Assert.Equal(409, StatusOf(clash));
        Assert.Contains(first.CampaignNumber, ErrorsOf(clash)["ZoneIds"][0]);

        var wholeSite = await world.Service.CreateAsync(Request(world, [], startIn: 3, days: 0), default);
        Assert.Equal(409, StatusOf(wholeSite));

        // Other zone, or later dates: fine.
        await CreateAsync(world, Request(world, [world.ZoneB], startIn: 2, days: 3));
        await CreateAsync(world, Request(world, [world.ZoneA], startIn: 10, days: 1));

        // A cancelled campaign frees its zones.
        var cancelled = await world.Service.UpdateAsync(first.Id,
            Request(world, [world.ZoneA], startIn: 1, days: 3, status: "Cancelled", reason: "Plant shutdown"), default);
        Assert.Equal(200, StatusOf(cancelled));
        await CreateAsync(world, Request(world, [world.ZoneA], startIn: 2, days: 1));
    }

    [Fact]
    public async Task Update_changes_fields_recounts_and_follows_the_status_flow()
    {
        var world = await SetUpAsync();
        var created = await CreateAsync(world, Request(world, [world.ZoneA]));

        var edited = await world.Service.UpdateAsync(created.Id,
            Request(world, [world.ZoneA, world.ZoneB], name: "Renamed") with { Scope = "Full Audit", ScanMethods = ["BLE"] }, default);
        Assert.Equal(200, StatusOf(edited));
        var after = ValueOf<VerificationCampaignResponse>(edited);
        Assert.Equal("Renamed", after.CampaignName);
        Assert.Equal(VerificationScopes.FullAudit, after.Scope);
        Assert.Equal(5, after.ExpectedAssets);
        Assert.Equal(created.CampaignNumber, after.CampaignNumber);

        var skip = await world.Service.UpdateAsync(created.Id, Request(world, [world.ZoneA, world.ZoneB], status: "Completed"), default);
        Assert.Equal(409, StatusOf(skip));

        var started = await world.Service.UpdateAsync(created.Id, Request(world, [world.ZoneA, world.ZoneB], status: "In Progress"), default);
        Assert.Equal(200, StatusOf(started));
        Assert.NotNull(ValueOf<VerificationCampaignResponse>(started).StartedAt);

        // Running: the zones are fixed, the end date and notes are not.
        var moveZones = await world.Service.UpdateAsync(created.Id, Request(world, [world.ZoneA]), default);
        Assert.Equal(400, StatusOf(moveZones));
        var extend = await world.Service.UpdateAsync(created.Id, Request(world, [world.ZoneA, world.ZoneB], days: 5), default);
        Assert.Equal(200, StatusOf(extend));

        var noReason = await world.Service.UpdateAsync(created.Id, Request(world, [world.ZoneA, world.ZoneB], days: 5, status: "Cancelled"), default);
        Assert.Contains("CancelReason", ErrorsOf(noReason).Keys);

        var done = await world.Service.UpdateAsync(created.Id, Request(world, [world.ZoneA, world.ZoneB], days: 5, status: "Completed"), default);
        Assert.Equal(VerificationCampaignStatus.Completed, ValueOf<VerificationCampaignResponse>(done).Status);

        var closed = await world.Service.UpdateAsync(created.Id, Request(world, [world.ZoneA, world.ZoneB], days: 5), default);
        Assert.Equal(409, StatusOf(closed));
    }

    [Fact]
    public async Task Delete_removes_planned_campaigns_only()
    {
        var world = await SetUpAsync();
        var planned = await CreateAsync(world, Request(world, [world.ZoneA]));
        var running = await CreateAsync(world, Request(world, [world.ZoneB]));
        await world.Service.UpdateAsync(running.Id, Request(world, [world.ZoneB], status: "In Progress"), default);

        Assert.Equal(409, StatusOf(await world.Service.DeleteAsync(running.Id, default)));
        Assert.Equal(204, StatusOf(await world.Service.DeleteAsync(planned.Id, default)));
        Assert.Equal(404, StatusOf(await world.Service.GetAsync(planned.Id, default)));
        Assert.Equal(404, StatusOf(await world.Service.DeleteAsync(planned.Id, default)));
        Assert.Equal(404, StatusOf(await world.Service.GetAsync("not-an-id", default)));

        var list = ValueOf<List<VerificationCampaignResponse>>(await world.Service.ListAsync(
            new VerificationCampaignFilter(null, null, null, null, null, null, null, null), default));
        Assert.Equal([running.Id], list.Select(item => item.Id));
    }

    [Fact]
    public async Task List_filters_and_options_read_the_other_modules()
    {
        var world = await SetUpAsync();
        await CreateAsync(world, Request(world, [world.ZoneA], name: "Alpha count"));
        await CreateAsync(world, Request(world, [world.ZoneB], startIn: 20, name: "Beta audit") with { Scope = "Spot Check" });

        async Task<List<VerificationCampaignResponse>> ListAsync(VerificationCampaignFilter filter) =>
            ValueOf<List<VerificationCampaignResponse>>(await world.Service.ListAsync(filter, default));

        Assert.Single(await ListAsync(new(null, null, null, "spot check", null, null, null, null)));
        Assert.Single(await ListAsync(new("alpha", null, null, null, null, null, null, null)));
        Assert.Single(await ListAsync(new("Zone B", null, null, null, null, null, null, null)));
        Assert.Equal(2, (await ListAsync(new(null, "planned", "RSP", null, "USR-1", null, null, null))).Count);
        Assert.Single(await ListAsync(new(null, null, null, null, null, Today.AddDays(10), null, null)));

        var sources = world.Service.Sources;
        var sites = await sources.GetSitesAsync(null, Client, 50);
        Assert.Equal(["Riverside Plant", "Tech Park Office"], sites.Select(site => site.Name));
        var site = (await sources.GetSiteAsync("rsp", Client))!;
        var zones = await sources.GetZonesAsync(site, Client);
        Assert.Equal([("Zone A", 3), ("Zone B", 2)], zones.Select(zone => (zone.Name, zone.AssetCount)));
        var owners = await sources.GetOwnersAsync(null, Client, 50);
        Assert.Equal(["Aarav Mehta"], owners.Select(owner => owner.Name));

        var expected = await world.Service.ExpectedAsync("RSP", [world.ZoneB], null, default);
        Assert.Equal(2, ValueOf<VerificationExpectedResponse>(expected).ExpectedAssets);
    }
}
