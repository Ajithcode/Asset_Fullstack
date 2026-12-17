using A360.SharedPlatform.Tests.Infrastructure;
using MongoDB.Driver;
using static A360.SharedPlatform.Tests.RbacSecurityEngine.RbacEngineHarness;

namespace A360.SharedPlatform.Tests.RbacSecurityEngine;

/// <summary>Module Access decisions and the audit hash, without a database.</summary>
public sealed class RbacAccessRuleTests
{
    private static readonly RbacModule Maintenance = new() { Key = "maintenance", Name = "Maintenance", Actions = ["view", "create", "edit", "delete", "approve"] };

    private static readonly RbacRole Planner = new()
    {
        Code = "PLANNER", Status = RbacRoleStatus.Active,
        Permissions = [new RbacPermission { ModuleKey = "maintenance", Actions = ["view", "edit"], Scope = RbacScopes.Site }, new RbacPermission { ModuleKey = "maintenance", Actions = ["approve"], Scope = RbacScopes.Own }]
    };

    private static readonly Dictionary<string, RbacRole> Roles = new()
    {
        ["PLANNER"] = Planner,
        ["ADMIN"] = new RbacRole { Code = "ADMIN", Status = RbacRoleStatus.Active, FullAccess = true },
        ["OLD"] = new RbacRole { Code = "OLD", Status = RbacRoleStatus.Inactive, FullAccess = true }
    };

    private static RbacUser User(params string[] roles) => new()
    {
        Id = "u1", UserName = "pat", Email = "pat@acme.test", Number = "USR-00001", Status = RbacUserStatus.Active, RoleCodes = [.. roles], SiteIds = ["SITE-N"]
    };

    private static RbacAccessDecision Decide(RbacUser? user, string action, string? site = null, string? owner = null, bool enabled = true) =>
        RbacAccessEvaluator.Decide(user, Roles, Maintenance, enabled, action, site, owner, T0);

    [Fact]
    public void Scopes_decide_on_a_record_and_the_widest_is_reported_without_one()
    {
        Assert.True(Decide(User("PLANNER"), "edit", "SITE-N").Allowed);
        var otherSite = Decide(User("PLANNER"), "edit", "SITE-S");
        Assert.False(otherSite.Allowed);
        Assert.Contains("only on their sites", otherSite.Reason);
        Assert.Equal((true, RbacScopes.Site), (Decide(User("PLANNER"), "edit").Allowed, Decide(User("PLANNER"), "edit").Scope));   // no record: may edit somewhere
        Assert.True(Decide(User("PLANNER"), "approve", owner: "PAT@acme.test").Allowed);
        Assert.False(Decide(User("PLANNER"), "approve", owner: "sam").Allowed);
        Assert.False(Decide(User("PLANNER"), "delete").Allowed);
        Assert.Equal(["PLANNER"], Decide(User("PLANNER"), "view", "SITE-N").GrantedBy);
    }

    [Fact]
    public void Full_access_disabled_modules_inactive_roles_and_blocked_users()
    {
        Assert.Equal((true, RbacScopes.All), (Decide(User("ADMIN"), "delete").Allowed, Decide(User("ADMIN"), "delete").Scope));
        Assert.False(Decide(User("ADMIN"), "delete", enabled: false).Allowed);              // a disabled module stops even administrators
        Assert.False(Decide(User("ADMIN"), "fly").Allowed);                                // not an action of the module
        Assert.False(Decide(User("OLD"), "view").Allowed);                                 // an inactive role grants nothing
        Assert.False(Decide(null, "view").Allowed);

        var locked = User("ADMIN");
        locked.Status = RbacUserStatus.Locked;
        locked.LockReason = "Left the company";
        Assert.Equal("pat is locked: Left the company", Decide(locked, "view").Reason);

        var contractor = User("ADMIN");
        contractor.ValidUntil = T0;
        Assert.Contains("access ended", Decide(contractor, "view").Reason);
        contractor.ValidUntil = null;
        contractor.ValidFrom = T0.AddDays(1);
        Assert.Contains("access starts", Decide(contractor, "view").Reason);
    }

