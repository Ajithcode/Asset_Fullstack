using A360.SharedPlatform.Tests.Infrastructure;
using static A360.SharedPlatform.Tests.RbacSecurityEngine.RbacEngineHarness;

namespace A360.SharedPlatform.Tests.RbacSecurityEngine;

/// <summary>Access policy rules, time windows, networks and field visibility, without a database.</summary>
public sealed class RbacPolicyRuleTests
{
    private static readonly RbacBusinessHours Hours = new();   // Mon–Fri 09:00–18:00 UTC

    private static RbacRole Role(string code, params RbacPermission[] permissions) => new() { Code = code, Name = code, Status = RbacRoleStatus.Active, Permissions = [.. permissions] };

    [Fact]
    public void Networks_and_time_windows()
    {
        Assert.True(RbacNetwork.InAny("10.20.30.14", ["10.20.0.0/16"]));
        Assert.True(RbacNetwork.InAny("::ffff:10.20.30.14", ["10.20.30.14"]));            // IPv4-mapped IPv6 counts as IPv4
        Assert.False(RbacNetwork.InAny("10.21.0.1", ["10.20.0.0/16"]));
        Assert.False(RbacNetwork.InAny("not-an-ip", ["0.0.0.0/0"]));
        Assert.False(RbacNetwork.TryParseRange("10.0.0.0/40", out _));

        var monday10 = new DateTime(2026, 12, 7, 10, 0, 0, DateTimeKind.Utc);
        var business = new RbacTimeWindow { Mode = RbacTimeModes.BusinessHours };
        Assert.True(RbacTime.Within(business, monday10, Hours));
        Assert.False(RbacTime.Within(business, monday10.AddHours(9), Hours));               // 19:00
        Assert.False(RbacTime.Within(business, monday10.AddDays(-1), Hours));               // Sunday

        // Night shift past midnight: Monday 22:00 to Tuesday 06:00.
        var night = new RbacTimeWindow { Mode = RbacTimeModes.Custom, Days = [DayOfWeek.Monday], Start = "22:00", End = "06:00", TimeZone = "UTC" };
        Assert.True(RbacTime.Within(night, monday10.AddHours(13), Hours));                  // Mon 23:00
        Assert.True(RbacTime.Within(night, monday10.AddHours(18), Hours));                  // Tue 04:00
        Assert.False(RbacTime.Within(night, monday10.AddHours(42), Hours));                 // Wed 04:00
    }

    [Fact]
    public void Rules_stop_the_roles_they_apply_to_and_leave_the_rest()
    {
        var admin = Role("ADMIN");
        admin.FullAccess = true;
        var finance = Role("FINANCE", new RbacPermission { ModuleKey = "contracts-erp", Actions = ["view"] });
        var office = new RbacAccessPolicy { Code = "PR-01", Name = "Office only", Type = RbacPolicyTypes.IpRestriction, Effect = RbacPolicyEffects.Allow, RoleCodes = ["ADMIN"], IpRanges = ["10.20.0.0/16"], Enabled = true };
        var gcc = new RbacAccessPolicy { Code = "PR-02", Name = "Block range", Type = RbacPolicyTypes.IpRestriction, Effect = RbacPolicyEffects.Deny, AllRoles = true, IpRanges = ["203.0.113.0/24"], Enabled = true };
        var hours = new RbacAccessPolicy { Code = "PR-03", Name = "Business hours", Type = RbacPolicyTypes.TimeAccess, Effect = RbacPolicyEffects.Allow, RoleCodes = ["FINANCE"], TimeWindow = new RbacTimeWindow { Mode = RbacTimeModes.BusinessHours }, Enabled = true };
        var off = new RbacAccessPolicy { Code = "PR-04", Name = "Off", Type = RbacPolicyTypes.IpRestriction, Effect = RbacPolicyEffects.Deny, AllRoles = true, IpRanges = ["0.0.0.0/0"], Enabled = false };
        RbacPolicyRuleTestsHelpers.Policies = [office, gcc, hours, off];

        var monday10 = new DateTime(2026, 12, 7, 10, 0, 0, DateTimeKind.Utc);
        var fromHome = RbacPolicyEvaluator.FilterRoles([admin, finance], RbacPolicyRuleTestsHelpers.Policies, new RbacRequestContext("192.0.2.7", monday10, Hours), null, null);
        Assert.Equal(["FINANCE"], fromHome.Kept.Select(r => r.Code));
        Assert.Contains("PR-01", fromHome.Blocked["ADMIN"]);

        var blocked = RbacPolicyEvaluator.FilterRoles([admin, finance], RbacPolicyRuleTestsHelpers.Policies, new RbacRequestContext("203.0.113.9", monday10, Hours), null, null);
        Assert.Empty(blocked.Kept);                                                          // a Deny for all roles stops everyone

        var evening = RbacPolicyEvaluator.FilterRoles([finance], RbacPolicyRuleTestsHelpers.Policies, new RbacRequestContext(null, monday10.AddHours(10), Hours), null, null);
        Assert.Empty(evening.Kept);
        Assert.Contains("PR-02", evening.Unevaluated);                                       // no address: IP rules not judged

        var noAddress = RbacPolicyEvaluator.FilterRoles([admin], RbacPolicyRuleTestsHelpers.Policies, new RbacRequestContext(null, monday10, Hours), null, null);
        Assert.Single(noAddress.Kept);
        Assert.Contains("PR-01", noAddress.Unevaluated);
    }

