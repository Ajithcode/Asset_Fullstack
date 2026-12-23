using A360.SharedPlatform.Tests.Infrastructure;
using MongoDB.Bson;
using static A360.SharedPlatform.Tests.RbacSecurityEngine.RbacEngineHarness;

namespace A360.SharedPlatform.Tests.RbacSecurityEngine;

/// <summary>What the four RBAC screens need beyond the engine's first version.</summary>
[Collection(MongoCollection.Name)]
public sealed class RbacScreenGapsTests(MongoFixture mongo)
{
    private sealed class Notes : IRbacPrivilegeNotifier
    {
        public List<string> Titles { get; } = [];

        public Task ChangedAsync(string? clientId, string? tenantId, string title, string message, string reference, CancellationToken cancellationToken)
        {
            Titles.Add(title);
            return Task.CompletedTask;
        }
    }

    private static RbacPermission Row(string module, params string[] actions) => new() { ModuleKey = module, Actions = [.. actions] };

    private static Task<RbacRole> NewRoleAsync(RbacEngineHarness h, string name, params RbacPermission[] permissions) =>
        h.RoleService.CreateAsync(SaveRbacRoleRequest.From(new RbacRole { Name = name, Status = RbacRoleStatus.Active }) with { Code = null, Permissions = [.. permissions] }, RoleAdmin, default);

    private static Task<RbacSecuritySettings> SecurityAsync(RbacEngineHarness h, SaveRbacSecuritySettingsRequest request) =>
        h.SecurityService.SaveSecurityAsync(request, Client, Admin, default);

    private static SaveRbacSecuritySettingsRequest Security(List<string>? networks = null, bool? devices = null, bool? mask = null, int? keep = null) =>
        new(null, null, null, null, null, networks, devices, null, mask, keep);

    [Fact]
    public async Task Import_adds_what_it_can_and_says_why_not()
    {
        var h = await CreateAsync(mongo);
        var results = await h.UserService.ImportAsync(
        [
            new RbacImportRow("ravi.k", "Ravi K", "ravi@acme.test", "Security", "administrator"),    // by name, whatever the case
            new RbacImportRow("mina.s", null, "mina@acme.test", null, null),                          // no role: Viewer
            new RbacImportRow("ravi.k", "Again", "other@acme.test", null, "VIEWER"),
            new RbacImportRow("lee.p", "Lee", "lee@acme.test", null, "Wizard"),
            new RbacImportRow("bad", "Bad", "not-an-email", null, null)
        ], Client, null, Admin, default);

        Assert.Equal([true, true, false, false, false], results.Select(r => r.Ok));
        Assert.Equal(["ADMIN"], results[0].User!.RoleCodes);
        Assert.Equal(["VIEWER"], results[1].User!.RoleCodes);
        Assert.Contains("Wizard", results[3].Message);
        Assert.All(results.Where(r => !r.Ok), r => Assert.False(string.IsNullOrWhiteSpace(r.Message)));
        var stats = await h.Users.StatsAsync(Client, default, T0);
        Assert.Equal(2, stats.Total);
        Assert.Equal(2, stats.NewLast30Days);
        Assert.Equal(0, (await h.Users.StatsAsync(Client, default, DateTime.UtcNow.AddDays(40))).NewLast30Days);
    }