    [Fact]
    public void Effective_access_and_conflicts()
    {
        var effective = RbacAccessEvaluator.Effective([Planner], [(Maintenance, true)]).Single();
        Assert.Equal(new Dictionary<string, string> { ["view"] = "Site", ["edit"] = "Site", ["approve"] = "Own" }, effective.Actions);
        Assert.Empty(RbacAccessEvaluator.Effective([Planner], [(Maintenance, false)]).Single().Actions);

        var a = new RbacRole { Code = "A", ConflictingRoleCodes = ["b"] };
        var b = new RbacRole { Code = "B" };
        Assert.Equal([("A", "B")], RbacAccessEvaluator.Conflicts([b, a]));
        Assert.Empty(RbacAccessEvaluator.Conflicts([a, new RbacRole { Code = "C" }]));
    }

    [Fact]
    public void The_hash_covers_every_field_and_the_previous_entry()
    {
        var entry = new RbacAuditEntry { Chain = "acme", Sequence = 1, At = T0, Actor = "ada", Category = "User", Action = "Created", PreviousHash = RbacAuditTrail.Genesis };
        var hash = RbacAuditTrail.HashOf(entry);
        Assert.Equal(64, hash.Length);
        entry.Details = "x";
        Assert.NotEqual(hash, RbacAuditTrail.HashOf(entry));
        entry.Details = null;
        entry.PreviousHash = hash;
        Assert.NotEqual(hash, RbacAuditTrail.HashOf(entry));
    }
}

[Collection(MongoCollection.Name)]
public sealed class RbacEngineTests(MongoFixture mongo)
{
    [Fact]
    public async Task The_standard_catalogue_is_seeded_once_and_system_roles_work()
    {
        var engine = await CreateAsync(mongo);
        await RbacStandardCatalogue.SeedAsync(engine.Modules, engine.Roles, default);   // again: nothing doubles

        var modules = await engine.Modules.SearchAsync(Client, null, null);
        Assert.Equal(RbacStandardCatalogue.Modules.Length + RbacStandardCatalogue.SubModules.Length, modules.Count);
        Assert.Equal("dashboard", modules[0].Key);
        var roles = await engine.Roles.SearchAsync(Client, null, null, null);
        Assert.Equal(["ADMIN", "AUDITOR", "VIEWER"], roles.Select(r => r.Code).Order());
        Assert.All(roles, r => Assert.True(r.IsSystem));

        await engine.UserAsync("ivy", "AUDITOR");
        await engine.UserAsync("vic", "viewer");                                          // role codes ignore case
        Assert.True((await engine.CheckAsync("ivy", "contracts-erp", "export")).Allowed);
        Assert.False((await engine.CheckAsync("ivy", "contracts-erp", "edit")).Allowed);
        Assert.True((await engine.CheckAsync("vic@acme.test", "asset-management", "view", siteId: "SITE-N")).Allowed);
        Assert.False((await engine.CheckAsync("vic", "asset-management", "view", siteId: "SITE-S")).Allowed);
    }

