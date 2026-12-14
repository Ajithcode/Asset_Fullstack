using A360.Repository.Repositories;

namespace A360.SharedPlatform.Api.RbacSecurityEngine;

/// <summary>
/// Shared Platform Services › RBAC &amp; Security Engine. One module with four sub-modules, each in its own folder:
/// <list type="bullet">
/// <item>Users — people, their roles, sites and access window; lock / unlock; effective access: /api/rbac-engine/users</item>
/// <item>RolesPermissions — roles, the actions they allow per module and scope (all / site / own), full access, separation
/// of duties, the role × module matrix: /api/rbac-engine/roles</item>
/// <item>ModuleAccess — the module catalogue (standard ones seeded), switching modules off, and the access check other
/// modules call: /api/rbac-engine/modules, /api/rbac-engine/access/check</item>
/// <item>AuditLog — the hash-chained security trail of every change and denied check, plus entries modules send; search,
/// CSV export, verify: /api/rbac-engine/audit-log</item>
/// </list>
/// The engine keeps its own users and roles: it is separate from Administration › User Management / Role &amp; Access
/// Control, which still sign people in and guard every service. Shared holds settings, numbering, diffs and the audit trail.
/// </summary>
public static class RbacSecurityEngineModule
{
    public const string Name = "RBAC & Security Engine";

    public static IServiceCollection AddRbacSecurityEngineModule(this IServiceCollection services, IConfiguration configuration)
    {
        var settings = configuration.GetSection(RbacEngineSettings.SectionName).Get<RbacEngineSettings>() ?? new RbacEngineSettings();
        services.AddSingleton(settings);

        services.AddScoped<RbacUserRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<RbacUserRepository>());
        services.AddScoped<RbacRoleRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<RbacRoleRepository>());
        services.AddScoped<RbacModuleRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<RbacModuleRepository>());
        services.AddScoped<RbacAuditRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<RbacAuditRepository>());

        services.AddSingleton<RbacNumbers>();
        services.AddScoped<RbacAuditTrail>();
        services.AddScoped<RbacAccessService>();
        services.AddScoped<RbacUserService>();
        services.AddHostedService<RbacSeedHostedService>();
        return services;
    }

    public static WebApplication MapRbacSecurityEngineModule(this WebApplication app)
    {
        app.MapRbacUserEndpoints();             // Users
        app.MapRbacRoleEndpoints();             // Roles & Permissions
        app.MapRbacModuleAccessEndpoints();     // Module Access
        app.MapRbacAuditEndpoints();            // Audit Log
        return app;
    }
}
