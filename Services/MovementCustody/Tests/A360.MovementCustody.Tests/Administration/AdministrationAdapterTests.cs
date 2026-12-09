using A360.Domain.MasterData;
using A360.Domain.Policies;
using A360.MovementCustody.Integration.Administration;
using A360.MovementCustody.Integration.Assets;
using A360.MovementCustody.Integration.Availability;
using A360.MovementCustody.Tests.Infrastructure;
using A360.Repository.Sequences;
using Microsoft.Extensions.Logging.Abstractions;
using MongoDB.Driver;

namespace A360.MovementCustody.Tests.Administration;

[Collection(MongoCollection.Name)]
public sealed class AdministrationAdapterTests(MongoFixture mongo)
{
    private static readonly DateTime Now = DateTime.UtcNow;

    // ------------------------------------------------------------------ policies

    [Fact]
    public async Task Policy_provider_skips_inactive_expired_future_and_other_client_policies()
    {
        var database = mongo.NewDatabase();
        var type = MovementCustodyPolicyTypes.CheckOut;
        await SeedAdministration.PolicyAsync(database, type, PolicyScopeLevels.Company, null, new() { MaxDurationHours = 1 }, "inactive", status: "Inactive");
        await SeedAdministration.PolicyAsync(database, type, PolicyScopeLevels.Company, null, new() { MaxDurationHours = 2 }, "expired", effectiveTo: Now.AddDays(-1));
        await SeedAdministration.PolicyAsync(database, type, PolicyScopeLevels.Company, null, new() { MaxDurationHours = 3 }, "future", effectiveFrom: Now.AddDays(5));
        await SeedAdministration.PolicyAsync(database, type, PolicyScopeLevels.Company, null, new() { MaxDurationHours = 4 }, "other client", clientId: "C2");
        await SeedAdministration.PolicyAsync(database, type, PolicyScopeLevels.Company, null, new() { MaxDurationHours = 48 }, "live", effectiveFrom: Now.AddDays(-1));

        var set = await new MongoPolicyProvider(database).LoadAsync(type, "C1");

        var resolved = set.Resolve(PolicySubject.Company);
        Assert.Equal(48, resolved.Rules.MaxDurationHours);
        Assert.Equal(["live"], resolved.Applied.Select(source => source.PolicyName));
    }

    [Fact]
    public async Task Policy_set_resolves_an_asset_by_its_site_category_and_registration_id()
    {
        var database = mongo.NewDatabase();
        var id = await Seed.AssetAsync(database, "AR000001", siteId: "SITE-1");
        var type = MovementCustodyPolicyTypes.CheckOut;
        await SeedAdministration.PolicyAsync(database, type, PolicyScopeLevels.Site, "SITE-1", new() { MaxDurationHours = 48 }, "site");
        await SeedAdministration.PolicyAsync(database, type, PolicyScopeLevels.Asset, "AR000001", new() { AllowedCustodianTypes = ["Employee"] }, "asset");

        var asset = (await new MongoAssetCatalog(database).GetAsync(id))!;
        var policy = (await new MongoPolicyProvider(database).LoadAsync(type, null)).For(asset);

        Assert.Equal("SITE-1", asset.SiteId);
        Assert.Equal(48, policy.Rules.MaxDurationHours);
        Assert.Equal(["Employee"], policy.Rules.AllowedCustodianTypes);
    }

    // ------------------------------------------------------------------ policy rule through the guard

    private async Task<(AvailabilityGuard Guard, IMongoDatabase Database)> GuardAsync()
    {
        var database = mongo.NewDatabase();
        await database.CreateCollectionAsync(AvailabilityGuard.LockCollection);
        var catalog = new MongoAssetCatalog(database);
        var guard = new AvailabilityGuard(mongo.Client, database,
            [new AssetLifecycleRule(catalog), new PolicyRule(new MongoPolicyProvider(database), catalog)],
            new AvailabilityGuardSettings(), NullLogger<AvailabilityGuard>.Instance);
        return (guard, database);
    }

