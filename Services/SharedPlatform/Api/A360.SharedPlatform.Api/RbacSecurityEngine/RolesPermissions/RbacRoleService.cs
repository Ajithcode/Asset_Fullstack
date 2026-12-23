namespace A360.SharedPlatform.Api.RbacSecurityEngine.RolesPermissions;

public sealed record SaveRbacRoleRequest(
    string? Code, string? Name, string? Description, string? Status, bool? FullAccess, List<RbacPermission>? Permissions, List<string>? ConflictingRoleCodes,
    RbacDataAccess? DataAccess = null, List<RbacFieldRule>? FieldRules = null)
{
    /// <summary>Everything the role has now (to change one part of it).</summary>
    public static SaveRbacRoleRequest From(RbacRole r) => new(
        r.Code, r.Name, r.Description, r.Status, r.FullAccess, r.Permissions.Select(Copy).ToList(), [.. r.ConflictingRoleCodes], r.DataAccess,
        r.FieldRules.Select(f => new RbacFieldRule { ModuleKey = f.ModuleKey, Field = f.Field, Access = f.Access }).ToList());

    public static RbacPermission Copy(RbacPermission p) => new() { ModuleKey = p.ModuleKey, Actions = [.. p.Actions], Scope = p.Scope };
}

/// <summary>Who changes a role, for the rules on shared roles and for the audit trail.</summary>
public sealed record RbacRoleActor(string? ClientId, string? TenantId, bool FullAccess, RbacAuditContext Audit)
{
    public static RbacRoleActor Of(PlatformCaller caller, HttpContext context) => new(caller.ClientId, caller.TenantId, caller.Actor.FullAccess, RbacAuditContext.Of(caller, context));
}