    [Fact]
    public async Task Users_are_unique_roles_must_exist_and_separation_of_duties_holds()
    {
        var engine = await CreateAsync(mongo);
        await engine.PlannerRoleAsync();
        await engine.ApproverRoleAsync();
        var pat = await engine.UserAsync("pat", "PLANNER");
        Assert.StartsWith("USR-", pat.Number);

        var duplicate = await Assert.ThrowsAsync<RbacValidationException>(() => engine.UserAsync("PAT"));
        Assert.Contains("UserName", duplicate.Errors.Keys);
        Assert.Contains("Email", duplicate.Errors.Keys);
        var unknown = await Assert.ThrowsAsync<RbacValidationException>(() => engine.UserAsync("sam", "GHOST"));
        Assert.Contains("There is no role GHOST", unknown.Errors["RoleCodes"]);

        var both = await Assert.ThrowsAsync<RbacValidationException>(() => engine.UserService.AssignRolesAsync(pat.Id, ["PLANNER", "approver"], Client, Admin, default));
        Assert.Contains("APPROVER and PLANNER may not be held together (separation of duties)", both.Errors["RoleCodes"]);

        engine.Clock.Now = T0.AddMinutes(5);
        var moved = await engine.UserService.AssignRolesAsync(pat.Id, ["approver"], Client, Admin, default);
        Assert.Equal(["APPROVER"], moved.RoleCodes);
        var assigned = Assert.Single(await engine.AuditAsync("RolesAssigned"));
        Assert.Equal(("Roles", "PLANNER", "APPROVER"), (assigned.Changes[0].Field, assigned.Changes[0].Before, assigned.Changes[0].After));
        Assert.Equal(("ada.admin", "10.0.0.5", T0.AddMinutes(5)), (assigned.Actor, assigned.IpAddress, assigned.At));
    }

    [Fact]
    public async Task A_locked_user_is_denied_with_the_reason_and_the_denial_is_audited()
    {
        var engine = await CreateAsync(mongo);
        await engine.PlannerRoleAsync();
        var pat = await engine.UserAsync("pat", "PLANNER");
        Assert.True((await engine.CheckAsync("pat", "maintenance", "edit", "SITE-N")).Allowed);
        Assert.Equal(T0, (await engine.Users.GetByIdAsync(pat.Id))!.LastAccessAt);

        await engine.UserService.LockAsync(pat.Id, "Suspicious sign-ins", Client, Admin, default);
        var denied = await engine.CheckAsync("pat", "maintenance", "edit", "SITE-N");
        Assert.Equal((false, "pat is locked: Suspicious sign-ins"), (denied.Allowed, denied.Reason));
        var entry = Assert.Single(await engine.AuditAsync("AccessDenied"));
        Assert.Equal((RbacAuditCategories.Access, RbacAuditOutcomes.Denied, "maintenance"), (entry.Category, entry.Outcome, entry.Module));
        Assert.Contains("site SITE-N", entry.Details);

        await Assert.ThrowsAsync<PlatformException>(() => engine.UserService.LockAsync(pat.Id, "again", Client, Admin, default));
        await engine.UserService.UnlockAsync(pat.Id, "Verified", Client, Admin, default);
        Assert.True((await engine.CheckAsync("pat", "maintenance", "edit", "SITE-N")).Allowed);
        Assert.Single(await engine.AuditAsync("AccessDenied"));                            // granted checks aren't audited by default
    }

    [Fact]
    public async Task The_last_active_administrator_cant_be_locked_demoted_or_removed()
    {
        var engine = await CreateAsync(mongo);
        var ada = await engine.UserAsync("ada", "ADMIN");

        var lockLast = await Assert.ThrowsAsync<PlatformException>(() => engine.UserService.LockAsync(ada.Id, "test", Client, Admin, default));
        Assert.Equal(409, lockLast.StatusCode);
        await Assert.ThrowsAsync<PlatformException>(() => engine.UserService.AssignRolesAsync(ada.Id, ["VIEWER"], Client, Admin, default));
        await Assert.ThrowsAsync<PlatformException>(() => engine.UserService.DeleteAsync(ada.Id, Client, Admin, default));
        Assert.Equal(RbacUserStatus.Active, (await engine.Users.GetByIdAsync(ada.Id))!.Status);

        await engine.UserAsync("bob", "ADMIN");
        await engine.UserService.LockAsync(ada.Id, "On leave", Client, Admin, default);   // bob is still an administrator
        Assert.Equal(RbacUserStatus.Locked, (await engine.Users.GetByIdAsync(ada.Id))!.Status);
    }

