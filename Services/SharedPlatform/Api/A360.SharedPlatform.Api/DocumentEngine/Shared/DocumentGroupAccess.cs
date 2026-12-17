namespace A360.SharedPlatform.Api.DocumentEngine.Shared;

/// <summary>
/// What one user group column or access policy lets its members do, and on which documents: all, or those in these
/// folders (and below), of these types, with these tags, owned by these users, or linked to records of these modules (ids).
/// </summary>
public sealed record DocumentGroupGrant(
    string Source,
    IReadOnlySet<string> Actions,
    bool All,
    IReadOnlySet<string> FolderIds,
    IReadOnlySet<string> Categories,
    IReadOnlySet<string> Tags,
    IReadOnlySet<string> OwnerKeys,
    IReadOnlySet<string> DocumentIds)
{
    public bool Covers(PlatformDocument document) =>
        All
        || (document.FolderIds.Count > 0 && document.FolderIds.Any(FolderIds.Contains))
        || (document.Category is { } category && Categories.Contains(category))
        || document.Tags.Any(Tags.Contains)
        || document.OwnerKeys.Any(OwnerKeys.Contains)
        || DocumentIds.Contains(document.Id);
}

/// <summary>
/// Access Control › User Groups and Access Policies, applied: a person's active groups (as a user or through a role) give
/// the matrix's actions in each scope, and the active policies of those groups give their permissions on what they cover.
/// They add to module permissions on documents shared with Everyone; Restricted documents stay with their owner and the
/// people they are shared with. Worked out once per request.
/// </summary>
public sealed class DocumentGroupAccess(DocumentGroupRepository groups, DocumentPolicyRepository policies, DocumentLinkRepository links)
{
    private string? _cacheKey;
    private IReadOnlyList<DocumentGroupGrant> _cache = [];

    public async Task<IReadOnlyList<DocumentGroupGrant>> GrantsAsync(PlatformCaller caller, CancellationToken cancellationToken)
    {
        if (caller.Actor.FullAccess || caller.Actor.IsService)
        {
            return [];
        }

        var keys = caller.Actor.AssigneeKeys;
        var cacheKey = caller.ClientId + "|" + string.Join(",", keys);
        if (_cacheKey == cacheKey)
        {
            return _cache;
        }

        var mine = await groups.OfMemberAsync(caller.ClientId, keys, cancellationToken);
        var grants = new List<DocumentGroupGrant>();
        foreach (var group in mine)
        {
            foreach (var permission in group.Permissions.Where(p => p.Actions.Count > 0))
            {
                var all = permission.Scope == DocumentAccessScopes.All;
                grants.Add(Grant($"group {group.Name}: {permission.ScopeName}", permission.Actions, all, folders: all ? [] : [permission.Scope]));
            }
        }

        var groupPolicies = await policies.ActiveForGroupsAsync(mine.Select(g => g.Id).ToList(), cancellationToken);
        var referenced = await groups.ByIdsAsync(groupPolicies.SelectMany(p => p.Scopes).Where(s => s.Type == DocumentScopeItems.Group).Select(s => s.Value), cancellationToken);
        var modules = groupPolicies.SelectMany(p => p.Scopes).Where(s => s.Type == DocumentScopeItems.Module).Select(s => s.Value).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var moduleDocuments = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var module in modules)
        {
            moduleDocuments[module] = await links.DocumentIdsOfModulesAsync(caller.ClientId, [module], cancellationToken);
        }

        foreach (var policy in groupPolicies.Where(p => p.Permissions.Count > 0))
        {
            string[] Of(string type) => policy.Scopes.Where(s => s.Type == type).Select(s => s.Value).ToArray();
            var owners = policy.Scopes.Where(s => s.Type == DocumentScopeItems.User).SelectMany(s => s.Keys)
                .Concat(referenced.Where(g => Of(DocumentScopeItems.Group).Contains(g.Id) && g.Status == DocumentGroupStatus.Active)
                    .SelectMany(g => g.MemberKeys).Where(k => k.StartsWith("user:", StringComparison.Ordinal)));
            grants.Add(Grant($"policy {policy.Name}", policy.Permissions, false, Of(DocumentScopeItems.Folder), Of(DocumentScopeItems.DocumentType),
                Of(DocumentScopeItems.Tag), owners, Of(DocumentScopeItems.Module).SelectMany(m => moduleDocuments.GetValueOrDefault(m) ?? [])));
        }

        _cacheKey = cacheKey;
        _cache = grants;
        return grants;
    }

    /// <summary>The level user groups / policies give on an Everyone document (None otherwise).</summary>
    public static string LevelOf(PlatformDocument document, IReadOnlyList<DocumentGroupGrant> grants) =>
        DocumentPermissions.LevelOf(ActionsOn(document, grants));

    /// <summary>What the caller's groups / policies let them do with the document (nothing on Restricted documents).</summary>
    public static IReadOnlySet<string> ActionsOn(PlatformDocument document, IReadOnlyList<DocumentGroupGrant> grants) =>
        document.Visibility != DocumentVisibility.Everyone
            ? new HashSet<string>()
            : grants.Where(g => g.Covers(document)).SelectMany(g => g.Actions).ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>What the caller's groups let them see, for list queries.</summary>
    public static DocumentGroupScope ScopeOf(IReadOnlyList<DocumentGroupGrant> grants) => new(
        grants.Any(g => g.All),
        grants.SelectMany(g => g.FolderIds).ToHashSet(),
        grants.SelectMany(g => g.Categories).ToHashSet(StringComparer.OrdinalIgnoreCase),
        grants.SelectMany(g => g.Tags).ToHashSet(StringComparer.OrdinalIgnoreCase),
        grants.SelectMany(g => g.OwnerKeys).ToHashSet(),
        grants.SelectMany(g => g.DocumentIds).ToHashSet());

    /// <summary>True when a group gives Upload in the folder (or everywhere).</summary>
    public static bool CanUploadTo(DocumentFolder folder, IReadOnlyList<DocumentGroupGrant> grants) =>
        grants.Any(g => g.Actions.Contains(DocumentPermissions.Upload) && (g.All || folder.AncestorIds.Append(folder.Id).Any(g.FolderIds.Contains)));

    private static DocumentGroupGrant Grant(
        string source, IEnumerable<string> actions, bool all, IEnumerable<string>? folders = null, IEnumerable<string>? categories = null,
        IEnumerable<string>? tags = null, IEnumerable<string>? owners = null, IEnumerable<string>? documents = null) =>
        new(source, actions.ToHashSet(StringComparer.OrdinalIgnoreCase), all, (folders ?? []).ToHashSet(),
            (categories ?? []).ToHashSet(StringComparer.OrdinalIgnoreCase), (tags ?? []).ToHashSet(StringComparer.OrdinalIgnoreCase),
            (owners ?? []).ToHashSet(), (documents ?? []).ToHashSet());
}

public static class DocumentAccessScopes
{
    /// <summary>The "All Documents" column of the permission matrix.</summary>
    public const string All = "all";

    public const string AllName = "All Documents";
}