/// <summary>
/// Roles: create, change (whole or one tab at a time), clone and delete, with the rules: codes unique and fixed, known
/// modules and actions, one permission per module, Data Access and field rules valid, separation of duties respected by
/// current holders, the Administrator role keeps full access, system roles stay, shared roles change only for
/// administrators. Every change is audited with the fields changed.
/// </summary>
public sealed class RbacRoleService(
    RbacRoleRepository roles,
    RbacUserRepository users,
    RbacModuleRepository modules,
    RbacAccessPolicyRepository policies,
    RbacNumbers numbers,
    RbacAuditTrail audit,
    TimeProvider? clock = null,
    IRbacPrivilegeNotifier? notifier = null)
{
    public const string Entity = "RbacRole";

    private DateTime Now() => (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;

    public async Task<RbacRole> CreateAsync(SaveRbacRoleRequest request, RbacRoleActor actor, CancellationToken cancellationToken)
    {
        var now = Now();
        var role = new RbacRole
        {
            Status = RbacRoleStatus.Active, ClientId = actor.ClientId, TenantId = actor.TenantId, CreatedAt = now, CreatedBy = actor.Audit.Actor, UpdatedAt = now,
            UpdatedBy = actor.Audit.Actor
        };
        await ApplyAsync(role, request, actor.ClientId, cancellationToken);
        role.Code ??= await numbers.RoleAsync(actor.ClientId, cancellationToken);
        role = await roles.CreateAsync(role, cancellationToken);
        await audit.RecordAsync(actor.Audit, actor.ClientId, new RbacAuditRecord(
            RbacAuditCategories.Role, "Created", Entity, role.Id, $"{role.Code} {role.Name}", Changes: RbacChanges.Between(null, Snapshot(role))), cancellationToken);
        return role;
    }

    /// <summary>Changes the role with what <paramref name="change"/> makes of its current state.</summary>
    public async Task<RbacRole> UpdateAsync(string id, Func<RbacRole, SaveRbacRoleRequest> change, RbacRoleActor actor, CancellationToken cancellationToken)
    {
        var role = await EditableAsync(id, actor, cancellationToken);
        var before = Snapshot(role);
        await ApplyAsync(role, change(role), actor.ClientId, cancellationToken);
        role.UpdatedAt = Now();
        role.UpdatedBy = actor.Audit.Actor;
        await roles.UpdateAsync(role.Id, role, cancellationToken);
        var changes = RbacChanges.Between(before, Snapshot(role));
        if (changes.Count > 0)
        {
            var action = changes.Any(c => c.Field.StartsWith("Permission", StringComparison.Ordinal) || c.Field == "FullAccess") ? "PermissionsChanged"
                : changes.All(c => c.Field.StartsWith("Field:", StringComparison.Ordinal)) ? "FieldRulesChanged"
                : changes.All(c => c.Field.StartsWith("DataAccess", StringComparison.Ordinal)) ? "DataAccessChanged" : "Updated";
            await audit.RecordAsync(actor.Audit, actor.ClientId, new RbacAuditRecord(RbacAuditCategories.Role, action, Entity, role.Id, $"{role.Code} {role.Name}",
                $"Modified role '{role.Name}' ({changes.Count} change{(changes.Count == 1 ? "" : "s")})", changes), cancellationToken);
            if (notifier is not null && (action != "Updated" || changes.Any(c => c.Field == "Status" || c.Field.StartsWith("DataAccess", StringComparison.Ordinal))))
            {
                await notifier.ChangedAsync(actor.ClientId, actor.TenantId, $"Role {role.Name} changed",
                    $"{actor.Audit.Actor} changed what the role {role.Name} allows ({string.Join(", ", changes.Select(c => c.Field).Take(10))}{(changes.Count > 10 ? ", …" : "")}).",
                    role.Code, cancellationToken);
            }
        }

        return role;
    }

    /// <summary>Changes the role's permissions with rows of one of its grids (see <see cref="RbacRoleGrid"/>).</summary>
    public async Task<RbacRole> UpdateGridAsync(
        string id, Func<RbacRoleGrid, SaveRbacRoleRequest> change, RbacRoleActor actor, CancellationToken cancellationToken)
    {
        var known = (await modules.SearchAsync(actor.ClientId, null, null, cancellationToken)).GroupBy(m => m.Key)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(m => m.ClientId is not null).First());
        return await UpdateAsync(id, role =>
        {
            if (role.FullAccess) throw PlatformException.Conflict($"{role.Name} has full access to everything; take full access away to choose permissions.");
            return change(new RbacRoleGrid(role, known));
        }, actor, cancellationToken);
    }

    public async Task<RbacRole> CloneAsync(
        string id, string? code, string? name, RbacRoleActor actor, CancellationToken cancellationToken, string? description = null, string? status = null)
    {
        var source = await roles.GetVisibleAsync(id, actor.ClientId, cancellationToken) ?? throw PlatformException.NotFound("Role not found.");
        if (RbacText.Clean(name) is null)
        {
            // "Store user (copy)", "Store user (copy 2)", …
            name = $"{source.Name} (copy)";
            for (var i = 2; await roles.NameTakenAsync(name, actor.ClientId, null, cancellationToken); i++) name = $"{source.Name} (copy {i})";
        }

        var copy = SaveRbacRoleRequest.From(source) with { Code = code, Name = name, Status = status ?? RbacRoleStatus.Active, Description = description ?? source.Description };
        return await CreateAsync(copy, actor, cancellationToken);
    }

    public async Task DeleteAsync(string id, RbacRoleActor actor, CancellationToken cancellationToken)
    {
        var role = await EditableAsync(id, actor, cancellationToken);
        if (role.IsSystem) throw PlatformException.Conflict($"{role.Name} is a system role and can't be deleted.");
        var holders = await users.CountWithRoleAsync(role.Code, actor.ClientId, cancellationToken);
        if (holders > 0) throw PlatformException.Conflict($"{holders} user(s) still hold {role.Code}. Take it from them first, or set the role Inactive.");
        var rules = await policies.CountNamingRoleAsync(role.Code, actor.ClientId, cancellationToken);
        if (rules > 0) throw PlatformException.Conflict($"{rules} access policy rule(s) name {role.Code}. Change them first.");

        role.IsDeleted = true;
        role.UpdatedAt = Now();
        role.UpdatedBy = actor.Audit.Actor;
        await roles.UpdateAsync(role.Id, role, cancellationToken);
        await audit.RecordAsync(actor.Audit, actor.ClientId, new RbacAuditRecord(RbacAuditCategories.Role, "Deleted", Entity, role.Id, $"{role.Code} {role.Name}"), cancellationToken);
    }

    /// <summary>The role, if the actor may change it (a shared role only an administrator).</summary>
    public async Task<RbacRole> EditableAsync(string id, RbacRoleActor actor, CancellationToken cancellationToken) =>
        await roles.GetVisibleAsync(id, actor.ClientId, cancellationToken) is { } role && (role.ClientId == actor.ClientId || actor.FullAccess)
            ? role : throw PlatformException.NotFound("Role not found.");

    private async Task ApplyAsync(RbacRole role, SaveRbacRoleRequest request, string? clientId, CancellationToken cancellationToken)
    {
        var errors = new RbacErrors();
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > 100) errors.Add("Name", "Name is required (at most 100 characters)");
        else if (!request.Name.Trim().Equals(role.Name, StringComparison.OrdinalIgnoreCase) && await roles.NameTakenAsync(request.Name.Trim(), clientId, role.Id, cancellationToken))
            errors.Add("Name", $"There is already a role named {request.Name.Trim()}");
        if (request.Description?.Length > 1000) errors.Add("Description", "Description is at most 1000 characters");

        var code = RbacText.Clean(request.Code)?.ToUpperInvariant();
        if (code is not null && role.Id is not null && !code.Equals(role.Code, StringComparison.OrdinalIgnoreCase)) errors.Add("Code", "A role's code can't change: users refer to it");
        else if (code is not null && !RbacText.IsCode(code)) errors.Add("Code", "Code is at most 30 letters, digits, '-' or '_'");
        else if (code is not null && role.Id is null && await roles.CodeTakenAsync(code, clientId, null, cancellationToken)) errors.Add("Code", $"There is already a role {code}");

        var status = RbacText.Pick(request.Status, RbacRoleStatus.All, role.Status ?? RbacRoleStatus.Active);
        if (status.Length == 0) errors.Add("Status", "Status is Active or Inactive");
        var fullAccess = request.FullAccess ?? role.FullAccess;
        if (role.Code == RbacStandardCatalogue.AdministratorRole && role.IsSystem && (!fullAccess || status != RbacRoleStatus.Active))
            errors.Add("FullAccess", "The Administrator role always has full access and stays active");

        // Permissions: known modules and their actions only; one entry per module.
        List<RbacPermission> permissions = fullAccess ? [] : (request.Permissions ?? role.Permissions).Select(SaveRbacRoleRequest.Copy).ToList();
        var fieldRules = fullAccess ? [] : (request.FieldRules ?? role.FieldRules).ToList();
        Dictionary<string, RbacModule> known = permissions.Count == 0 && fieldRules.Count == 0 ? []
            : (await modules.SearchAsync(clientId, null, null, cancellationToken)).GroupBy(m => m.Key).ToDictionary(g => g.Key, g => g.OrderByDescending(m => m.ClientId is not null).First());
        foreach (var permission in permissions)
        {
            permission.ModuleKey = permission.ModuleKey?.Trim().ToLowerInvariant() ?? "";
            permission.Actions = RbacText.List(permission.Actions).Select(a => a.ToLowerInvariant()).Distinct().ToList();
            permission.Scope = RbacText.Pick(permission.Scope, RbacScopes.Ordered, RbacScopes.All);
            if (!known.TryGetValue(permission.ModuleKey, out var module)) { errors.Add("Permissions", $"There is no module \"{permission.ModuleKey}\""); continue; }
            if (permission.Actions.Count == 0 && module.ParentKey is null) errors.Add("Permissions", $"{module.Name}: choose at least one action");
            foreach (var unknown in permission.Actions.Where(a => !module.Actions.Contains(a))) errors.Add("Permissions", $"{module.Name} has no action \"{unknown}\" ({RbacText.Join(module.Actions)})");
            if (permission.Scope.Length == 0) errors.Add("Permissions", $"{module.Name}: scope is one of {RbacText.Join(RbacScopes.Ordered)}");
        }

        foreach (var duplicate in permissions.GroupBy(p => p.ModuleKey).Where(g => g.Key.Length > 0 && g.Count() > 1))
            errors.Add("Permissions", $"Module \"{duplicate.Key}\" is listed more than once");

        // A sub-module closed under a module that isn't open says nothing.
        permissions.RemoveAll(p => p.Actions.Count == 0 && known.GetValueOrDefault(p.ModuleKey) is { ParentKey: { } parent }
            && !permissions.Any(o => o.ModuleKey == parent && o.Actions.Count > 0));

        var rules = CheckFieldRules(fieldRules, known, errors);
        var dataAccess = CheckDataAccess(request.DataAccess ?? role.DataAccess ?? new RbacDataAccess(), errors);

        // Separation of duties: conflicting roles must exist, and nobody may already hold both.
        var conflicts = RbacText.List(request.ConflictingRoleCodes ?? role.ConflictingRoleCodes).Select(c => c.ToUpperInvariant()).ToList();
        var ownCode = code ?? role.Code;
        if (ownCode is not null && conflicts.Contains(ownCode, StringComparer.OrdinalIgnoreCase)) errors.Add("ConflictingRoleCodes", "A role can't conflict with itself");
        var found = await roles.GetByCodesAsync(conflicts, clientId, cancellationToken);
        foreach (var missing in conflicts.Where(c => !found.ContainsKey(c))) errors.Add("ConflictingRoleCodes", $"There is no role {missing}");
        if (ownCode is not null && role.Id is not null)
        {
            foreach (var other in conflicts.Where(found.ContainsKey))
            {
                var both = (await users.WithRoleAsync(ownCode, clientId, cancellationToken)).Where(u => u.RoleCodes.Contains(other, StringComparer.OrdinalIgnoreCase)).ToList();
                if (both.Count > 0) errors.Add("ConflictingRoleCodes", $"{RbacText.Join(both.Take(5).Select(u => u.UserName))} already hold both {ownCode} and {other}");
            }
        }

        if (errors.Count > 0)
        {
            throw new RbacValidationException(errors);
        }

        role.Code = code ?? role.Code!;   // null for a new role until it is numbered
        role.Name = request.Name!.Trim();
        role.Description = RbacText.Clean(request.Description);
        role.Status = status;
        role.FullAccess = fullAccess;
        role.Permissions = permissions;
        role.ConflictingRoleCodes = conflicts.Select(c => found[c].Code).ToList();
        role.FieldRules = rules;
        role.DataAccess = dataAccess;
    }

    private static List<RbacFieldRule> CheckFieldRules(List<RbacFieldRule> rules, IReadOnlyDictionary<string, RbacModule> known, RbacErrors errors)
    {
        if (rules.Count > 500) errors.Add("FieldRules", "At most 500 field rules");
        var result = new List<RbacFieldRule>();
        foreach (var rule in rules)
        {
            var key = rule.ModuleKey?.Trim().ToLowerInvariant() ?? "";
            var field = rule.Field?.Trim() ?? "";
            var access = RbacText.Pick(rule.Access, RbacFieldAccess.Ordered, "");
            if (!known.TryGetValue(key, out var module)) { errors.Add("FieldRules", $"There is no module \"{key}\""); continue; }
            if (!RbacText.IsFieldKey(field)) { errors.Add("FieldRules", $"{module.Name}: \"{field}\" isn't a field key (letters, digits, '-', '_', '.')"); continue; }
            if (module.Fields.Count > 0 && module.Fields.FirstOrDefault(f => f.Key.Equals(field, StringComparison.OrdinalIgnoreCase)) is not { } declared)
            {
                errors.Add("FieldRules", $"{module.Name} has no field \"{field}\"");
                continue;
            }
            else if (module.Fields.Count > 0) field = module.Fields.First(f => f.Key.Equals(field, StringComparison.OrdinalIgnoreCase)).Key;

            if (access.Length == 0) { errors.Add("FieldRules", $"{module.Name} · {field}: access is one of {RbacText.Join(RbacFieldAccess.Ordered)}"); continue; }
            result.Add(new RbacFieldRule { ModuleKey = key, Field = field, Access = access });
        }

        foreach (var duplicate in result.GroupBy(r => $"{r.ModuleKey}/{r.Field.ToLowerInvariant()}").Where(g => g.Count() > 1))
            errors.Add("FieldRules", $"{duplicate.Key} is listed more than once");
        return result;
    }

    private static RbacDataAccess CheckDataAccess(RbacDataAccess input, RbacErrors errors)
    {
        var scope = RbacText.Pick(input.OrganizationScope, RbacOrganizationScopes.All, RbacOrganizationScopes.AllSites);
        if (scope.Length == 0) errors.Add("DataAccess.OrganizationScope", $"One of {RbacText.Join(RbacOrganizationScopes.All)}");
        var sites = scope == RbacOrganizationScopes.SpecificSites ? RbacText.List(input.SiteIds) : [];
        if (scope == RbacOrganizationScopes.SpecificSites && sites.Count is 0 or > 500) errors.Add("DataAccess.SiteIds", "Choose 1 to 500 sites");
        var dataScope = RbacText.Pick(input.DataScope, RbacDataScopes.All, RbacDataScopes.AllData);
        if (dataScope.Length == 0) errors.Add("DataAccess.DataScope", $"One of {RbacText.Join(RbacDataScopes.All)}");
        var ranges = RbacText.List(input.IpRanges);
        if (ranges.Count > 100) errors.Add("DataAccess.IpRanges", "At most 100 addresses or ranges");
        foreach (var bad in ranges.Where(r => !RbacNetwork.TryParseRange(r, out _))) errors.Add("DataAccess.IpRanges", $"\"{bad}\" isn't an address or CIDR range (e.g. 10.20.0.0/16)");
        var time = RbacTime.Check(input.TimeAccess ?? new RbacTimeWindow(), "DataAccess.TimeAccess", errors) ?? new RbacTimeWindow();
        return new RbacDataAccess { OrganizationScope = scope, SiteIds = sites, DataScope = dataScope, IpRanges = ranges, TimeAccess = time };
    }

    public static Dictionary<string, string?> Snapshot(RbacRole r)
    {
        var data = r.DataAccess ?? new RbacDataAccess();
        var snapshot = new Dictionary<string, string?>
        {
            ["Name"] = r.Name, ["Description"] = r.Description, ["Status"] = r.Status, ["FullAccess"] = RbacChanges.Text(r.FullAccess),
            ["ConflictingRoles"] = RbacChanges.Text(r.ConflictingRoleCodes),
            ["DataAccess.OrganizationScope"] = data.OrganizationScope + (data.SiteIds.Count > 0 ? $" ({RbacChanges.Text(data.SiteIds)})" : ""),
            ["DataAccess.DataScope"] = data.DataScope, ["DataAccess.IpRestriction"] = data.IpRanges.Count == 0 ? "Not configured" : RbacChanges.Text(data.IpRanges),
            ["DataAccess.TimeAccess"] = RbacTime.Describe(data.TimeAccess)
        };
        foreach (var permission in r.Permissions)
        {
            snapshot[$"Permission:{permission.ModuleKey}"] = permission.Actions.Count == 0 ? "Closed" : $"{RbacChanges.Text(permission.Actions)} ({permission.Scope})";
        }

        foreach (var rule in r.FieldRules)
        {
            snapshot[$"Field:{rule.ModuleKey}.{rule.Field}"] = rule.Access;
        }

        return snapshot;
    }
}