    [Fact]
    public async Task Role_dates_follow_the_roles_and_administrators_are_told()
    {
        var h = await CreateAsync(mongo);
        var notes = new Notes();
        var service = new RbacUserService(h.Users, h.Roles, new RbacNumbers(new A360.Repository.Sequences.NumberingService(h.Database, new A360.Repository.Sequences.MongoSequenceGenerator(h.Database))), h.Trail, h.Clock, notes);
        await h.PlannerRoleAsync();
        var user = await h.UserAsync("pat", "VIEWER");
        h.Clock.Now = h.Clock.Now.AddDays(2);
        user = await service.AssignRolesAsync(user.Id, ["VIEWER", "PLANNER"], Client, Admin, default);

        Assert.Equal(T0, user.RoleAssignments.Single(a => a.RoleCode == "VIEWER").At);
        Assert.Equal(T0.AddDays(2), user.RoleAssignments.Single(a => a.RoleCode == "PLANNER").At);
        Assert.Single(notes.Titles);

        await service.SetMfaAsync(user.Id, true, Client, Admin, default);
        Assert.Single(notes.Titles);                                                          // not a privilege change
        Assert.True((await h.Users.GetByIdAsync(user.Id))!.MfaRequired);
        user = await service.AssignRolesAsync(user.Id, ["PLANNER"], Client, Admin, default);
        Assert.Equal("PLANNER", Assert.Single(user.RoleAssignments).RoleCode);

        // About the user or by them, and as a kind of security event.
        await h.Trail.RecordAsync(new RbacAuditContext("pat", false, "10.9.9.9", null), Client, new RbacAuditRecord(RbacAuditCategories.Access, "AccessDenied", "Module", "x", "x", Outcome: RbacAuditOutcomes.Denied), default);
        var about = await h.Audit.SearchAsync(new RbacAuditQuery(Client, Limit: 100) { Person = ("PAT", user.Id) });
        Assert.Contains(about, e => e.Actor == "pat");
        Assert.Contains(about, e => e.Actor == "ada.admin" && e.EntityId == user.Id);
        Assert.Equal(2, await h.Audit.CountAsync(new RbacAuditQuery(Client) { Event = RbacSecurityEventKinds.Privilege }));
        Assert.Equal(1, await h.Audit.CountAsync(new RbacAuditQuery(Client) { Event = RbacSecurityEventKinds.Denied }));
        Assert.Equal(1, await h.Audit.CountAsync(new RbacAuditQuery(Client, Search: "10.9.9")));
    }

    [Fact]
    public async Task Trusted_networks_stop_everybody_outside()
    {
        var h = await CreateAsync(mongo);
        await h.UserAsync("pat", "ADMIN");
        await SecurityAsync(h, Security(["10.20.0.0/16", "192.168.1.5"]));

        Assert.True((await h.CheckAsync("pat", "maintenance", "edit", ip: "10.20.3.4")).Allowed);
        Assert.False((await h.CheckAsync("pat", "maintenance", "edit", ip: "10.21.3.4")).Allowed);
        Assert.True((await h.Authentication.CheckAsync(new RbacSignInCheckRequest("pat", "192.168.1.5"), Client, default)).Allowed);
        var outside = await h.Authentication.CheckAsync(new RbacSignInCheckRequest("pat", "192.168.1.6"), Client, default);
        Assert.False(outside.Allowed);
        Assert.Contains("trusted networks", outside.Reason);
        var unknown = await h.Authentication.CheckAsync(new RbacSignInCheckRequest("pat", null), Client, default);
        Assert.Contains("Trusted networks", unknown.NotEvaluated);
        await Assert.ThrowsAsync<RbacValidationException>(() => SecurityAsync(h, Security(["office"])));
    }

    [Fact]
    public async Task New_devices_wait_for_approval()
    {
        var h = await CreateAsync(mongo);
        var user = await h.UserAsync("pat", "VIEWER");
        RbacSignInCheckRequest From(string? device) => new("pat", "10.0.0.9", null, device, "Firefox");

        await h.Authentication.RecordAsync(new RbacSignInEventRequest("pat", RbacSignInEvents.SignIn, null, "10.0.0.9", "Firefox", null, "laptop-1"), Client, Admin, default);
        await SecurityAsync(h, Security(devices: true));
        Assert.True((await h.Authentication.CheckAsync(From("laptop-1"), Client, default)).Allowed);      // seen before approval was asked for
        Assert.False((await h.Authentication.CheckAsync(From("phone-2"), Client, default)).Allowed);
        Assert.False((await h.Authentication.CheckAsync(From("phone-2"), Client, default)).Allowed);
        Assert.Contains("Device approval", (await h.Authentication.CheckAsync(From(null), Client, default)).NotEvaluated);
        Assert.Equal(1, await h.Audit.CountAsync(new RbacAuditQuery(Client) { Event = RbacSecurityEventKinds.Device }));  // told once

        await h.UserService.SetDeviceAsync(user.Id, "phone-2", true, Client, Admin, default);
        Assert.True((await h.Authentication.CheckAsync(From("phone-2"), Client, default)).Allowed);
        await h.UserService.SetDeviceAsync(user.Id, "phone-2", false, Client, Admin, default);
        Assert.False((await h.Authentication.CheckAsync(From("phone-2"), Client, default)).Allowed);
    }

