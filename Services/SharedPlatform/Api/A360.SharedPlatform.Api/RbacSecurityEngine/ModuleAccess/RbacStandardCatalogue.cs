namespace A360.SharedPlatform.Api.RbacSecurityEngine.ModuleAccess;

/// <summary>
/// The standard modules of the platform and the system roles, added at start-up (shared, no client). Existing standard
/// modules get new actions and names; their status and sort order stay as administrators set them. System roles are only
/// added when missing, so permissions changed later are kept.
/// </summary>
public static class RbacStandardCatalogue
{
    public const string AdministratorRole = "ADMIN";
    public const string AuditorRole = "AUDITOR";
    public const string ViewerRole = "VIEWER";

    private static readonly string[] Crud = [RbacActions.View, RbacActions.Create, RbacActions.Edit, RbacActions.Delete, RbacActions.Export];
    private static readonly string[] WithApprove = [.. Crud, RbacActions.Approve];

    public static readonly (string Key, string Name, string Category, string[] Actions)[] Modules =
    [
        ("dashboard", "Dashboard", "General", [RbacActions.View, RbacActions.Export]),
        ("asset-management", "Asset Management", "Operations", WithApprove),
        ("maintenance", "Maintenance", "Operations", WithApprove),
        ("inspection", "Inspection", "Operations", WithApprove),
        ("movement-custody", "Movement & Custody", "Operations", WithApprove),
        ("wip-operations", "WIP / Operations", "Operations", WithApprove),
        ("contracts-erp", "Contracts & ERP", "Commercial", WithApprove),
        ("tracking-iot", "Tracking & IoT", "Operations", Crud),
        ("master-data", "Master Data Management", "Configuration", WithApprove),
        ("report-analytics", "Report & Analytics", "Insight", [RbacActions.View, RbacActions.Create, RbacActions.Edit, RbacActions.Delete, RbacActions.Export]),
        ("notifications", "Notifications", "General", Crud),
        ("administration", "Administration", "Configuration", WithApprove),
        ("shared-platform", "Shared Platform Services", "Platform", WithApprove)
    ];

    public static async Task SeedAsync(RbacModuleRepository modules, RbacRoleRepository roles, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        for (var i = 0; i < Modules.Length; i++)
        {
            var (key, name, category, actions) = Modules[i];
            await modules.UpsertSharedAsync(new RbacModule
            {
                Key = key, Name = name, Category = category, Actions = [.. actions], SortOrder = (i + 1) * 10, CreatedAt = now, CreatedBy = RbacAuditContext.System.Actor
            }, cancellationToken);
        }

        await AddRoleAsync(roles, new RbacRole
        {
            Code = AdministratorRole, Name = "Administrator", Description = "Everything, on every module.", FullAccess = true
        }, now, cancellationToken);
        await AddRoleAsync(roles, new RbacRole
        {
            Code = AuditorRole, Name = "Auditor", Description = "Reads and exports everything; changes nothing.",
            Permissions = Modules.Select(m => new RbacPermission
            {
                ModuleKey = m.Key, Scope = RbacScopes.All, Actions = m.Actions.Where(a => a is RbacActions.View or RbacActions.Export).ToList()
            }).ToList()
        }, now, cancellationToken);
        await AddRoleAsync(roles, new RbacRole
        {
            Code = ViewerRole, Name = "Viewer", Description = "Reads the records of their own sites.",
            Permissions = Modules.Select(m => new RbacPermission { ModuleKey = m.Key, Scope = RbacScopes.Site, Actions = [RbacActions.View] }).ToList()
        }, now, cancellationToken);
    }

    private static async Task AddRoleAsync(RbacRoleRepository roles, RbacRole role, DateTime now, CancellationToken cancellationToken)
    {
        if (await roles.GetSharedByCodeAsync(role.Code, cancellationToken) is not null)
        {
            return;
        }

        role.IsSystem = true;
        role.Status = RbacRoleStatus.Active;
        role.CreatedAt = now;
        role.CreatedBy = RbacAuditContext.System.Actor;
        try
        {
            await roles.CreateAsync(role, cancellationToken);
        }
        catch (MongoDB.Driver.MongoWriteException exception) when (exception.WriteError?.Category == MongoDB.Driver.ServerErrorCategory.DuplicateKey)
        {
            // Another instance seeded it first.
        }
    }
}

/// <summary>Seeds the standard catalogue at start-up (when RbacSecurityEngine:SeedStandard).</summary>
public sealed class RbacSeedHostedService(IServiceScopeFactory scopes, RbacEngineSettings settings, ILogger<RbacSeedHostedService> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (!settings.SeedStandard)
        {
            return;
        }

        try
        {
            using var scope = scopes.CreateScope();
            var services = scope.ServiceProvider;
            await RbacStandardCatalogue.SeedAsync(services.GetRequiredService<RbacModuleRepository>(), services.GetRequiredService<RbacRoleRepository>(), cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(exception, "RBAC & Security: could not seed the standard modules and roles; they will be added at the next start.");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
