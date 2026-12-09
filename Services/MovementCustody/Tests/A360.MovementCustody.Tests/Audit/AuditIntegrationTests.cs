using A360.Asset.Domain.Entities;
using A360.Asset.Repository.Repositories;
using A360.MovementCustody.Api.Integration;
using A360.MovementCustody.Domain.Entities;
using A360.MovementCustody.Integration;
using A360.MovementCustody.Integration.Assets;
using A360.MovementCustody.Integration.Audit;
using A360.MovementCustody.Integration.Availability;
using A360.MovementCustody.Repository.Repositories;
using A360.MovementCustody.Tests.Infrastructure;
using A360.MovementCustody.Tests.SharedServices;
using A360.Repository.Sequences;
using MongoDB.Driver;

namespace A360.MovementCustody.Tests.Audit;

[Collection(MongoCollection.Name)]
public sealed class AuditIntegrationTests(MongoFixture mongo)
{
    private static readonly DateTime T0 = new(2026, 11, 2, 9, 0, 0, DateTimeKind.Utc);

    private sealed record World(
        IMongoDatabase Database, AuditMonitor Monitor, AssetAuditResultRepository Results, AssetCurrentLocationRepository Locations,
        MovementCustodyExceptionRepository Exceptions, RecordingEventLogger Events);

    private World Create(AuditIntegrationSettings? settings = null)
    {
        var database = mongo.NewDatabase();
        var locations = new AssetCurrentLocationRepository(database);
        var exceptions = new MovementCustodyExceptionRepository(database);
        var events = new RecordingEventLogger();
        var monitor = new AuditMonitor(database, new MongoAuditResultFeed(database), new MongoAssetCatalog(database), locations, exceptions,
            new NumberingService(database, new MongoSequenceGenerator(database)), events, settings ?? new AuditIntegrationSettings(),
            new ManualClock(new DateTimeOffset(T0.AddDays(1))));
        return new World(database, monitor, new AssetAuditResultRepository(database), locations, exceptions, events);
    }

    private static Task<AssetAuditResult> RecordAsync(World world, string asset, string result, DateTime verifiedAt, string? location = null,
        string audit = "aud-1", string reference = "AUD-2026-001") =>
        world.Results.RecordAsync(new AssetAuditResult
        {
            AuditId = audit, AuditReference = reference, AssetRegistrationId = asset, Result = result, VerifiedLocation = location,
            VerificationMethod = "Barcode", VerifiedBy = "auditor", VerifiedAt = verifiedAt, RecordedAt = DateTime.UtcNow
        });

    [Fact]
    public async Task A_found_result_sets_the_verified_location_once_and_never_over_a_newer_verification()
    {
        var world = Create();
        var asset = await Seed.AssetAsync(world.Database, "AR000961");
        await world.Results.CreateIndexesAsync();
        await RecordAsync(world, "AR000961", AssetAuditResultTypes.Found, T0, "Plant A / Store 2");

        Assert.Equal(new AuditSyncResult(1, 0, 0), await world.Monitor.SyncAsync(default));
        Assert.Equal(new AuditSyncResult(0, 0, 0), await world.Monitor.SyncAsync(default));  // each result once

        var location = await world.Locations.GetAsync(asset);
        Assert.Equal("Plant A / Store 2", location!.VerifiedLocation);
        Assert.Equal("Barcode", location.VerificationMethod);
        Assert.Equal(T0, location.VerifiedAt);
        Assert.Contains("AUD-2026-001", location.VerificationRemarks);

        // An audit result checked earlier than the stored verification does not replace it.
        await RecordAsync(world, "AR000961", AssetAuditResultTypes.Misplaced, T0.AddHours(-3), "Old yard", audit: "aud-0", reference: "AUD-2026-000");
        Assert.Equal(new AuditSyncResult(0, 0, 0), await world.Monitor.SyncAsync(default));
        Assert.Equal("Plant A / Store 2", (await world.Locations.GetAsync(asset))!.VerifiedLocation);
    }

    [Fact]
    public async Task A_missing_result_opens_one_exception_and_a_later_found_result_resolves_it()
    {
        var world = Create();
        var asset = await Seed.AssetAsync(world.Database, "AR000962", tag: "LAP-962");
        await world.Exceptions.CreateIndexesAsync();
        await RecordAsync(world, "AR000962", AssetAuditResultTypes.Missing, T0);
        await RecordAsync(world, "AR000962", AssetAuditResultTypes.Missing, T0.AddDays(1), audit: "aud-2", reference: "AUD-2026-002");

        Assert.Equal(new AuditSyncResult(0, 1, 0), await world.Monitor.SyncAsync(default));
        var open = Assert.Single(await world.Exceptions.SearchAsync(new MovementCustodyExceptionFilter(null, null, null, null)));
        Assert.Equal(MovementCustodyExceptionType.MissingAsset, open.ExceptionType);
        Assert.Equal(SourceModules.AuditCompliance, open.SourceModule);
        Assert.Equal(MovementCustodyExceptionSeverity.High, open.Severity);
        Assert.Equal(asset, open.AssetId);
        Assert.Equal(2, open.Occurrences);
        Assert.StartsWith("EXC-", open.ExceptionNumber);
        Assert.Null(await world.Locations.GetAsync(asset));  // missing sets no location

        await RecordAsync(world, "AR000962", AssetAuditResultTypes.Found, T0.AddDays(2), "IT room", audit: "aud-3", reference: "AUD-2026-003");
        Assert.Equal(new AuditSyncResult(1, 0, 1), await world.Monitor.SyncAsync(default));
        var resolved = Assert.Single(await world.Exceptions.SearchAsync(new MovementCustodyExceptionFilter(null, null, null, null)));
        Assert.Equal(MovementCustodyExceptionStatus.Resolved, resolved.Status);
        Assert.False(resolved.Active);
        Assert.Contains("Found in audit AUD-2026-003 at IT room", resolved.Resolution);
        Assert.Equal(AuditMonitor.Actor, resolved.ResolvedBy);
    }