    [Fact]
    public async Task Sessions_end_and_session_and_device_rules_count()
    {
        var h = await CreateAsync(mongo);
        var user = await h.UserAsync("pat", "VIEWER");
        async Task<bool> Valid(DateTime began) => (await h.Authentication.CheckSessionAsync(new RbacSessionCheckRequest("pat", began), Client, default)).Valid;
        Assert.True(await Valid(T0));
        h.Clock.Now = h.Clock.Now.AddMinutes(5);
        await h.UserService.EndSessionsAsync(user.Id, Client, Admin, default);
        Assert.False(await Valid(T0));
        h.Clock.Now = h.Clock.Now.AddMinutes(1);
        Assert.True(await Valid(T0.AddMinutes(6)));
        h.Clock.Now = h.Clock.Now.AddDays(31);
        Assert.False(await Valid(T0.AddMinutes(6)));

        await h.PolicyAsync("S1", RbacPolicyTypes.Session, RbacPolicyEffects.Allow, ["VIEWER"], p => p.MaxSessions = 2);
        await h.PolicyAsync("S2", RbacPolicyTypes.Session, RbacPolicyEffects.Allow, ["ADMIN"], p => p.MaxSessions = 1);
        var check = await h.Authentication.CheckAsync(new RbacSignInCheckRequest("pat", null), Client, default);
        Assert.True(check.Allowed);
        Assert.Equal(2, check.Session!.MaxConcurrentSessions);

        await h.PolicyAsync("D1", RbacPolicyTypes.Device, RbacPolicyEffects.Deny, ["VIEWER"]);
        Assert.False((await h.Authentication.CheckAsync(new RbacSignInCheckRequest("pat", null, null, "tab-1"), Client, default)).Allowed);
        await h.UserService.SetDeviceAsync(user.Id, "tab-1", true, Client, Admin, default);
        Assert.True((await h.Authentication.CheckAsync(new RbacSignInCheckRequest("pat", null, null, "tab-1"), Client, default)).Allowed);
    }

    [Fact]
    public async Task Grids_change_their_own_columns_and_sub_modules_can_close()
    {
        var h = await CreateAsync(mongo);
        var role = await NewRoleAsync(h, "Store user", Row("maintenance", "view", "edit", "export", "assign"));
        await h.UserAsync("pat", role.Code);

        role = await h.RoleService.UpdateGridAsync(role.Id, g => g.Columns([Row("maintenance", "view", "configure"), Row("work-orders", "view")], RbacActions.AccessGrid).Request(), RoleAdmin, default);
        Assert.Equal(["assign", "configure", "export", "view"], role.Permissions.Single(p => p.ModuleKey == "maintenance").Actions.Order());

        // Closed although the module is open; the other sub-module still follows.
        role = await h.RoleService.UpdateGridAsync(role.Id, g => g.Columns([Row("work-orders")], RbacActions.AccessGrid).Request(), RoleAdmin, default);
        Assert.Empty(role.Permissions.Single(p => p.ModuleKey == "work-orders").Actions);
        Assert.False((await h.CheckAsync("pat", "work-orders", "view")).Allowed);
        Assert.True((await h.CheckAsync("pat", "preventive-maintenance", "view")).Allowed);

        // Special rights stay away from the grid's columns and bring view with them.
        role = await h.RoleService.UpdateGridAsync(role.Id, g => g.Rights([Row("visitor-management", "manage-watchlist"), Row("maintenance", "close")]).Request(), RoleAdmin, default);
        Assert.Equal(["manage-watchlist", "view"], role.Permissions.Single(p => p.ModuleKey == "visitor-management").Actions.Order());
        var maintenance = role.Permissions.Single(p => p.ModuleKey == "maintenance").Actions;
        Assert.Contains("close", maintenance);
        Assert.Contains("configure", maintenance);
        Assert.DoesNotContain("assign", maintenance);

        // No column left: closed, with its sub-modules.
        role = await h.RoleService.UpdateGridAsync(role.Id, g => g.Columns([Row("maintenance")], RbacActions.AccessGrid).Request(), RoleAdmin, default);
        Assert.DoesNotContain(role.Permissions, p => p.ModuleKey is "maintenance" or "work-orders");
        Assert.False((await h.CheckAsync("pat", "maintenance", "view")).Allowed);
    }

