namespace A360.SharedPlatform.Api.DocumentEngine.AccessControl;

public sealed record GrantRequest(string? Type, string? Principal, string? Level);

public sealed record SetDocumentAccessCommand(string? Visibility, List<GrantRequest>? Grants);

/// <summary>What a caller sees of a document's access: everyone sees their own level; managers see the grants.</summary>
public sealed record DocumentAccessView(string DocumentId, string Code, string Owner, string Visibility, string MyLevel, IReadOnlyList<DocumentGrant>? Grants);

/// <summary>
/// Access Control: a document is for Everyone (by module permissions) or Restricted (owner and grants only); grants give
/// a user or a role View, Edit or Manage. Managers change access and the owner, and see who did what (activity).
/// </summary>
public sealed class DocumentAccessService(DocumentRecords records, DocumentActivityRepository activity, PlatformUsers users)
{
    public const int MaxGrants = 50;

    public async Task<DocumentAccessView> GetAsync(string id, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var (document, level) = await records.GetAsync(id, caller, DocumentAccessLevels.View, cancellationToken);
        return View(document, level);
    }

    public async Task<DocumentAccessView> SetAsync(string id, SetDocumentAccessCommand command, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var (document, _) = await records.GetAsync(id, caller, DocumentAccessLevels.Manage, cancellationToken);
        var visibility = DocumentVisibility.All.FirstOrDefault(v => v.Equals(DocumentText.Clean(command.Visibility) ?? document.Visibility, StringComparison.OrdinalIgnoreCase))
                         ?? throw PlatformException.Invalid($"Visibility is {string.Join(" or ", DocumentVisibility.All)}");
        var requested = command.Grants ?? document.Grants.Select(g => new GrantRequest(g.Type, g.Principal, g.Level)).ToList();
        if (requested.Count > MaxGrants)
        {
            throw PlatformException.Invalid($"At most {MaxGrants} grants per document; share with a role instead");
        }

        var now = DateTime.UtcNow;
        var grants = new List<DocumentGrant>();
        foreach (var request in requested)
        {
            var grant = await GrantAsync(request, caller, now, cancellationToken);
            var kept = document.Grants.FirstOrDefault(g => g.Type == grant.Type && g.Keys.Intersect(grant.Keys).Any() && g.Level == grant.Level);
            if (kept is not null)
            {
                // Unchanged grants keep who gave them and when.
                grant.GrantedBy = kept.GrantedBy;
                grant.GrantedAt = kept.GrantedAt;
            }

            var same = grants.FirstOrDefault(g => g.Type == grant.Type && g.Keys.Intersect(grant.Keys).Any());
            if (same is null) grants.Add(grant);
            else same.Level = DocumentAccessLevels.Max(same.Level, grant.Level);
        }

        var before = Describe(document.Visibility, document.Grants);
        document.Visibility = visibility;
        document.Grants = grants;
        DocumentAccessPolicy.RefreshKeys(document);
        var after = Describe(visibility, grants);
        if (before != after)
        {
            await records.SaveAsync(document, caller, cancellationToken);
            await records.LogAsync(document, DocumentActions.AccessChanged, caller, cancellationToken, detail: after);
        }

        return View(document, DocumentAccessPolicy.LevelOf(document, caller));
    }

