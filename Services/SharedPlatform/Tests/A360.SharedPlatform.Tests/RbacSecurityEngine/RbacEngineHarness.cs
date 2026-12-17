using A360.Repository.Sequences;
using A360.SharedPlatform.Tests.Infrastructure;
using A360.SharedPlatform.Tests.WorkflowEngine;
using MongoDB.Driver;

namespace A360.SharedPlatform.Tests.RbacSecurityEngine;

/// <summary>The RBAC &amp; Security Engine over a fresh database (standard catalogue seeded), with a clock the test moves.</summary>
public sealed class RbacEngineHarness
{
    public const string Client = "acme";
    public static readonly DateTime T0 = new(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);
    public static readonly RbacAuditContext Admin = new("ada.admin", false, "10.0.0.5", "tests");

    public required IMongoDatabase Database { get; init; }
    public required ManualClock Clock { get; init; }
    public required RbacEngineSettings Settings { get; init; }
    public required RbacUserRepository Users { get; init; }
    public required RbacRoleRepository Roles { get; init; }
    public required RbacModuleRepository Modules { get; init; }
    public required RbacAuditRepository Audit { get; init; }
    public required RbacAuditTrail Trail { get; init; }
    public required RbacAccessPolicyRepository Policies { get; init; }
    public required RbacSecuritySettingsRepository SecuritySettings { get; init; }
    public required RbacAccessService Access { get; init; }
    public required RbacUserService UserService { get; init; }
    public required RbacRoleService RoleService { get; init; }
    public required RbacSecurityService SecurityService { get; init; }
    public required RbacAuthenticationService Authentication { get; init; }

    public static readonly RbacRoleActor RoleAdmin = new(Client, null, true, Admin);

    public static async Task<RbacEngineHarness> CreateAsync(MongoFixture mongo)
    {
        var database = mongo.NewDatabase();
        var clock = new ManualClock(T0);
        var settings = new RbacEngineSettings();
        var users = new RbacUserRepository(database);
        var roles = new RbacRoleRepository(database);
        var modules = new RbacModuleRepository(database);
        var audit = new RbacAuditRepository(database);
        var policies = new RbacAccessPolicyRepository(database);
        var securitySettings = new RbacSecuritySettingsRepository(database);
        await policies.CreateIndexesAsync();
        await users.CreateIndexesAsync();
        await roles.CreateIndexesAsync();
        await modules.CreateIndexesAsync();
        await audit.CreateIndexesAsync();
        await database.CreateCollectionAsync(MongoSequenceGenerator.CollectionName);
        await RbacStandardCatalogue.SeedAsync(modules, roles, default);

        var trail = new RbacAuditTrail(audit, clock);
        var numbers = new RbacNumbers(new NumberingService(database, new MongoSequenceGenerator(database)));
        var accessService = new RbacAccessService(users, roles, modules, policies, securitySettings, trail, settings, clock);
        return new RbacEngineHarness
        {
            Database = database, Clock = clock, Settings = settings, Users = users, Roles = roles, Modules = modules, Audit = audit, Trail = trail,
            Policies = policies, SecuritySettings = securitySettings, Access = accessService,
            UserService = new RbacUserService(users, roles, numbers, trail, clock),
            RoleService = new RbacRoleService(roles, users, modules, policies, numbers, trail, clock),
            SecurityService = new RbacSecurityService(securitySettings, roles, audit, trail, settings, clock),
            Authentication = new RbacAuthenticationService(users, accessService, roles, securitySettings, trail, clock)
        };
    }

    /// <summary>Maintenance planner: edits maintenance records on their sites, approves only their own; conflicts with the approver role.</summary>
    public Task<RbacRole> PlannerRoleAsync() => Roles.CreateAsync(new RbacRole
    {
        Code = "PLANNER", Name = "Maintenance planner", Status = RbacRoleStatus.Active, ClientId = Client, ConflictingRoleCodes = ["APPROVER"],
        Permissions =
        [
            new RbacPermission { ModuleKey = "maintenance", Actions = ["view", "create", "edit"], Scope = RbacScopes.Site },
            new RbacPermission { ModuleKey = "inspection", Actions = ["view"], Scope = RbacScopes.All }
        ]
    });

    public Task<RbacRole> ApproverRoleAsync() => Roles.CreateAsync(new RbacRole
    {
        Code = "APPROVER", Name = "Maintenance approver", Status = RbacRoleStatus.Active, ClientId = Client,
        Permissions = [new RbacPermission { ModuleKey = "maintenance", Actions = ["view", "approve"], Scope = RbacScopes.All }]
    });

    public Task<RbacUser> UserAsync(string userName, params string[] roles) =>
        UserService.CreateAsync(new SaveRbacUserRequest(userName, $"{userName} test", $"{userName}@acme.test", null, "Maintenance", null, null, null,
            [.. roles], ["SITE-N"], null, null, null, null), Client, null, Admin, default);

    public Task<RbacAccessDecision> CheckAsync(string user, string module, string action, string? siteId = null, string? owner = null, string? ip = null) =>
        Access.CheckAsync(new RbacAccessRequest(user, module, action, siteId, owner, ip), Client, Admin, default);

    public Task<RbacAccessPolicy> PolicyAsync(string code, string type, string effect, string[] roles, Action<RbacAccessPolicy>? set = null)
    {
        var policy = new RbacAccessPolicy
        {
            Code = code, Name = code, Type = type, Effect = effect, AllRoles = roles.Length == 0, RoleCodes = [.. roles], Enabled = true, ClientId = Client
        };
        set?.Invoke(policy);
        return Policies.CreateAsync(policy);
    }

    public async Task<List<RbacAuditEntry>> AuditAsync(string? action = null) =>
        [.. (await Audit.SearchAsync(new RbacAuditQuery(Client, Action: action, Limit: 1000))).OrderBy(e => e.Sequence)];
}