    [Fact]
    public async Task Role_names_are_unique_and_copies_get_their_own()
    {
        var h = await CreateAsync(mongo);
        var role = await NewRoleAsync(h, "Store user", Row("maintenance", "view"));
        await Assert.ThrowsAsync<RbacValidationException>(() => NewRoleAsync(h, "store USER"));
        Assert.Equal("Store user (copy)", (await h.RoleService.CloneAsync(role.Id, null, null, RoleAdmin, default)).Name);
        var copy = await h.RoleService.CloneAsync(role.Id, null, null, RoleAdmin, default, "Night shift", RbacRoleStatus.Inactive);
        Assert.Equal(("Store user (copy 2)", "Night shift", RbacRoleStatus.Inactive), (copy.Name, copy.Description, copy.Status));
        Assert.Single(copy.Permissions);
        Assert.Contains(await h.Roles.SearchAsync(Client, null, null, "night sh"), r => r.Id == copy.Id);
    }

    [Fact]
    public async Task Personal_fields_are_masked_unless_for_HR()
    {
        var h = await CreateAsync(mongo);
        var clerk = await NewRoleAsync(h, "Clerk", Row("people-identity", "view", "edit"));
        var hr = await NewRoleAsync(h, "HR", Row("people-identity", "view", "edit"));
        hr.DataAccess = new RbacDataAccess { DataScope = RbacDataScopes.HrData };
        await h.Roles.UpdateAsync(hr.Id, hr);
        await h.UserAsync("cleo", clerk.Code);
        await h.UserAsync("hana", hr.Code);

        Assert.Empty((await h.CheckAsync("cleo", "people-identity", "view")).MaskedFields);
        await SecurityAsync(h, Security(mask: true));
        Assert.Contains("aadhaar_number", (await h.CheckAsync("cleo", "people-identity", "view")).MaskedFields);
        Assert.Empty((await h.CheckAsync("hana", "people-identity", "view")).MaskedFields);
        Assert.True(RbacFieldAccess.Rank(RbacFieldAccess.Hidden) < RbacFieldAccess.Rank(RbacFieldAccess.Masked));
    }

    [Fact]
    public async Task Old_entries_move_to_the_archive_and_leave_it_in_the_end()
    {
        var h = await CreateAsync(mongo);
        for (var i = 0; i < 3; i++) await h.Trail.RecordAsync(Admin, Client, new RbacAuditRecord(RbacAuditCategories.Role, "Old", "RbacRole", $"{i}", $"Role {i}"), default);
        h.Clock.Now = h.Clock.Now.AddDays(100);
        await h.Trail.RecordAsync(Admin, Client, new RbacAuditRecord(RbacAuditCategories.Role, "New", "RbacRole", "n", "Role n"), default);

        await Assert.ThrowsAsync<RbacValidationException>(() => h.SecurityService.SaveRetentionAsync(new SaveRbacRetentionRequest(true, 120, true, 120), Client, Admin, default));
        await h.SecurityService.SaveRetentionAsync(new SaveRbacRetentionRequest(true, 120, true, 90), Client, Admin, default);
        var moved = await h.SecurityService.ApplyRetentionAsync(Client, Admin, false, default);
        Assert.Equal((3, 0), (moved.Archived, moved.RemovedFromArchive));
        Assert.Empty(await h.AuditAsync("Old"));
        var archived = await h.Audit.SearchAsync(new RbacAuditQuery(Client, Action: "Old") { Archived = true });
        Assert.Equal(3, archived.Count);
        Assert.NotNull(await h.Audit.GetAsync(archived[0].Id, Client));
        Assert.True((await h.Trail.VerifyAsync(Client, default)).Valid);

        h.Clock.Now = h.Clock.Now.AddDays(30);
        Assert.Equal(3, (await h.SecurityService.ApplyRetentionAsync(Client, Admin, false, default)).RemovedFromArchive);
        Assert.Equal(0, await h.Audit.CountArchivedAsync(RbacAuditRepository.ChainOf(Client)));
        Assert.True((await h.Trail.VerifyAsync(Client, default)).Valid);
        await SecurityAsync(h, Security(keep: 0));
        Assert.False((await h.SecuritySettings.GetAsync(Client, default)).AuditRetention.Enabled);
    }