    [Fact]
    public async Task Check_out_longer_than_the_category_maximum_is_blocked_and_nothing_is_saved()
    {
        var (guard, database) = await GuardAsync();
        var id = await Seed.AssetAsync(database, "AR000010");
        await SeedAdministration.PolicyAsync(database, MovementCustodyPolicyTypes.CheckOut, PolicyScopeLevels.Category, "Tools",
            new() { MaxDurationHours = 24 }, "Tools: 1 day");

        var saved = false;
        var blocked = await Assert.ThrowsAsync<AvailabilityBlockedException>(() => guard.SaveAsync(
            new AvailabilityRequest(AvailabilityOperation.CheckOut, [id], Now, Now.AddHours(30)),
            _ => { saved = true; return Task.FromResult(true); }));

        Assert.False(saved);
        var block = Assert.Single(blocked.Blocks);
        Assert.Equal("Administration", block.Source);
        Assert.Equal("Tools: 1 day", block.Reference);

        // Within the limit it goes through.
        Assert.True(await guard.SaveAsync(
            new AvailabilityRequest(AvailabilityOperation.CheckOut, [id], Now, Now.AddHours(20)),
            _ => Task.FromResult(true)));
    }

    [Fact]
    public async Task Check_out_to_a_custodian_type_the_policy_does_not_allow_is_blocked()
    {
        var (guard, database) = await GuardAsync();
        var id = await Seed.AssetAsync(database, "AR000011");
        await SeedAdministration.PolicyAsync(database, MovementCustodyPolicyTypes.CheckOut, PolicyScopeLevels.Company, null,
            new() { AllowedCustodianTypes = ["Employee", "Department"] });

        var blocked = await Assert.ThrowsAsync<AvailabilityBlockedException>(() => guard.SaveAsync(
            new AvailabilityRequest(AvailabilityOperation.CheckOut, [id], Now, Now.AddHours(2), CustodianType: "Vendor"),
            _ => Task.FromResult(true)));

        Assert.Contains("Vendor", Assert.Single(blocked.Blocks).Reason);
    }

    [Fact]
    public async Task Movement_type_not_allowed_for_the_asset_is_blocked_but_allowed_type_passes()
    {
        var (guard, database) = await GuardAsync();
        var id = await Seed.AssetAsync(database, "AR000012", siteId: "SITE-9");
        await SeedAdministration.PolicyAsync(database, MovementCustodyPolicyTypes.Movement, PolicyScopeLevels.Site, "SITE-9",
            new() { AllowedMovementTypes = ["Transfer"] });

        await Assert.ThrowsAsync<AvailabilityBlockedException>(() => guard.SaveAsync(
            new AvailabilityRequest(AvailabilityOperation.Movement, [id], Now, Now.AddHours(1),
                MovementTypeByAsset: new Dictionary<string, string> { [id] = "Disposal" }),
            _ => Task.FromResult(true)));

        Assert.True(await guard.SaveAsync(
            new AvailabilityRequest(AvailabilityOperation.Movement, [id], Now, Now.AddHours(1),
                MovementTypeByAsset: new Dictionary<string, string> { [id] = "transfer" }),
            _ => Task.FromResult(true)));
    }

    [Fact]
    public async Task Reservation_is_blocked_when_not_allowed_or_booked_too_far_ahead()
    {
        var (guard, database) = await GuardAsync();
        var shared = await Seed.AssetAsync(database, "AR000013");
        var locked = await Seed.AssetAsync(database, "AR000014");
        await SeedAdministration.PolicyAsync(database, MovementCustodyPolicyTypes.Reservation, PolicyScopeLevels.Company, null, new() { MaxAdvanceDays = 30 });
        await SeedAdministration.PolicyAsync(database, MovementCustodyPolicyTypes.Reservation, PolicyScopeLevels.Asset, "AR000014", new() { Allowed = false });

        var blocked = await Assert.ThrowsAsync<AvailabilityBlockedException>(() => guard.SaveAsync(
            new AvailabilityRequest(AvailabilityOperation.Reservation, [shared, locked], Now.AddDays(60), Now.AddDays(61)),
            _ => Task.FromResult(true)));

        Assert.Contains(blocked.Blocks, block => block.AssetId == shared && block.Reason.Contains("30 days"));
        Assert.Contains(blocked.Blocks, block => block.AssetId == locked && block.Reason.Contains("not allowed"));
    }

    // ------------------------------------------------------------------ pick lists