    [Fact]
    public void Field_visibility_follows_permissions_rules_and_data_scope()
    {
        var people = new RbacModule
        {
            Key = "master-people", Name = "People", Actions = ["view", "edit"],
            Fields = [new RbacModuleField { Key = "salary", Label = "Salary" }, new RbacModuleField { Key = "phone", Label = "Phone" }]
        };
        var clerk = Role("CLERK", new RbacPermission { ModuleKey = "master-people", Actions = ["view", "edit"] });
        clerk.FieldRules = [new RbacFieldRule { ModuleKey = "master-people", Field = "phone", Access = RbacFieldAccess.ReadOnly }];
        var reader = Role("READER", new RbacPermission { ModuleKey = "master-people", Actions = ["view"] });
        reader.FieldRules = [new RbacFieldRule { ModuleKey = "master-people", Field = "phone", Access = RbacFieldAccess.Editable }];   // can't widen beyond view
        var hr = Role("HR", new RbacPermission { ModuleKey = "master-people", Actions = ["view"] });
        var salaryForHr = new RbacAccessPolicy { Code = "PR-04", Name = "Salary to HR", Type = RbacPolicyTypes.DataScope, Effect = RbacPolicyEffects.Allow, RoleCodes = ["HR"], ModuleKey = "master-people", Fields = ["salary"], Enabled = true };

        var clerkFields = RbacPolicyEvaluator.FieldAccess(people, [clerk], [salaryForHr]);
        Assert.Equal(RbacFieldAccess.Hidden, clerkFields["salary"]);                         // only HR sees salary
        Assert.Equal(RbacFieldAccess.ReadOnly, clerkFields["phone"]);
        Assert.Equal(RbacFieldAccess.ReadOnly, RbacPolicyEvaluator.FieldAccess(people, [reader], [])["phone"]);
        Assert.Equal(RbacFieldAccess.ReadOnly, RbacPolicyEvaluator.FieldAccess(people, [hr], [salaryForHr])["salary"]);
        Assert.Equal(RbacFieldAccess.Editable, RbacPolicyEvaluator.FieldAccess(people, [clerk, reader], [])["salary"]);   // widest across roles
    }