    [Fact]
    public async Task Repeated_failures_count_people()
    {
        var h = await CreateAsync(mongo);
        await h.UserAsync("pat", "VIEWER");
        await h.UserAsync("kim", "VIEWER");
        foreach (var name in new[] { "pat", "pat", "pat", "kim" })
            await h.Authentication.RecordAsync(new RbacSignInEventRequest(name, RbacSignInEvents.SignInFailed, null, null, null, "Wrong password"), Client, Admin, default);
        Assert.Equal(1, await h.Audit.RepeatedFailuresAsync(new RbacAuditQuery(Client), 3));
        Assert.Equal(4, await h.Audit.CountAsync(new RbacAuditQuery(Client) { Event = RbacSecurityEventKinds.Failed }));
    }

    [Fact]
    public async Task Sites_come_under_their_organization()
    {
        var h = await CreateAsync(mongo);
        var sites = h.Database.GetCollection<BsonDocument>("master_sites");
        await sites.InsertManyAsync(new[] { ("s1", "Pune"), ("s2", "Delhi"), ("s3", "Goa") }.Select(s => new BsonDocument { ["_id"] = s.Item1, ["site_name"] = s.Item2, ["client_id"] = Client }));
        await sites.InsertOneAsync(new BsonDocument { ["_id"] = "x", ["site_name"] = "Elsewhere", ["client_id"] = "other" });
        await h.Database.GetCollection<BsonDocument>("master_organizations").InsertOneAsync(new BsonDocument
        {
            ["_id"] = "o1", ["organization_name"] = "Acme India", ["client_id"] = Client,
            ["sites"] = new BsonArray { new BsonDocument { ["id"] = "s1", ["name"] = "Old name" }, new BsonDocument { ["id"] = BsonNull.Value, ["name"] = "delhi" } }
        });
        var tree = await new RbacSites(h.Database).TreeAsync(Client, default);
        Assert.Equal(["Acme India", "Other sites"], tree.Select(g => g.Name));
        Assert.Equal(["Delhi", "Pune"], tree[0].Sites.Select(s => s.Name));
        Assert.Equal("Goa", Assert.Single(tree[1].Sites).Name);
    }

    [Theory]
    [InlineData("/api/rbac-engine/invitations/verify", 200)]
    [InlineData("/api/rbac-engine/invitations/accept", 200)]
    [InlineData("/api/rbac-engine/password-resets/verify", 200)]
    [InlineData("/api/rbac-engine/password-resets/use", 200)]
    [InlineData("/api/rbac-engine/users", 401)]
    [InlineData("/api/rbac-engine/invitations", 401)]
    public async Task Links_from_an_email_need_no_sign_in(string path, int status)
    {
        var guard = new A360.Security.A360AccessGuardMiddleware(
            _ => Task.CompletedTask, new A360.Security.A360AccessOptions { PublicPaths = RbacSecurityEngineModule.PublicPaths }, null!,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<A360.Security.A360AccessGuardMiddleware>.Instance);
        var context = new Microsoft.AspNetCore.Http.DefaultHttpContext();
        context.Request.Method = "POST";
        context.Request.Path = path;
        await guard.InvokeAsync(context);
        Assert.Equal(status, context.Response.StatusCode);
    }

    [Fact]
    public void Links_never_show_in_the_message_log()
    {
        var url = RbacLinks.Url(new RbacEngineSettings { AppBaseUrl = "https://app.test/" }, "/reset-password?token={token}", RbacLinks.NewToken());
        Assert.StartsWith("https://app.test/reset-password?token=", url);
        Assert.Equal("Open https://app.test/reset-password?token=••• now", RbacLinks.Hide($"Open {url} now"));
    }
}
