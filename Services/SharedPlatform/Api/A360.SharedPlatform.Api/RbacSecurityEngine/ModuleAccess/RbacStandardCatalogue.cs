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

    private static readonly string[] Crud = [RbacActions.View, RbacActions.Create, RbacActions.Edit, RbacActions.Delete, RbacActions.Export, RbacActions.Configure];
    private static readonly string[] WithApprove = [.. Crud, RbacActions.Approve];

    public static readonly (string Key, string Name, string Category, string[] Actions)[] Modules =
    [
        ("dashboard", "Dashboard", "General", [RbacActions.View, RbacActions.Export]),
        ("asset-management", "Asset Management", "Operations", [.. WithApprove, "transfer", "dispose", "bulk-import"]),
        ("maintenance", "Maintenance", "Operations", [.. WithApprove, "assign", "close", "reopen-closed", "override-approval"]),
        ("inspection", "Inspection", "Operations", WithApprove),
        ("movement-custody", "Movement & Custody", "Operations", [.. WithApprove, "check-out", "check-in", "transfer"]),
        ("wip-operations", "WIP / Operations", "Operations", WithApprove),
        ("contracts-erp", "Contracts & ERP", "Commercial", [.. WithApprove, "sync"]),
        ("tracking-iot", "Tracking & IoT", "Operations", Crud),
        ("master-data", "Master Data Management", "Configuration", [.. WithApprove, "bulk-import"]),
        ("report-analytics", "Report & Analytics", "Insight", [RbacActions.View, RbacActions.Create, RbacActions.Edit, RbacActions.Delete, RbacActions.Export, "schedule"]),
        ("notifications", "Notifications", "General", Crud),
        ("administration", "Administration", "Configuration", [.. WithApprove, "reset-password"]),
        ("shared-platform", "Shared Platform Services", "Platform", [.. WithApprove, "manage-security"]),
        ("people-identity", "People & Identity Management", "People", [.. WithApprove, "bulk-import", "export-personal"]),
        ("physical-access", "Physical Access Control", "Security", [.. WithApprove, "emergency-unlock"]),
        ("visitor-management", "Visitor Management", "Security", [.. WithApprove, "manage-watchlist", "reopen-closed"]),
        ("time-attendance", "Time & Attendance", "People", [.. WithApprove, "override-approval"]),
        ("patrol-guard", "Patrol & Guard Management", "Security", [.. WithApprove, "reopen-closed"]),
        ("environment-monitoring", "Environment Monitoring", "Operations", WithApprove)
    ];

    /// <summary>Sub-modules: (key, name, parent, actions). A role that doesn't list one follows its permission on the parent.</summary>
    public static readonly (string Key, string Name, string Parent, string[] Actions)[] SubModules =
    [
        ("asset-register", "Asset Register", "asset-management", [.. WithApprove, "transfer", "dispose", "bulk-import"]),
        ("asset-lifecycle", "Asset Lifecycle", "asset-management", WithApprove),
        ("asset-relationships", "Asset Relationships", "asset-management", Crud),
        ("work-orders", "Work Orders", "maintenance", [.. WithApprove, "assign", "close"]),
        ("preventive-maintenance", "Preventive Maintenance", "maintenance", WithApprove),
        ("custody-transfers", "Transfers", "movement-custody", [.. WithApprove, "transfer"]),
        ("check-out-in", "Check-out / Check-in", "movement-custody", [.. Crud, "check-out", "check-in"]),
        ("master-organization", "Organization", "master-data", WithApprove),
        ("master-people", "People", "master-data", [.. WithApprove, "bulk-import"]),
        ("master-vendor", "Vendor", "master-data", WithApprove),
        ("user-management", "User Management", "administration", [.. WithApprove, "reset-password"]),
        ("people-master", "People Master", "people-identity", [.. WithApprove, "bulk-import", "export-personal"]),
        ("biometric-credentials", "Biometric & Credentials", "people-identity", WithApprove),
        ("shifts-rosters", "Shifts & Rosters", "time-attendance", WithApprove),
        ("attendance-logs", "Attendance Logs", "time-attendance", [.. WithApprove, "override-approval"]),
        ("access-zones", "Access Zones", "physical-access", WithApprove),
        ("door-controllers", "Door Controllers", "physical-access", [.. WithApprove, "emergency-unlock"]),
        ("visitor-registration", "Visitor Registration", "visitor-management", [.. WithApprove, "reopen-closed"]),
        ("visitor-passes", "Visitor Passes", "visitor-management", WithApprove),
        ("sensors-readings", "Sensors & Readings", "environment-monitoring", WithApprove),
        ("environment-alerts", "Environment Alerts", "environment-monitoring", WithApprove)
    ];

    /// <summary>Fields field rules and data-scope policies work on: (module key, field key, label, sensitive).</summary>
    public static readonly (string Module, string Key, string Label, bool Sensitive)[] Fields =
    [
        ("asset-management", "purchase_cost", "Purchase cost", true),
        ("asset-management", "book_value", "Book value", true),
        ("asset-management", "serial_number", "Serial number", false),
        ("asset-register", "purchase_cost", "Purchase cost", true),
        ("asset-register", "book_value", "Book value", true),
        ("asset-register", "warranty_expiry", "Warranty expiry", false),
        ("contracts-erp", "contract_value", "Contract value", true),
        ("contracts-erp", "payment_terms", "Payment terms", true),
        ("master-people", "salary", "Salary", true),
        ("master-people", "national_id", "National ID", true),
        ("master-people", "personal_phone", "Personal phone", true),
        ("master-people", "date_of_birth", "Date of birth", true),
        ("master-vendor", "bank_account", "Bank account", true),
        ("master-vendor", "tax_number", "Tax number", true),
        ("people-identity", "aadhaar_number", "Aadhaar number", true),
        ("people-identity", "mobile_number", "Mobile number", true),
        ("people-identity", "basic_salary", "Basic salary", true),
        ("visitor-management", "passport_number", "Visitor passport number", true),
        ("visitor-management", "mobile_number", "Visitor mobile number", true),
        ("physical-access", "card_number", "Card number", false),
        ("time-attendance", "overtime_hours", "Overtime hours", false)
    ];

    /// <summary>Modules whose sensitive fields are about people (the others are financial).</summary>
    private static readonly string[] PersonalModules = ["master-people", "people-identity", "visitor-management"];

    public static bool IsPersonal(RbacModule module, string field) =>
        PersonalModules.Contains(module.Key) && module.Fields.Any(f => f.Sensitive && f.Key.Equals(field, StringComparison.OrdinalIgnoreCase));

    /// <summary>What a special action is called on screen and what it lets somebody do.</summary>
    public static (string Label, string? Note) Describe(string action) => action switch
    {
        "bulk-import" => ("Bulk import records", "Upload CSV / Excel files"),
        "override-approval" => ("Override approvals", "Approve on behalf of an absent approver"),
        "export-personal" => ("Export personal data", "Include personal fields in exports"),
        "reopen-closed" => ("Re-open closed records", "Work again on records that were closed"),
        "emergency-unlock" => ("Emergency door unlock", "Trigger a site-wide door release"),
        "manage-watchlist" => ("Manage visitor watch list", "Add or remove people on the watch list"),
        "manage-security" => ("Manage security", "Change users, roles and security settings"),
        "reset-password" => ("Reset passwords", "Send password reset links"),
        "transfer" => ("Transfer", "Move records between sites or holders"),
        "dispose" => ("Dispose", "Retire and write off records"),
        "assign" => ("Assign", "Give work to people"),
        "close" => ("Close", "Close finished work"),
        "check-out" => ("Check out", "Hand items out"),
        "check-in" => ("Check in", "Take items back"),
        "sync" => ("Synchronise", "Start an exchange with the ERP"),
        "schedule" => ("Schedule", "Plan automatic runs"),
        RbacActions.Configure => ("Configure", "Change how the module works"),
        _ => (char.ToUpperInvariant(action[0]) + action[1..].Replace('-', ' '), null)
    };

    public static async Task SeedAsync(RbacModuleRepository modules, RbacRoleRepository roles, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        for (var i = 0; i < Modules.Length; i++)
        {
            var (key, name, category, actions) = Modules[i];
            await modules.UpsertSharedAsync(new RbacModule
            {
                Key = key, Name = name, Category = category, Actions = [.. actions], SortOrder = (i + 1) * 10, CreatedAt = now, CreatedBy = RbacAuditContext.System.Actor,
                Fields = FieldsOf(key)
            }, cancellationToken);
        }

        for (var i = 0; i < SubModules.Length; i++)
        {
            var (key, name, parent, actions) = SubModules[i];
            var parentIndex = Array.FindIndex(Modules, m => m.Key == parent);
            await modules.UpsertSharedAsync(new RbacModule
            {
                Key = key, Name = name, Category = Modules[parentIndex].Category, ParentKey = parent, Actions = [.. actions], SortOrder = (parentIndex + 1) * 10 + 1 + i,
                CreatedAt = now, CreatedBy = RbacAuditContext.System.Actor, Fields = FieldsOf(key)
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

    private static List<RbacModuleField> FieldsOf(string module) =>
        Fields.Where(f => f.Module == module).Select(f => new RbacModuleField { Key = f.Key, Label = f.Label, Sensitive = f.Sensitive }).ToList();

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