    [Fact]
    public async Task Master_lists_fall_back_to_built_in_values_until_master_data_has_entries()
    {
        var database = mongo.NewDatabase();
        var lists = new MongoMasterListProvider(database);

        var builtIn = await lists.GetAsync(MasterList.CustodyTypes, null);
        Assert.Equal(["Permanent", "Temporary", "Field Use", "Loan"], builtIn.Select(item => item.Name));

        await SeedAdministration.LookupAsync(database, MovementCustodyLookupLists.CustodyTypes, "CT-SHIFT", "Shift", 2);
        await SeedAdministration.LookupAsync(database, MovementCustodyLookupLists.CustodyTypes, "CT-PERM", "Permanent", 1);
        await SeedAdministration.LookupAsync(database, MovementCustodyLookupLists.CustodyTypes, "CT-OLD", "Retired type", 0, status: "Inactive");
        await SeedAdministration.LookupAsync(database, MovementCustodyLookupLists.CustodyTypes, "CT-C2", "Other client", 0, clientId: "C2");

        var items = await lists.GetAsync(MasterList.CustodyTypes, "C1");
        Assert.Equal(["Permanent", "Shift"], items.Select(item => item.Name));
    }

    [Fact]
    public async Task Movement_type_is_found_by_code_or_name_and_reason_codes_filter_by_use()
    {
        var database = mongo.NewDatabase();
        var lists = new MongoMasterListProvider(database);
        await SeedAdministration.LookupAsync(database, MovementCustodyLookupLists.MovementTypes, "MT-TRANSFER", "Transfer");
        await SeedAdministration.LookupAsync(database, MovementCustodyLookupLists.ReasonCodes, "RC-DAMAGE", "Damaged", 0, "Active", null, "Check-In");
        await SeedAdministration.LookupAsync(database, MovementCustodyLookupLists.ReasonCodes, "RC-PROJECT", "Project need", 0, "Active", null, "Movement");
        await SeedAdministration.LookupAsync(database, MovementCustodyLookupLists.ReasonCodes, "RC-OTHER", "Other");

        Assert.NotNull(await lists.FindAsync(MasterList.MovementTypes, "mt-transfer", null));
        Assert.NotNull(await lists.FindAsync(MasterList.MovementTypes, "Transfer", null));
        Assert.Null(await lists.FindAsync(MasterList.MovementTypes, "Teleport", null));

        var forCheckIn = await lists.GetAsync(MasterList.ReasonCodes, null, "Check-In");
        Assert.Equal(["Damaged", "Other"], forCheckIn.Select(item => item.Name).Order());
    }

    // ------------------------------------------------------------------ numbering

    [Fact]
    public async Task Numbering_keeps_the_existing_counter_and_format_without_a_sequence()
    {
        var database = mongo.NewDatabase();
        var numbering = new NumberingService(database, new MongoSequenceGenerator(database));
        var fallback = new NumberingDefault("check_out_number_2026", next => $"CO-2026-{next:D4}");

        Assert.Equal("CO-2026-0001", await numbering.NextAsync("Movement & Custody", "Check-Out", fallback, null));
        Assert.Equal("CO-2026-0002", await numbering.NextAsync("Movement & Custody", "Check-Out", fallback, null));
    }

    [Fact]
    public async Task Numbering_uses_the_clients_sequence_with_yearly_reset_before_a_shared_one()
    {
        var database = mongo.NewDatabase();
        var sequences = database.GetCollection<MongoDB.Bson.BsonDocument>(NumberingService.SequencesCollection);
        MongoDB.Bson.BsonDocument Sequence(string id, string prefix, object client) => new()
        {
            { "sequence_id", id }, { "module", "Movement & Custody" }, { "record_type", "Check-Out" },
            { "prefix", prefix }, { "separator", "/" }, { "number_length", 5 }, { "start_number", 100 }, { "increment_by", 10 },
            { "reset_frequency", "Yearly" }, { "status", "Active" }, { "is_deleted", false },
            { "client_id", MongoDB.Bson.BsonValue.Create(client) }
        };
        await sequences.InsertOneAsync(Sequence("SEQ-SHARED", "CHK", MongoDB.Bson.BsonNull.Value));
        await sequences.InsertOneAsync(Sequence("SEQ-C1", "C1CO", "C1"));

        var year = 2027;
        var numbering = new NumberingService(database, new MongoSequenceGenerator(database), () => new DateTime(year, 3, 1));
        var fallback = new NumberingDefault("unused", next => "unused");

        Assert.Equal("C1CO/2027/00100", await numbering.NextAsync("movement & custody", "check-out", fallback, "C1"));
        Assert.Equal("C1CO/2027/00110", await numbering.NextAsync("Movement & Custody", "Check-Out", fallback, "C1"));
        Assert.Equal("CHK/2027/00100", await numbering.NextAsync("Movement & Custody", "Check-Out", fallback, "C9"));

        year = 2028;
        Assert.Equal("C1CO/2028/00100", await numbering.NextAsync("Movement & Custody", "Check-Out", fallback, "C1"));
    }
}