    [Fact]
    public void Password_policy()
    {
        var policy = new RbacPasswordPolicy();
        Assert.True(RbacAuthenticationService.CheckPassword(new RbacPasswordCheckRequest("Str0ng!Pass", "pat", "pat@acme.test"), policy).Valid);
        var weak = RbacAuthenticationService.CheckPassword(new RbacPasswordCheckRequest("patpat", "pat", null), policy);
        Assert.False(weak.Valid);
        Assert.Contains("A digit", weak.Problems);
        Assert.Contains("Not the user name or email", weak.Problems);
    }
}

internal static class RbacPolicyRuleTestsHelpers
{
    public static IReadOnlyCollection<RbacAccessPolicy> Policies { get; set; } = [];
}

/// <summary>The RBAC screens over a database: rules in the access check, role tabs, sub-modules, lockout and retention.</summary>
[Collection(MongoCollection.Name)]
public sealed class RbacSecurityScreensTests(MongoFixture mongo)
{
    [Fact]
    public async Task Access_check_applies_policies_and_role_data_access()
    {
        var engine = await CreateAsync(mongo);
        await engine.PlannerRoleAsync();
        await engine.ApproverRoleAsync();
        await engine.UserAsync("ada", "ADMIN");
        await engine.UserAsync("pat", "PLANNER");
        await engine.PolicyAsync("PR-01", RbacPolicyTypes.IpRestriction, RbacPolicyEffects.Allow, ["ADMIN"], p => p.IpRanges = ["10.20.0.0/16"]);

        Assert.True((await engine.CheckAsync("ada", "maintenance", "delete", ip: "10.20.30.14")).Allowed);
        var away = await engine.CheckAsync("ada", "maintenance", "delete", ip: "198.51.100.4");
        Assert.False(away.Allowed);
        Assert.StartsWith("Blocked by access policy: ADMIN: PR-01", away.Reason);
        var unknownIp = await engine.CheckAsync("ada", "maintenance", "delete");
        Assert.True(unknownIp.Allowed);
        Assert.Contains("PR-01", unknownIp.NotEvaluated);

        // Data Access on the role: planners only on site N, only office hours (T0 is Tuesday 08:00 UTC, before 09:00).
        var planner = (await engine.Roles.GetByCodesAsync(["PLANNER"], Client)).Values.Single();
        await engine.RoleService.UpdateAsync(planner.Id, r => SaveRbacRoleRequest.From(r) with
        {
            DataAccess = new RbacDataAccess
            {
                OrganizationScope = RbacOrganizationScopes.SpecificSites, SiteIds = ["SITE-N"], DataScope = RbacDataScopes.OperationalData,
                TimeAccess = new RbacTimeWindow { Mode = RbacTimeModes.BusinessHours }
            }
        }, RoleAdmin, default);
        Assert.False((await engine.CheckAsync("pat", "maintenance", "edit", "SITE-N")).Allowed);
        engine.Clock.Now = T0.AddHours(2);
        var granted = await engine.CheckAsync("pat", "maintenance", "edit", "SITE-N");
        Assert.True(granted.Allowed);
        Assert.Equal(RbacDataScopes.OperationalData, granted.DataScope);

        var audit = await engine.AuditAsync("AccessDenied");
        Assert.Contains(audit, e => e.Details!.Contains("PR-01") && e.IpAddress == "198.51.100.4");
    }

