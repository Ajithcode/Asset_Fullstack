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
/// CSV / Excel export, verify, retention: /api/rbac-engine/audit-log</item>
/// <item>AccessPolicy — IP, time and data-scope rules (Allow / Deny) per role: /api/rbac-engine/access-policies</item>
/// <item>Authentication — password, MFA and SSO settings; sign-in check, sign-in events with lockout:
/// /api/rbac-engine/authentication</item>
/// <item>Security — lockout, session, business hours, invitations: /api/rbac-engine/security-settings; invitation links:
/// /api/rbac-engine/invitations; password reset links: /api/rbac-engine/password-resets</item>
/// </list>
/// The engine keeps its own users and roles: it is separate from Administration › User Management / Role &amp; Access
/// Control, which still sign people in and guard every service. Shared holds settings, numbering, diffs and the audit trail.
/// </summary>
public static class RbacSecurityEngineModule
{
    public const string Name = "RBAC & Security Engine";

    /// <summary>Paths opened from a link in an email: the token in the link counts, not a sign-in. The gateway lists the same.</summary>
    public static readonly string[] PublicPaths =
    [
        "/api/rbac-engine/invitations/verify", "/api/rbac-engine/invitations/accept",
        "/api/rbac-engine/password-resets/verify", "/api/rbac-engine/password-resets/use"
    ];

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
        services.AddScoped<RbacAccessPolicyRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<RbacAccessPolicyRepository>());
        services.AddScoped<RbacSecuritySettingsRepository>();

        services.AddSingleton<RbacNumbers>();
        services.AddScoped<RbacAuditTrail>();
        services.AddScoped<RbacAccessService>();
        services.AddScoped<RbacUserService>();
        services.AddScoped<RbacRoleService>();
        services.AddScoped<RbacInvitationService>();
        services.AddScoped<RbacPasswordResetService>();
        services.AddScoped<IRbacPrivilegeNotifier, RbacPrivilegeNotifier>();
        services.AddScoped<RbacSites>();
        services.AddScoped<RbacSecurityService>();
        services.AddScoped<RbacAuthenticationService>();
        services.AddHostedService<RbacSeedHostedService>();
        services.AddHostedService<RbacRetentionHostedService>();
        return services;
    }

    public static WebApplication MapRbacSecurityEngineModule(this WebApplication app)
    {
        app.MapRbacUserEndpoints();             // Users
        app.MapRbacRoleEndpoints();             // Roles & Permissions
        app.MapRbacModuleAccessEndpoints();     // Module Access
        app.MapRbacAuditEndpoints();            // Audit Log
        app.MapRbacAccessPolicyEndpoints();     // Access Policy
        app.MapRbacAuthenticationEndpoints();   // Authentication
        app.MapRbacSecurityEndpoints();         // Security Settings
        app.MapRbacInvitationEndpoints();       // Invitation links (no sign-in)
        app.MapRbacPasswordResetEndpoints();    // Password reset links (no sign-in)
        return app;
    }
}