    /// <summary>Hands the document to another user; the previous owner keeps Manage access unless <paramref name="keepPreviousOwner"/> is false.</summary>
    public async Task<DocumentAccessView> SetOwnerAsync(string id, string? user, bool keepPreviousOwner, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var (document, _) = await records.GetAsync(id, caller, DocumentAccessLevels.Manage, cancellationToken);
        if (DocumentText.Clean(user, 200) is not { } key || await users.FindAsync(key, cancellationToken) is not { } owner)
        {
            throw PlatformException.Invalid($"No active user {user}");
        }

        var keys = KeysOf(owner);
        if (keys.Intersect(document.OwnerKeys).Any())
        {
            return View(document, DocumentAccessPolicy.LevelOf(document, caller));
        }

        var previous = document.Owner;
        if (keepPreviousOwner && document.OwnerKeys.Count > 0)
        {
            document.Grants.RemoveAll(g => g.Type == DocumentGrantTypes.User && g.Keys.Intersect(document.OwnerKeys).Any());
            document.Grants.Add(new DocumentGrant
            {
                Type = DocumentGrantTypes.User, Principal = previous, Name = previous, Level = DocumentAccessLevels.Manage, Keys = document.OwnerKeys,
                GrantedBy = caller.Actor.Name, GrantedAt = DateTime.UtcNow
            });
        }

        document.Grants.RemoveAll(g => g.Type == DocumentGrantTypes.User && g.Keys.Intersect(keys).Any());
        document.Owner = owner.Name ?? owner.UserName ?? owner.Key;
        document.OwnerKeys = keys;
        DocumentAccessPolicy.RefreshKeys(document);
        await records.SaveAsync(document, caller, cancellationToken);
        await records.LogAsync(document, DocumentActions.OwnerChanged, caller, cancellationToken, detail: $"{previous} → {document.Owner}");
        return View(document, DocumentAccessPolicy.LevelOf(document, caller));
    }

    public async Task<IReadOnlyList<DocumentActivity>> ActivityAsync(string id, string? action, int? limit, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var (document, _) = await records.GetAsync(id, caller, DocumentAccessLevels.Manage, cancellationToken);
        return await activity.ForDocumentAsync(document.Id, action, limit ?? 200, cancellationToken);
    }

    private async Task<DocumentGrant> GrantAsync(GrantRequest request, PlatformCaller caller, DateTime now, CancellationToken cancellationToken)
    {
        var type = DocumentGrantTypes.All.FirstOrDefault(t => t.Equals(DocumentText.Clean(request.Type), StringComparison.OrdinalIgnoreCase))
                   ?? throw PlatformException.Invalid($"A grant is for a {string.Join(" or ", DocumentGrantTypes.All)}");
        var level = DocumentAccessLevels.Grantable.FirstOrDefault(l => l.Equals(DocumentText.Clean(request.Level), StringComparison.OrdinalIgnoreCase))
                    ?? throw PlatformException.Invalid($"A grant's level is {string.Join(", ", DocumentAccessLevels.Grantable)}");
        var principal = DocumentText.Clean(request.Principal, 200) ?? throw PlatformException.Invalid("A grant names its user or role");
        if (principal.Length > 120)
        {
            throw PlatformException.Invalid("A user or role name is at most 120 characters");
        }

        if (type == DocumentGrantTypes.Role)
        {
            return new DocumentGrant
            {
                Type = type, Principal = principal, Name = principal, Level = level, Keys = ["role:" + principal.ToLowerInvariant()], GrantedBy = caller.Actor.Name, GrantedAt = now
            };
        }

        var user = await users.FindAsync(principal, cancellationToken) ?? throw PlatformException.Invalid($"No active user {principal}");
        return new DocumentGrant
        {
            Type = type, Principal = principal, Name = user.Name ?? user.UserName ?? principal, Level = level, Keys = KeysOf(user), GrantedBy = caller.Actor.Name, GrantedAt = now
        };
    }

    private static List<string> KeysOf(PlatformUser user) => DocumentAccessPolicy.UserKeys([user.Key, user.UserId, user.UserName, user.Email]);

    private static string Describe(string visibility, IEnumerable<DocumentGrant> grants) =>
        $"{visibility}; " + string.Join(", ", grants.OrderBy(g => g.Type).ThenBy(g => g.Principal, StringComparer.OrdinalIgnoreCase)
            .Select(g => $"{g.Type.ToLowerInvariant()} {g.Name ?? g.Principal}: {g.Level}")).TrimEnd();

    private static DocumentAccessView View(PlatformDocument document, string level) =>
        new(document.Id, document.Code, document.Owner, document.Visibility, level,
            level == DocumentAccessLevels.Manage ? document.Grants : null);
}