    [Fact]
    public async Task A_module_switched_off_for_a_client_grants_nothing_there()
    {
        var engine = await CreateAsync(mongo);
        await engine.UserAsync("ada", "ADMIN");
        var wip = (await engine.Modules.GetByKeyAsync("wip-operations", Client))!;

        await engine.Modules.SetEnabledForClientAsync(Client, wip.Key, false, "ada", T0);
        Assert.Equal("WIP / Operations is disabled.", (await engine.CheckAsync("ada", "wip-operations", "view")).Reason);
        Assert.True(await engine.Access.IsEnabledAsync(wip, "other-client", default));    // only this client switched it off

        var effective = await engine.Access.EffectiveAsync((await engine.Users.FindAsync("ada", Client))!, Client, default);
        Assert.False(effective.Single(m => m.ModuleKey == "wip-operations").Enabled);
        Assert.True(effective.Single(m => m.ModuleKey == "maintenance").FullAccess);

        await engine.Modules.SetEnabledForClientAsync(Client, wip.Key, true, "ada", T0);
        Assert.True((await engine.CheckAsync("ada", "wip-operations", "view")).Allowed);
    }

    [Fact]
    public async Task The_audit_chain_verifies_and_shows_changed_or_missing_entries()
    {
        var engine = await CreateAsync(mongo);
        await engine.PlannerRoleAsync();
        var pat = await engine.UserAsync("pat", "PLANNER");
        await engine.UserService.LockAsync(pat.Id, "test", Client, Admin, default);
        await engine.CheckAsync("pat", "maintenance", "view");
        await engine.UserService.UnlockAsync(pat.Id, null, Client, Admin, default);

        var intact = await engine.Trail.VerifyAsync(Client, default);
        Assert.Equal(new RbacChainVerification(true, 4, null, null), intact);

        var log = engine.Database.GetCollection<RbacAuditEntry>(RbacAuditRepository.CollectionName);
        await log.UpdateOneAsync(e => e.Chain == Client && e.Sequence == 2, Builders<RbacAuditEntry>.Update.Set(e => e.Details, "nothing to see"));
        var changed = await engine.Trail.VerifyAsync(Client, default);
        Assert.Equal((false, 2L), (changed.Valid, changed.BrokenAtSequence));
        Assert.Contains("changed", changed.Problem);

        await log.DeleteOneAsync(e => e.Chain == Client && e.Sequence == 2);
        var missing = await engine.Trail.VerifyAsync(Client, default);
        Assert.Equal((false, 2L, "Entry 2 is missing."), (missing.Valid, missing.BrokenAtSequence, missing.Problem));
    }

    [Fact]
    public async Task Writers_at_the_same_time_extend_one_chain_without_gaps()
    {
        var engine = await CreateAsync(mongo);
        await Task.WhenAll(Enumerable.Range(1, 20).Select(i =>
            engine.Trail.RecordAsync(Admin, Client, new RbacAuditRecord(RbacAuditCategories.External, $"Event{i}", Module: "maintenance"), default)));

        var entries = await engine.AuditAsync();
        Assert.Equal(Enumerable.Range(1, 20).Select(i => (long)i), entries.Select(e => e.Sequence));
        Assert.True((await engine.Trail.VerifyAsync(Client, default)).Valid);
        Assert.Equal(0, (await engine.Trail.VerifyAsync("other-client", default)).Entries);   // chains are per client
    }

    [Fact]
    public void Exported_cells_cant_run_as_formulas()
    {
        var csv = RbacAuditEndpoints.Csv([new RbacAuditEntry
        {
            Sequence = 1, At = T0, Actor = "=HYPERLINK(\"x\")", Category = "User", Action = "Updated", Outcome = "Success",
            Changes = [new RbacAuditChange { Field = "Name", Before = "a", After = "b" }]
        }]);
        Assert.Contains("\"'=HYPERLINK(\"\"x\"\")\"", csv);
        Assert.Contains("Name: a → b", csv);
    }
}
