using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;

namespace A360.SharedPlatform.Api.DocumentEngine.AccessControl;

public sealed record GroupMemberRequest(string? Type, string? Principal);

/// <summary>One column of the matrix: Scope "all" (All Documents) or a folder id, and the actions ticked.</summary>
public sealed record GroupPermissionRequest(string? Scope, List<string>? Actions);

/// <summary>Create Group / edit a group. Members and Permissions left out keep their value on PUT.</summary>
public sealed record SaveGroupRequest(string? Name, string? Description, string? Status, List<GroupMemberRequest>? Members, List<GroupPermissionRequest>? Permissions);

public sealed record SetGroupPermissionsRequest(List<GroupPermissionRequest>? Permissions);

public sealed record PolicyScopeRequest(string? Type, string? Value);

/// <summary>The Access Policy form: name, description, Applies To (group id), status, policy scope and the permissions it gives (default View).</summary>
public sealed record SavePolicyRequest(
    string? Name, string? Description, string? AppliesTo, string? Status, string? ScopeType, List<PolicyScopeRequest>? Scopes, List<string>? Permissions);

/// <summary>
/// Document Engine › Access Control: user groups (members are users, or everyone with a role), each group's permission
/// matrix (View / Upload / Edit / Approve / Delete / Manage Permissions × All Documents and folders), copy from another
/// group, access policies (a group's permissions on documents of some folders / types, modules, owners or tags), and a
/// check of what the caller may do with a document. Groups and policies add to module permissions on documents shared
/// with Everyone; Restricted documents stay with their owner and grants. Shared Platform Services permissions: View to
/// look, Create / Edit / Delete to change.
/// </summary>
public static class DocumentGroupEndpoints
{
    private const string GroupEntity = "DocumentUserGroup";
    private const string PolicyEntity = "DocumentAccessPolicy";

    public static void MapDocumentGroupEndpoints(this IEndpointRouteBuilder routes)
    {
        var access = routes.MapGroup("/api/document-engine/access").WithTags("Document Engine · Access Control");
        access.MapGet("/options", OptionsAsync).WithName("GetDocumentAccessOptions");
        access.MapGet("/check", CheckAsync).WithName("CheckDocumentAccess");
        access.MapGet("/summary", SummaryAsync).WithName("GetDocumentAccessSummary");
        access.MapGet("/people", PeopleAsync).WithName("GetDocumentAccessPeople");

        var groups = routes.MapGroup("/api/document-engine/groups").WithTags("Document Engine · Access Control");
        groups.MapGet("", ListGroupsAsync).WithName("GetDocumentGroups");
        groups.MapGet("/{id}", GetGroupAsync).WithName("GetDocumentGroup");
        groups.MapPost("", CreateGroupAsync).WithName("CreateDocumentGroup");
        groups.MapPut("/{id}", UpdateGroupAsync).WithName("UpdateDocumentGroup");
        groups.MapPut("/{id}/permissions", SetPermissionsAsync).WithName("SetDocumentGroupPermissions");
        groups.MapPost("/{id}/permissions/copy-from/{sourceId}", CopyPermissionsAsync).WithName("CopyDocumentGroupPermissions");
        groups.MapDelete("/{id}", DeleteGroupAsync).WithName("DeleteDocumentGroup");

        var policies = routes.MapGroup("/api/document-engine/policies").WithTags("Document Engine · Access Control");
        policies.MapGet("", ListPoliciesAsync).WithName("GetDocumentPolicies");
        policies.MapGet("/{id}", GetPolicyAsync).WithName("GetDocumentPolicy");
        policies.MapPost("", CreatePolicyAsync).WithName("CreateDocumentPolicy");
        policies.MapPut("/{id}", UpdatePolicyAsync).WithName("UpdateDocumentPolicy");
        policies.MapDelete("/{id}", DeletePolicyAsync).WithName("DeleteDocumentPolicy");
    }

