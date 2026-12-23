namespace A360.SharedPlatform.Api.RbacSecurityEngine.RolesPermissions;

/// <summary>
/// Changing a role's permissions row by row, as the Permissions, Module Access and Action Rights grids do. A grid only
/// touches its own columns, so what the others set stays. A sub-module without a permission of its own follows its
/// module; a row that says something else gives it one, and one that says the same takes it away again.
/// </summary>
public sealed class RbacRoleGrid(RbacRole role, IReadOnlyDictionary<string, RbacModule> modules)
{
    private readonly List<RbacPermission> _list = role.Permissions.Select(SaveRbacRoleRequest.Copy).ToList();

    public RbacRole Role => role;

    private static string Key(string? key) => key?.Trim().ToLowerInvariant() ?? "";

    /// <summary>The actions of the grid's columns for some modules. Without any of them a module is closed, whatever else it had.</summary>
    public RbacRoleGrid Columns(IEnumerable<RbacPermission>? rows, string[] columns)
    {
        Merge(rows, a => columns.Contains(a, StringComparer.OrdinalIgnoreCase), (chosen, kept) => chosen.Count == 0 ? [] : [.. chosen, .. kept]);
        return this;
    }

    /// <summary>Special rights; one of them brings view with it, as it's no use without.</summary>
    public RbacRoleGrid Rights(IEnumerable<RbacPermission>? rows)
    {
        Merge(rows, RbacActions.IsRight, (chosen, kept) => chosen.Count > 0 && !kept.Contains(RbacActions.View) ? [RbacActions.View, .. kept, .. chosen] : [.. kept, .. chosen]);
        return this;
    }

    /// <summary>Opens modules (with view, if nothing yet) or closes them; a module closes with its sub-modules.</summary>
    public RbacRoleGrid Access(IEnumerable<RbacModuleAccessChange>? changes)
    {
        foreach (var change in changes ?? [])
        {
            var key = Key(change.ModuleKey);
            var current = _list.FirstOrDefault(p => p.ModuleKey == key);
            var parent = modules.GetValueOrDefault(key)?.ParentKey;
            if (!change.Enabled)
            {
                _list.RemoveAll(p => p.ModuleKey == key || modules.GetValueOrDefault(p.ModuleKey)?.ParentKey == key);
                if (parent is not null) _list.Add(new RbacPermission { ModuleKey = key });
            }
            else if (current is null or { Actions.Count: 0 })
            {
                if (current is not null) _list.Remove(current);
                if (parent is null || !_list.Any(p => p.ModuleKey == parent && p.Actions.Count > 0))
                    _list.Add(new RbacPermission { ModuleKey = key, Actions = [RbacActions.View], Scope = change.Scope ?? RbacScopes.All });
            }
            else if (change.Scope is not null)
            {
                current.Scope = change.Scope;
            }
        }

        return this;
    }

    public SaveRbacRoleRequest Request() => SaveRbacRoleRequest.From(role) with { Permissions = _list };

    private void Merge(IEnumerable<RbacPermission>? rows, Func<string, bool> mine, Func<List<string>, List<string>, List<string>> join)
    {
        var touched = new List<(RbacModule Module, string? Scope)>();
        foreach (var row in rows ?? [])
        {
            var key = Key(row.ModuleKey);
            var module = modules.GetValueOrDefault(key);
            var current = module is null ? null : RbacAccessEvaluator.PermissionFor(role, module);
            var actions = join(RbacText.List(row.Actions).Select(a => a.ToLowerInvariant()).Where(mine).ToList(), current?.Actions.Where(a => !mine(a)).ToList() ?? []);
            _list.RemoveAll(p => p.ModuleKey == key);
            if (actions.Count > 0 || module?.ParentKey is not null)
                _list.Add(new RbacPermission { ModuleKey = key, Actions = actions, Scope = current?.Scope ?? RbacScopes.All });
            if (module?.ParentKey is not null) touched.Add((module, current?.Scope));
        }

        foreach (var (module, scope) in touched)
        {
            var own = _list.First(p => p.ModuleKey == module.Key);
            var parent = _list.FirstOrDefault(p => p.ModuleKey == module.ParentKey);
            if (parent is null) continue;
            if (scope is null && own.Actions.Count > 0) own.Scope = parent.Scope;
            var followed = parent.Actions.Where(a => module.Actions.Contains(a, StringComparer.OrdinalIgnoreCase)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (followed.SetEquals(own.Actions) && (own.Actions.Count == 0 || own.Scope == parent.Scope)) _list.Remove(own);
        }
    }
}