    [Fact]
    public async Task Role_tabs_keep_each_others_parts_and_validate()
    {
        var engine = await CreateAsync(mongo);
        var role = await engine.RoleService.CreateAsync(new SaveRbacRoleRequest(
            "STORE", "Store user", null, null, false, [new RbacPermission { ModuleKey = "asset-management", Actions = ["view", "transfer"] }], null), RoleAdmin, default);

        // Permissions grid: standard actions only; the "transfer" right stays.
        role = await engine.RoleService.UpdateAsync(role.Id, r => SaveRbacRoleRequest.From(r) with
        {
            Permissions = [new RbacPermission { ModuleKey = "asset-management", Actions = ["view", "create", "transfer"], Scope = RbacScopes.Site }]
        }, RoleAdmin, default);
        Assert.Equal(["view", "create", "transfer"], role.Permissions.Single().Actions);

        var badRule = await Assert.ThrowsAsync<RbacValidationException>(() => engine.RoleService.UpdateAsync(role.Id, r => SaveRbacRoleRequest.From(r) with
        {
            FieldRules = [new RbacFieldRule { ModuleKey = "asset-management", Field = "colour", Access = RbacFieldAccess.Hidden }]
        }, RoleAdmin, default));
        Assert.Contains("Asset Management has no field \"colour\"", badRule.Errors["FieldRules"]);

        var badData = await Assert.ThrowsAsync<RbacValidationException>(() => engine.RoleService.UpdateAsync(role.Id, r => SaveRbacRoleRequest.From(r) with
        {
            DataAccess = new RbacDataAccess { IpRanges = ["10.0.0.0/99"], TimeAccess = new RbacTimeWindow { Mode = RbacTimeModes.Custom, Start = "25:00" } }
        }, RoleAdmin, default));
        Assert.Contains("DataAccess.IpRanges", badData.Errors.Keys);
        Assert.Contains("DataAccess.TimeAccess", badData.Errors.Keys);

        role = await engine.RoleService.UpdateAsync(role.Id, r => SaveRbacRoleRequest.From(r) with
        {
            FieldRules = [new RbacFieldRule { ModuleKey = "asset-management", Field = "PURCHASE_COST", Access = "hidden" }]
        }, RoleAdmin, default);
        Assert.Equal(("purchase_cost", RbacFieldAccess.Hidden), (role.FieldRules.Single().Field, role.FieldRules.Single().Access));
        Assert.Equal("FieldRulesChanged", (await engine.AuditAsync("FieldRulesChanged")).Single().Action);

        // Duplicate, then delete is refused while a policy names the role.
        var copy = await engine.RoleService.CloneAsync(role.Id, "STORE2", null, RoleAdmin, default);
        Assert.Equal(("Store user (copy)", 1), (copy.Name, copy.FieldRules.Count));
        await engine.PolicyAsync("PR-09", RbacPolicyTypes.TimeAccess, RbacPolicyEffects.Allow, ["STORE2"], p => p.TimeWindow = new RbacTimeWindow { Mode = RbacTimeModes.BusinessHours });
        var refused = await Assert.ThrowsAsync<PlatformException>(() => engine.RoleService.DeleteAsync(copy.Id, RoleAdmin, default));
        Assert.Contains("access policy", refused.Message);
    }

    [Fact]
    public async Task Sub_modules_follow_the_parent_permission_unless_listed()
    {
        var engine = await CreateAsync(mongo);
        await engine.Roles.CreateAsync(new RbacRole
        {
            Code = "TECH", Name = "Technician", Status = RbacRoleStatus.Active, ClientId = Client,
            Permissions =
            [
                new RbacPermission { ModuleKey = "maintenance", Actions = ["view", "edit", "assign"] },
                new RbacPermission { ModuleKey = "preventive-maintenance", Actions = ["view"] }
            ]
        });
        await engine.UserAsync("tia", "TECH");
        Assert.True((await engine.CheckAsync("tia", "work-orders", "assign")).Allowed);          // inherited from Maintenance
        Assert.False((await engine.CheckAsync("tia", "preventive-maintenance", "edit")).Allowed);  // listed: its own permission counts

        var workOrders = await engine.Modules.GetByKeyAsync("work-orders", Client);
        await engine.Modules.SetEnabledForClientAsync(Client, "maintenance", false, "ada", T0);
        Assert.False(await engine.Access.IsEnabledAsync(workOrders!, Client, default));          // parent off: sub-module off
        Assert.False((await engine.CheckAsync("tia", "work-orders", "view")).Allowed);
    }