    [Fact]
    public async Task Re_recording_an_asset_in_the_same_audit_replaces_its_result_and_is_applied_again()
    {
        var world = Create();
        var asset = await Seed.AssetAsync(world.Database, "AR000963");
        await world.Results.CreateIndexesAsync();
        await RecordAsync(world, "AR000963", AssetAuditResultTypes.Missing, T0);
        Assert.Equal(1, (await world.Monitor.SyncAsync(default)).MissingRaised);

        await RecordAsync(world, "AR000963", AssetAuditResultTypes.Found, T0.AddHours(2), "Bay 4");  // same audit: corrected
        Assert.Single(await world.Results.GetByAuditAsync("aud-1"));
        Assert.Equal(0, await world.Results.CountDiscrepanciesAsync("aud-1"));

        Assert.Equal(new AuditSyncResult(1, 0, 1), await world.Monitor.SyncAsync(default));
        Assert.Equal("Bay 4", (await world.Locations.GetAsync(asset))!.VerifiedLocation);
    }

    [Fact]
    public async Task Missing_exceptions_can_be_switched_off()
    {
        var world = Create(new AuditIntegrationSettings { RaiseMissingExceptions = false });
        await Seed.AssetAsync(world.Database, "AR000964");
        await RecordAsync(world, "AR000964", AssetAuditResultTypes.Missing, T0);
        Assert.Equal(new AuditSyncResult(0, 0, 0), await world.Monitor.SyncAsync(default));
        Assert.Empty(await world.Exceptions.SearchAsync(new MovementCustodyExceptionFilter(null, null, null, null)));
    }

    private static ComplianceRule Rule(IMongoDatabase database, AuditIntegrationSettings? settings = null) =>
        new(new MongoComplianceHoldReader(database, new ManualClock(new DateTimeOffset(T0))), new MongoAssetCatalog(database),
            settings ?? new AuditIntegrationSettings());

    private static Task<AssetComplianceHold> HoldAsync(IMongoDatabase database, string asset, List<string>? operations = null,
        DateTime? from = null, DateTime? until = null, bool active = true) =>
        new AssetComplianceHoldRepository(database).CreateAsync(new AssetComplianceHold
        {
            HoldNumber = "HLD-000001", AssetRegistrationId = asset, HoldType = ComplianceHoldTypes.LegalHold, Reason = "Evidence in claim 42",
            BlockedOperations = operations ?? [], From = from ?? T0.AddDays(-1), Until = until, Active = active
        });

    [Fact]
    public async Task An_active_compliance_hold_blocks_the_operations_it_lists_in_its_period()
    {
        var database = mongo.NewDatabase();
        var asset = await Seed.AssetAsync(database, "AR000965");
        await HoldAsync(database, "ar000965", ["Movement"], until: T0.AddDays(10));

        var block = Assert.Single(await Rule(database).CheckAsync(new AvailabilityRequest(AvailabilityOperation.Movement, [asset], T0, T0.AddHours(2)), default));
        Assert.Equal(SourceModules.AuditCompliance, block.Source);
        Assert.Equal("HLD-000001", block.Reference);
        Assert.Contains("legal hold HLD-000001: Evidence in claim 42", block.Reason);

        Assert.Empty(await Rule(database).CheckAsync(new AvailabilityRequest(AvailabilityOperation.CheckOut, [asset], T0, T0.AddHours(2)), default));
        Assert.Empty(await Rule(database).CheckAsync(new AvailabilityRequest(AvailabilityOperation.Movement, [asset], T0.AddDays(11), T0.AddDays(12)), default));
        Assert.Empty(await Rule(database, new AuditIntegrationSettings { EnforceComplianceHolds = false })
            .CheckAsync(new AvailabilityRequest(AvailabilityOperation.Movement, [asset], T0, T0.AddHours(2)), default));
    }

    [Fact]
    public async Task A_hold_with_no_operations_blocks_everything_and_released_or_ended_holds_block_nothing()
    {
        var database = mongo.NewDatabase();
        var held = await Seed.AssetAsync(database, "AR000966");
        var released = await Seed.AssetAsync(database, "AR000967");
        var ended = await Seed.AssetAsync(database, "AR000968");
        await HoldAsync(database, "AR000966");
        await HoldAsync(database, "AR000967", active: false);
        await HoldAsync(database, "AR000968", from: T0.AddDays(-5), until: T0.AddDays(-1));

        foreach (var operation in new[] { AvailabilityOperation.CheckOut, AvailabilityOperation.Reservation, AvailabilityOperation.Movement })
        {
            var blocks = await Rule(database).CheckAsync(new AvailabilityRequest(operation, [held, released, ended], T0, T0.AddDays(1)), default);
            Assert.Equal(held, Assert.Single(blocks).AssetId);
        }
    }
}