    /// <summary>Permission rows, matrix columns (All Documents + folders), scope types and statuses.</summary>
    private static Task<IResult> OptionsAsync(
        HttpContext context, DocumentFolderRepository folders, PlatformDocumentRepository documents, DocumentEngineSettings settings, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var all = await folders.ListAsync(caller.ClientId, cancellationToken);
            return Results.Ok(new
            {
                Permissions = DocumentPermissions.All.Select(p => new { Key = p, Label = DocumentPermissions.Label(p) }),
                Scopes = new[] { new { Scope = DocumentAccessScopes.All, Name = DocumentAccessScopes.AllName, Path = DocumentAccessScopes.AllName, Depth = -1 } }
                    .Concat(all.OrderBy(f => f.Path, StringComparer.OrdinalIgnoreCase).Select(f => new { Scope = f.Id, f.Name, f.Path, Depth = f.AncestorIds.Count })),
                ScopeTypes = DocumentPolicyScopeTypes.All.Select(t => new { Key = t, ItemTypes = DocumentPolicyScopeTypes.ItemTypes(t) }),
                MemberTypes = DocumentGrantTypes.All,
                Statuses = DocumentGroupStatus.All,
                DocumentTypes = settings.DocumentTypes.Union(await documents.CategoriesAsync(caller.ClientId, cancellationToken), StringComparer.OrdinalIgnoreCase),
                Tags = await documents.TagsAsync(caller.ClientId, cancellationToken),
                Modules = settings.LinkModules.Select(m => m.Module).Distinct(StringComparer.OrdinalIgnoreCase)
            });
        }, A360Actions.View);

    /// <summary>What the caller may do with a document, and why (module permissions, owner / grants, groups and policies).</summary>
    private static Task<IResult> CheckAsync(
        string? documentId, HttpContext context, DocumentRecords records, DocumentVersionService versions, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (DocumentText.Clean(documentId, 100) is not { } id)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["DocumentId"] = ["Give documentId"] });
            }

            var (document, level) = await records.GetAsync(id, caller, DocumentAccessLevels.View, cancellationToken);
            var grants = records.Groups is null ? [] : await records.Groups.GrantsAsync(caller, cancellationToken);
            return Results.Ok(new
            {
                DocumentId = document.Id,
                document.Code,
                Level = level,
                ByPermissionsOwnerAndGrants = DocumentAccessPolicy.LevelOf(document, caller),
                ByGroupsAndPolicies = DocumentGroupAccess.LevelOf(document, grants),
                GroupActions = DocumentGroupAccess.ActionsOn(document, grants),
                From = document.Visibility == DocumentVisibility.Everyone ? grants.Where(g => g.Covers(document)).Select(g => g.Source) : [],
                CanApprove = await versions.CanApproveAsync(document, caller, level, cancellationToken)
            });
        });

    /// <summary>
    /// The cards. Users: active people in an active group, by themselves or through a role. Controlled folders: those a group's
    /// permissions or an active policy name, and the ones below. Compliant access: group members that still are active users.
    /// </summary>
    internal static Task<IResult> SummaryAsync(
        HttpContext context, DocumentGroupRepository groups, DocumentPolicyRepository policies, DocumentFolderRepository folders, PlatformUsers users,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var all = await groups.SearchAsync(caller.ClientId, null, null, cancellationToken);
            var active = all.Where(g => g.Status == DocumentGroupStatus.Active).ToList();
            var rules = await policies.SearchAsync(caller.ClientId, null, null, null, cancellationToken);
            var people = await users.ActiveAsync(cancellationToken);
            var keys = active.SelectMany(g => g.MemberKeys).ToHashSet(StringComparer.OrdinalIgnoreCase);
            List<string> KeysOf(PlatformUser p) => DocumentAccessPolicy.UserKeys([p.Key, p.UserId, p.UserName, p.Email]);
            var known = people.SelectMany(KeysOf).ToHashSet();
            var named = active.SelectMany(g => g.Members).Where(m => m.Type == DocumentGrantTypes.User).ToList();
            var controlled = active.SelectMany(g => g.Permissions).Where(p => p.Actions.Count > 0).Select(p => p.Scope)
                .Concat(rules.Where(p => p.Status == DocumentGroupStatus.Active).SelectMany(p => p.Scopes).Where(x => x.Type == DocumentScopeItems.Folder).Select(x => x.Value)).ToHashSet();
            return Results.Ok(new
            {
                Users = people.Count(p => KeysOf(p).Any(keys.Contains) || (p.Role is { } role && keys.Contains("role:" + role))),
                Groups = all.Count,
                Policies = rules.Count,
                ControlledFolders = (await folders.ListAsync(caller.ClientId, cancellationToken)).Count(f => f.AncestorIds.Append(f.Id).Any(controlled.Contains)),
                CompliantAccessPercent = named.Count == 0 ? (double?)null : Math.Round(named.Count(m => m.Keys.Any(known.Contains)) * 100d / named.Count, 1),
                CanCreate = caller.Allows(A360Actions.Create),
                CanEdit = caller.Allows(A360Actions.Edit)
            });
        }, A360Actions.View);

    /// <summary>Who can be put in a group: active users, and the roles they have.</summary>
    internal static Task<IResult> PeopleAsync(
        HttpContext context, PlatformUsers users, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async _ =>
        {
            var people = await users.ActiveAsync(cancellationToken);
            return Results.Ok(new
            {
                Users = people.Select(p => new { p.Key, Name = p.Name ?? p.UserName ?? p.Key, p.Role }),
                Roles = people.Select(p => p.Role).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)
            });
        }, A360Actions.View);

    private static string Describe(DocumentUserGroup group)
    {
        var text = string.Join("; ", group.Permissions.Where(p => p.Actions.Count > 0).Select(p => $"{p.ScopeName}: {string.Join(", ", p.Actions)}"));
        return text.Length == 0 ? "No permissions" : text.Length > 400 ? text[..400] + "…" : text;
    }

    private static string Describe(DocumentPolicy policy) =>
        $"{policy.GroupName}: {string.Join(", ", policy.Permissions)} on {string.Join(", ", policy.Scopes.Select(x => x.Label).Take(10))} ({policy.Status})";

    private static Task<IResult> ListGroupsAsync(
        string? search, string? status, int? page, int? pageSize, HttpContext context, DocumentGroupRepository groups, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var all = await groups.SearchAsync(caller.ClientId, search, Filter(status), cancellationToken);
            var p = Math.Max(1, page ?? 1);
            var size = Math.Clamp(pageSize ?? 10, 1, 200);
            return Results.Ok(new
            {
                Items = all.Skip((p - 1) * size).Take(size).Select(g => new
                {
                    g.Id, g.Code, GroupName = g.Name, g.Description, Users = g.Members.Count, Roles = g.Members.Count(m => m.Type == DocumentGrantTypes.Role),
                    g.Status, Scopes = g.Permissions.Count, g.UpdatedAt
                }),
                Total = all.Count,
                Page = p,
                PageSize = size,
                Pages = (all.Count + size - 1) / size
            });
        }, A360Actions.View);

    /// <summary>A group with its members and its permission matrix (one row per permission, one column per scope).</summary>
    private static Task<IResult> GetGroupAsync(
        string id, HttpContext context, DocumentGroupRepository groups, DocumentPolicyRepository policies, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            await groups.GetVisibleAsync(id, caller.ClientId, cancellationToken) is { } group
                ? Results.Ok(new { Group = group, Matrix = Matrix(group), Policies = await policies.SearchAsync(caller.ClientId, null, group.Id, null, cancellationToken) })
                : Results.NotFound(), A360Actions.View);

    private static Task<IResult> CreateGroupAsync(
        SaveGroupRequest request, HttpContext context, DocumentRecords records, DocumentGroupRepository groups, DocumentFolderRepository folders, PlatformUsers users, DocumentNumbers numbers,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var now = DateTime.UtcNow;
            var group = new DocumentUserGroup
            {
                Status = DocumentGroupStatus.Active, ClientId = caller.ClientId, TenantId = caller.TenantId, CreatedAt = now, CreatedBy = caller.Actor.Name
            };
            await ApplyGroupAsync(group, request, caller, groups, folders, users, cancellationToken);
            group.Code = await numbers.GroupAsync(caller.ClientId, cancellationToken);
            group = await groups.CreateAsync(group, cancellationToken);
            await eventLogger.LogAsync(GroupEntity, group.Id, $"{group.Code} {group.Name}", EventAction.Created, cancellationToken);
            await records.LogEngineAsync(DocumentActions.GroupCreated, group.Name, $"{group.Members.Count} member(s)", caller, cancellationToken);
            return Results.Created($"/api/document-engine/groups/{group.Id}", new { Group = group, Matrix = Matrix(group) });
        }, A360Actions.Create);

    private static Task<IResult> UpdateGroupAsync(
        string id, SaveGroupRequest request, HttpContext context, DocumentRecords records, DocumentGroupRepository groups, DocumentFolderRepository folders, PlatformUsers users,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var group = await groups.GetVisibleAsync(id, caller.ClientId, cancellationToken) ?? throw PlatformException.NotFound("Group not found");
            await ApplyGroupAsync(group, request, caller, groups, folders, users, cancellationToken);
            await groups.UpdateAsync(group.Id, group, cancellationToken);
            await eventLogger.LogAsync(GroupEntity, group.Id, $"{group.Code} {group.Name} ({group.Status})", EventAction.Updated, cancellationToken);
            await records.LogEngineAsync(DocumentActions.GroupChanged, group.Name, $"{group.Status}, {group.Members.Count} member(s)", caller, cancellationToken);
            return Results.Ok(new { Group = group, Matrix = Matrix(group) });
        }, A360Actions.Edit);

    /// <summary>"Edit Permissions": replaces the matrix.</summary>
    private static Task<IResult> SetPermissionsAsync(
        string id, SetGroupPermissionsRequest request, HttpContext context, DocumentRecords records, DocumentGroupRepository groups, DocumentFolderRepository folders, PlatformUsers users,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var group = await groups.GetVisibleAsync(id, caller.ClientId, cancellationToken) ?? throw PlatformException.NotFound("Group not found");
            await ApplyGroupAsync(group, new SaveGroupRequest(null, null, null, null, request.Permissions ?? []), caller, groups, folders, users, cancellationToken);
            await groups.UpdateAsync(group.Id, group, cancellationToken);
            await eventLogger.LogAsync(GroupEntity, group.Id, $"{group.Code} {group.Name} permissions", EventAction.Updated, cancellationToken);
            await records.LogEngineAsync(DocumentActions.PermissionsChanged, group.Name, Describe(group), caller, cancellationToken);
            return Results.Ok(new { Group = group, Matrix = Matrix(group) });
        }, A360Actions.Edit);

    /// <summary>"Copy from Group": takes over another group's matrix (members stay).</summary>
    private static Task<IResult> CopyPermissionsAsync(
        string id, string sourceId, HttpContext context, DocumentRecords records, DocumentGroupRepository groups, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var group = await groups.GetVisibleAsync(id, caller.ClientId, cancellationToken) ?? throw PlatformException.NotFound("Group not found");
            var source = await groups.GetVisibleAsync(sourceId, caller.ClientId, cancellationToken) ?? throw PlatformException.NotFound("The group to copy from was not found");
            if (source.Id == group.Id) throw PlatformException.Invalid("Choose another group to copy from");
            group.Permissions = source.Permissions.Select(p => new DocumentGroupPermission { Scope = p.Scope, ScopeName = p.ScopeName, Actions = [.. p.Actions] }).ToList();
            group.UpdatedAt = DateTime.UtcNow;
            group.UpdatedBy = caller.Actor.Name;
            await groups.UpdateAsync(group.Id, group, cancellationToken);
            await eventLogger.LogAsync(GroupEntity, group.Id, $"{group.Code} permissions copied from {source.Name}", EventAction.Updated, cancellationToken);
            await records.LogEngineAsync(DocumentActions.PermissionsChanged, group.Name, $"Copied from {source.Name}", caller, cancellationToken);
            return Results.Ok(new { Group = group, Matrix = Matrix(group) });
        }, A360Actions.Edit);

    private static Task<IResult> DeleteGroupAsync(
        string id, HttpContext context, DocumentRecords records, DocumentGroupRepository groups, DocumentPolicyRepository policies, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var group = await groups.GetVisibleAsync(id, caller.ClientId, cancellationToken) ?? throw PlatformException.NotFound("Group not found");
            if (await policies.CountForGroupAsync(group.Id, cancellationToken) > 0 || await policies.UsesScopeAsync(DocumentScopeItems.Group, group.Id, cancellationToken))
            {
                throw PlatformException.Conflict($"{group.Name} is used by access policies; change or delete them first (or set the group Inactive)");
            }

            group.IsDeleted = true;
            group.UpdatedAt = DateTime.UtcNow;
            group.UpdatedBy = caller.Actor.Name;
            await groups.UpdateAsync(group.Id, group, cancellationToken);
            await eventLogger.LogAsync(GroupEntity, group.Id, $"{group.Code} {group.Name}", EventAction.Deleted, cancellationToken);
            await records.LogEngineAsync(DocumentActions.GroupDeleted, group.Name, null, caller, cancellationToken);
            return Results.NoContent();
        }, A360Actions.Delete);

    private static Task<IResult> ListPoliciesAsync(
        string? search, string? groupId, string? status, HttpContext context, DocumentPolicyRepository policies, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(await policies.SearchAsync(caller.ClientId, search, groupId, Filter(status), cancellationToken)), A360Actions.View);

    private static Task<IResult> GetPolicyAsync(
        string id, HttpContext context, DocumentPolicyRepository policies, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            await policies.GetVisibleAsync(id, caller.ClientId, cancellationToken) is { } policy ? Results.Ok(policy) : Results.NotFound(), A360Actions.View);

    private static Task<IResult> CreatePolicyAsync(
        SavePolicyRequest request, HttpContext context, DocumentRecords records, DocumentPolicyRepository policies, DocumentGroupRepository groups, DocumentFolderRepository folders,
        PlatformUsers users, DocumentNumbers numbers, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var now = DateTime.UtcNow;
            var policy = new DocumentPolicy { Status = DocumentGroupStatus.Active, ClientId = caller.ClientId, TenantId = caller.TenantId, CreatedAt = now, CreatedBy = caller.Actor.Name };
            await ApplyPolicyAsync(policy, request, caller, groups, folders, users, cancellationToken);
            policy.Code = await numbers.PolicyAsync(caller.ClientId, cancellationToken);
            policy = await policies.CreateAsync(policy, cancellationToken);
            await eventLogger.LogAsync(PolicyEntity, policy.Id, $"{policy.Code} {policy.Name} → {policy.GroupName}", EventAction.Created, cancellationToken);
            await records.LogEngineAsync(DocumentActions.PolicyCreated, policy.Name, Describe(policy), caller, cancellationToken);
            return Results.Created($"/api/document-engine/policies/{policy.Id}", policy);
        }, A360Actions.Create);

    private static Task<IResult> UpdatePolicyAsync(
        string id, SavePolicyRequest request, HttpContext context, DocumentRecords records, DocumentPolicyRepository policies, DocumentGroupRepository groups, DocumentFolderRepository folders,
        PlatformUsers users, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var policy = await policies.GetVisibleAsync(id, caller.ClientId, cancellationToken) ?? throw PlatformException.NotFound("Policy not found");
            await ApplyPolicyAsync(policy, request, caller, groups, folders, users, cancellationToken);
            await policies.UpdateAsync(policy.Id, policy, cancellationToken);
            await eventLogger.LogAsync(PolicyEntity, policy.Id, $"{policy.Code} {policy.Name} ({policy.Status})", EventAction.Updated, cancellationToken);
            await records.LogEngineAsync(DocumentActions.PolicyChanged, policy.Name, Describe(policy), caller, cancellationToken);
            return Results.Ok(policy);
        }, A360Actions.Edit);

    private static Task<IResult> DeletePolicyAsync(
        string id, HttpContext context, DocumentRecords records, DocumentPolicyRepository policies, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var policy = await policies.GetVisibleAsync(id, caller.ClientId, cancellationToken) ?? throw PlatformException.NotFound("Policy not found");
            policy.IsDeleted = true;
            policy.UpdatedAt = DateTime.UtcNow;
            policy.UpdatedBy = caller.Actor.Name;
            await policies.UpdateAsync(policy.Id, policy, cancellationToken);
            await eventLogger.LogAsync(PolicyEntity, policy.Id, $"{policy.Code} {policy.Name}", EventAction.Deleted, cancellationToken);
            await records.LogEngineAsync(DocumentActions.PolicyDeleted, policy.Name, null, caller, cancellationToken);
            return Results.NoContent();
        }, A360Actions.Delete);

    /// <summary>Checks and copies a group form; fields left out (null) keep their value.</summary>
    public static async Task ApplyGroupAsync(
        DocumentUserGroup group, SaveGroupRequest request, PlatformCaller caller, DocumentGroupRepository groups, DocumentFolderRepository folders, PlatformUsers users,
        CancellationToken cancellationToken)
    {
        var name = request.Name is null ? group.Name : DocumentText.Clean(request.Name, 200);
        if (name is null || name.Length > 80) throw PlatformException.Invalid("A group name is required (at most 80 characters)");
        if (await groups.NameTakenAsync(caller.ClientId, name, group.Id, cancellationToken)) throw PlatformException.Conflict($"There is already a group {name}");
        var status = request.Status is null ? group.Status ?? DocumentGroupStatus.Active
            : DocumentGroupStatus.All.FirstOrDefault(s => s.Equals(request.Status.Trim(), StringComparison.OrdinalIgnoreCase)) ?? throw PlatformException.Invalid("Status is Active or Inactive");

        if (request.Members is { } members)
        {
            if (members.Count > 500) throw PlatformException.Invalid("At most 500 members; add a role instead of many users");
            var list = new List<DocumentGroupMember>();
            foreach (var member in members)
            {
                var type = DocumentGrantTypes.All.FirstOrDefault(t => t.Equals(DocumentText.Clean(member.Type) ?? DocumentGrantTypes.User, StringComparison.OrdinalIgnoreCase))
                           ?? throw PlatformException.Invalid("A member is a User or a Role");
                var principal = DocumentText.Clean(member.Principal, 200) is { Length: <= 120 } p ? p : throw PlatformException.Invalid("A member names its user or role");
                DocumentGroupMember entry;
                if (type == DocumentGrantTypes.Role)
                {
                    entry = new DocumentGroupMember { Type = type, Principal = principal, Name = principal, Keys = ["role:" + principal.ToLowerInvariant()] };
                }
                else
                {
                    var user = await users.FindAsync(principal, cancellationToken) ?? throw PlatformException.Invalid($"No active user {principal}");
                    entry = new DocumentGroupMember
                    {
                        Type = type, Principal = principal, Name = user.Name ?? user.UserName ?? principal,
                        Keys = DocumentAccessPolicy.UserKeys([user.Key, user.UserId, user.UserName, user.Email])
                    };
                }

                if (!list.Any(m => m.Type == entry.Type && m.Keys.Intersect(entry.Keys).Any())) list.Add(entry);
            }

            group.Members = list;
            group.MemberKeys = list.SelectMany(m => m.Keys).Distinct().ToList();
        }

        if (request.Permissions is { } permissions)
        {
            var visible = await folders.ListAsync(caller.ClientId, cancellationToken);
            var list = new List<DocumentGroupPermission>();
            foreach (var permission in permissions)
            {
                var scope = DocumentText.Clean(permission.Scope, 100) ?? throw PlatformException.Invalid("Each permission column names its scope: all or a folder id");
                var actions = (permission.Actions ?? []).Select(a => DocumentPermissions.Parse(a)
                                                                     ?? throw PlatformException.Invalid($"Unknown permission {a}; use {string.Join(", ", DocumentPermissions.All)}"))
                    .Distinct().ToList();
                string scopeName;
                if (scope.Equals(DocumentAccessScopes.All, StringComparison.OrdinalIgnoreCase))
                {
                    (scope, scopeName) = (DocumentAccessScopes.All, DocumentAccessScopes.AllName);
                }
                else
                {
                    var folder = visible.FirstOrDefault(f => f.Id == scope) ?? throw PlatformException.Invalid($"Folder {scope} was not found");
                    scopeName = folder.Name;
                }

                if (list.Any(p => p.Scope == scope)) throw PlatformException.Invalid($"{scopeName} is given twice");
                list.Add(new DocumentGroupPermission { Scope = scope, ScopeName = scopeName, Actions = actions });
            }

            group.Permissions = list;
        }

        group.Name = name;
        group.Description = request.Description is null ? group.Description : DocumentText.Clean(request.Description, 500);
        group.Status = status;
        group.UpdatedAt = DateTime.UtcNow;
        group.UpdatedBy = caller.Actor.Name;
    }

    public static async Task ApplyPolicyAsync(
        DocumentPolicy policy, SavePolicyRequest request, PlatformCaller caller, DocumentGroupRepository groups, DocumentFolderRepository folders, PlatformUsers users,
        CancellationToken cancellationToken)
    {
        var name = request.Name is null ? policy.Name : DocumentText.Clean(request.Name, 200);
        if (name is null || name.Length > 120) throw PlatformException.Invalid("A policy name is required (at most 120 characters)");
        var groupId = DocumentText.Clean(request.AppliesTo, 100) ?? policy.GroupId ?? throw PlatformException.Invalid("Choose the group the policy applies to");
        var group = await groups.GetVisibleAsync(groupId, caller.ClientId, cancellationToken) ?? throw PlatformException.Invalid("The group the policy applies to was not found");
        var status = request.Status is null ? policy.Status ?? DocumentGroupStatus.Active
            : DocumentGroupStatus.All.FirstOrDefault(s => s.Equals(request.Status.Trim(), StringComparison.OrdinalIgnoreCase)) ?? throw PlatformException.Invalid("Status is Active or Inactive");
        var scopeType = request.ScopeType is null ? policy.ScopeType ?? DocumentPolicyScopeTypes.FolderOrType
            : DocumentPolicyScopeTypes.All.FirstOrDefault(t => Same(t, request.ScopeType)) ?? throw PlatformException.Invalid($"Policy scope is one of {string.Join(", ", DocumentPolicyScopeTypes.All)}");

        if (request.Scopes is not null || request.ScopeType is not null)
        {
            var asked = request.Scopes ?? policy.Scopes.Select(s => new PolicyScopeRequest(s.Type, s.Value)).ToList();
            if (asked.Count is 0 or > 100) throw PlatformException.Invalid("Add 1 to 100 scope items");
            var allowed = DocumentPolicyScopeTypes.ItemTypes(scopeType);
            var visible = await folders.ListAsync(caller.ClientId, cancellationToken);
            var list = new List<DocumentPolicyScope>();
            foreach (var item in asked)
            {
                var type = allowed.FirstOrDefault(t => Same(t, item.Type)) ?? allowed[0];
                if (item.Type is not null && !allowed.Any(t => Same(t, item.Type)))
                {
                    throw PlatformException.Invalid($"{scopeType} takes {string.Join(" or ", allowed)} items");
                }

                var value = DocumentText.Clean(item.Value, 200) is { Length: <= 120 } v ? v : throw PlatformException.Invalid("Each scope item has a value");
                var scope = new DocumentPolicyScope { Type = type, Value = value, Label = value };
                switch (type)
                {
                    case DocumentScopeItems.Folder:
                        var folder = visible.FirstOrDefault(f => f.Id == value) ?? throw PlatformException.Invalid($"Folder {value} was not found");
                        scope.Label = folder.Name;
                        break;
                    case DocumentScopeItems.Group:
                        var other = await groups.GetVisibleAsync(value, caller.ClientId, cancellationToken) ?? throw PlatformException.Invalid($"Group {value} was not found");
                        scope.Label = other.Name;
                        break;
                    case DocumentScopeItems.User:
                        var user = await users.FindAsync(value, cancellationToken) ?? throw PlatformException.Invalid($"No active user {value}");
                        scope.Label = user.Name ?? user.UserName ?? value;
                        scope.Keys = DocumentAccessPolicy.UserKeys([user.Key, user.UserId, user.UserName, user.Email]);
                        break;
                }

                if (!list.Any(s => s.Type == scope.Type && Same(s.Value, scope.Value))) list.Add(scope);
            }

            policy.Scopes = list;
        }

        if (request.Permissions is not null || policy.Permissions.Count == 0)
        {
            var permissions = (request.Permissions is { Count: > 0 } p ? p : [DocumentPermissions.View])
                .Select(a => DocumentPermissions.Parse(a)
                             ?? throw PlatformException.Invalid($"Unknown permission {a}; use {string.Join(", ", DocumentPermissions.All)}"))
                .Distinct().ToList();
            policy.Permissions = permissions;
        }

        if (policy.Scopes.Count == 0) throw PlatformException.Invalid("Add at least one scope item (folder, document type, module, user, group or tag)");
        policy.Name = name;
        policy.Description = request.Description is null ? policy.Description : DocumentText.Clean(request.Description, 1000);
        policy.GroupId = group.Id;
        policy.GroupName = group.Name;
        policy.Status = status;
        policy.ScopeType = scopeType;
        policy.UpdatedAt = DateTime.UtcNow;
        policy.UpdatedBy = caller.Actor.Name;
    }

    /// <summary>The matrix as the screen shows it: a row per permission with a tick per scope.</summary>
    private static object Matrix(DocumentUserGroup group) => new
    {
        Columns = group.Permissions.Select(p => new { p.Scope, Name = p.ScopeName }),
        Rows = DocumentPermissions.All.Select(action => new
        {
            Permission = action,
            Label = DocumentPermissions.Label(action),
            Allowed = group.Permissions.ToDictionary(p => p.Scope, p => p.Actions.Contains(action))
        })
    };

    private static string? Filter(string? status) =>
        DocumentText.Clean(status) is { } s && !s.StartsWith("All", StringComparison.OrdinalIgnoreCase) ? s : null;

    /// <summary>Equal ignoring case, spaces and a leading "By" ("By Folder/Document Type" = "Folder / Document Type").</summary>
    private static bool Same(string? a, string? b) => string.Equals(Plain(a), Plain(b), StringComparison.OrdinalIgnoreCase);

    private static string? Plain(string? value)
    {
        var plain = value?.Replace(" ", "");
        return plain is { Length: > 2 } && plain.StartsWith("By", StringComparison.Ordinal) && char.IsUpper(plain[2]) ? plain[2..] : plain;
    }
}