    [Fact]
    public async Task Failed_sign_ins_lock_the_user_for_the_lockout_time()
    {
        var engine = await CreateAsync(mongo);
        await engine.UserAsync("pat", "VIEWER");
        RbacSignInEventResult result = null!;
        for (var i = 0; i < 5; i++)
        {
            engine.Clock.Now = T0.AddMinutes(i);
            result = await engine.Authentication.RecordAsync(new RbacSignInEventRequest("pat", "SignInFailed", "Password", "10.20.31.44", null, null), Client, Admin, default);
        }

        Assert.True(result.Locked);
        Assert.Equal(T0.AddMinutes(34), result.LockedUntil);
        Assert.False((await engine.Authentication.CheckAsync(new RbacSignInCheckRequest("pat", null), Client, default)).Allowed);
        Assert.Single(await engine.AuditAsync("LockedOut"));
        Assert.Equal(5, (await engine.AuditAsync("LoginFailed")).Count);

        engine.Clock.Now = T0.AddMinutes(40);                                                   // the lock has run out
        Assert.True((await engine.Authentication.CheckAsync(new RbacSignInCheckRequest("pat", null), Client, default)).Allowed);
        var signedIn = await engine.Authentication.RecordAsync(new RbacSignInEventRequest("pat", "SignIn", "MFA", "10.20.30.14", null, null), Client, Admin, default);
        Assert.Equal((RbacUserStatus.Active, 0), (signedIn.Status, signedIn.FailedAttempts));
        Assert.Equal("10.20.30.14", (await engine.Users.FindAsync("pat", Client))!.LastLoginIp);
    }

    [Fact]
    public async Task Retention_removes_old_entries_and_the_chain_still_verifies()
    {
        var engine = await CreateAsync(mongo);
        await engine.UserAsync("old1");
        await engine.UserAsync("old2");
        engine.Clock.Now = T0.AddDays(400);
        await engine.UserAsync("new1");

        await engine.SecurityService.SaveRetentionAsync(new SaveRbacRetentionRequest(true, 365), Client, Admin, default);
        var result = await engine.SecurityService.ApplyRetentionAsync(Client, Admin, false, default);
        Assert.Equal(2, result.Removed);
        var check = await engine.Trail.VerifyAsync(Client, default);
        Assert.True(check.Valid, check.Problem);
        Assert.Equal((3L, 2L), (check.FromSequence, check.Removed));
        Assert.Contains(await engine.AuditAsync(), e => e.Action == "RetentionApplied");

        var tooShort = await Assert.ThrowsAsync<RbacValidationException>(() => engine.SecurityService.SaveRetentionAsync(new SaveRbacRetentionRequest(true, 5), Client, Admin, default));
        Assert.Contains("RetentionDays", tooShort.Errors.Keys);
    }

    [Fact]
    public async Task Settings_are_validated_and_audited()
    {
        var engine = await CreateAsync(mongo);
        var invalid = await Assert.ThrowsAsync<RbacValidationException>(() => engine.SecurityService.SaveAuthenticationAsync(new SaveRbacAuthenticationSettingsRequest(
            new RbacPasswordPolicy { MinLength = 3 }, new RbacMfaPolicy { Enforcement = RbacMfaEnforcement.Roles, RoleCodes = ["GHOST"] },
            new RbacSsoSettings { Enabled = true, Provider = "Okta", MetadataUrl = "http://insecure" }), Client, Admin, default));
        Assert.Contains("Password.MinLength", invalid.Errors.Keys);
        Assert.Contains("There is no role GHOST", invalid.Errors["Mfa.RoleCodes"]);
        Assert.Contains("Sso.MetadataUrl", invalid.Errors.Keys);

        await engine.SecurityService.SaveAuthenticationAsync(new SaveRbacAuthenticationSettingsRequest(null,
            new RbacMfaPolicy { Enforcement = "roles", RoleCodes = ["admin"], Methods = ["AuthenticatorApp"] }, null), Client, Admin, default);
        await engine.UserAsync("ada", "ADMIN");
        Assert.True((await engine.CheckAsync("ada", "maintenance", "view")).MfaRequired);
        Assert.Single(await engine.AuditAsync("AuthenticationSettingsChanged"));
    }
}
