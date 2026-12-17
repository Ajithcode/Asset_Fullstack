using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;

namespace A360.SharedPlatform.Api.DocumentEngine.DocumentStorage;

public sealed record SaveFolderRequest(string? Name, string? ParentId, string? Description, string? Status, int? SortOrder);

/// <summary>A folder of the tree with its document counts: in the folder itself, and with everything below it.</summary>
public sealed record FolderNode(
    string Id, string Name, string Path, string? ParentId, string? Description, string Status, bool Shared, int SortOrder, long Documents, long TotalDocuments,
    IReadOnlyList<FolderNode> Children);

/// <summary>
/// Document Storage › Folder Structure: the folder tree with counts, the folder picker of the upload form, and adding,
/// renaming and removing folders. Shared default folders are seen by every client and changed only with full access.
/// A folder's parent is fixed once made; one with folders or documents in it, or named by a user group or policy, can't
/// be removed. Shared Platform Services permissions: View to look, Create / Edit / Delete to change.
/// </summary>
public static class DocumentFolderEndpoints
{
    private const string Entity = "DocumentFolder";

    public static void MapDocumentFolderEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/document-engine/folders").WithTags("Document Engine · Document Storage");
        group.MapGet("", TreeAsync).WithName("GetDocumentFolderTree");
        group.MapGet("/flat", FlatAsync).WithName("GetDocumentFolders");
        group.MapGet("/{id}", GetAsync).WithName("GetDocumentFolder");
        group.MapPost("", CreateAsync).WithName("CreateDocumentFolder");
        group.MapPut("/{id}", UpdateAsync).WithName("UpdateDocumentFolder");
        group.MapDelete("/{id}", DeleteAsync).WithName("DeleteDocumentFolder");
    }

    /// <summary>The tree; with ?search only matching folders and the folders above them.</summary>
    private static Task<IResult> TreeAsync(
        string? search, string? status, HttpContext context, DocumentFolderRepository folders, PlatformDocumentRepository documents, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var all = (await folders.ListAsync(caller.ClientId, cancellationToken))
                .Where(f => string.IsNullOrWhiteSpace(status) || string.Equals(f.Status, status.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
            var tree = Tree(all, await documents.FolderCountsAsync(caller.ClientId, cancellationToken), DocumentText.Clean(search, 100));
            return Results.Ok(new { Folders = tree, Total = all.Count });
        }, A360Actions.View);

    /// <summary>Every folder with its path, for pickers ("Select folder").</summary>
    private static Task<IResult> FlatAsync(
        bool? activeOnly, HttpContext context, DocumentFolderRepository folders, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok((await folders.ListAsync(caller.ClientId, cancellationToken))
                .Where(f => activeOnly != true || f.Status == DocumentFolderStatus.Active)
                .OrderBy(f => f.Path, StringComparer.OrdinalIgnoreCase)
                .Select(f => new { f.Id, f.Name, f.Path, f.ParentId, Depth = f.AncestorIds.Count, f.Status, Shared = f.ClientId is null })), A360Actions.View);

    private static Task<IResult> GetAsync(
        string id, HttpContext context, DocumentFolderRepository folders, PlatformDocumentRepository documents, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await folders.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } folder)
            {
                return Results.NotFound();
            }

            var all = await folders.ListAsync(caller.ClientId, cancellationToken);
            var node = Find(Tree(all, await documents.FolderCountsAsync(caller.ClientId, cancellationToken), null), folder.Id);
            var breadcrumb = folder.AncestorIds.Select(a => all.FirstOrDefault(f => f.Id == a)).OfType<DocumentFolder>().Select(f => new { f.Id, f.Name }).ToList();
            return Results.Ok(new { Folder = node, Breadcrumb = breadcrumb, folder.CreatedAt, folder.CreatedBy, folder.UpdatedAt, folder.UpdatedBy });
        }, A360Actions.View);

    private static Task<IResult> CreateAsync(
        SaveFolderRequest request, HttpContext context, DocumentFolderRepository folders, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var name = CheckName(request.Name);
            DocumentFolder? parent = null;
            if (DocumentText.Clean(request.ParentId, 100) is { } parentId
                && (parent = await folders.GetVisibleAsync(parentId, caller.ClientId, cancellationToken)) is null)
            {
                throw PlatformException.Invalid("The parent folder was not found");
            }

            if (parent?.AncestorIds.Count >= 7)
            {
                throw PlatformException.Invalid("Folders go at most 8 levels deep");
            }

            if (await folders.NameTakenAsync(caller.ClientId, parent?.Id, name, null, cancellationToken))
            {
                throw PlatformException.Conflict($"There is already a folder {name} {(parent is null ? "at the top" : "in " + parent.Path)}");
            }

            var now = DateTime.UtcNow;
            var folder = await folders.CreateAsync(new DocumentFolder
            {
                Name = name, Description = DocumentText.Clean(request.Description, 500), ParentId = parent?.Id,
                AncestorIds = parent is null ? [] : [.. parent.AncestorIds, parent.Id], Path = parent is null ? name : $"{parent.Path} / {name}",
                SortOrder = request.SortOrder ?? 0, Status = Status(request.Status) ?? DocumentFolderStatus.Active,
                ClientId = caller.ClientId, TenantId = caller.TenantId, CreatedAt = now, CreatedBy = caller.Actor.Name, UpdatedAt = now, UpdatedBy = caller.Actor.Name
            }, cancellationToken);
            await eventLogger.LogAsync(Entity, folder.Id, folder.Path, EventAction.Created, cancellationToken);
            return Results.Created($"/api/document-engine/folders/{folder.Id}", folder);
        }, A360Actions.Create);

    /// <summary>Renames (the path changes for the folders and documents below), describes, (de)activates or re-orders; the parent stays.</summary>
    private static Task<IResult> UpdateAsync(
        string id, SaveFolderRequest request, HttpContext context, DocumentFolderRepository folders, PlatformDocumentRepository documents,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var folder = await EditableAsync(id, caller, folders, cancellationToken);
            if (request.ParentId is not null && DocumentText.Clean(request.ParentId, 100) != folder.ParentId)
            {
                throw PlatformException.Invalid("A folder can't be moved; make a new one and move the documents");
            }

            var name = request.Name is null ? folder.Name : CheckName(request.Name);
            if (!name.Equals(folder.Name, StringComparison.OrdinalIgnoreCase) && await folders.NameTakenAsync(caller.ClientId, folder.ParentId, name, folder.Id, cancellationToken))
            {
                throw PlatformException.Conflict($"There is already a folder {name} there");
            }

            folder.Description = request.Description is null ? folder.Description : DocumentText.Clean(request.Description, 500);
            folder.Status = request.Status is null ? folder.Status : Status(request.Status) ?? throw PlatformException.Invalid("Status is Active or Inactive");
            folder.SortOrder = request.SortOrder ?? folder.SortOrder;
            folder.UpdatedAt = DateTime.UtcNow;
            folder.UpdatedBy = caller.Actor.Name;
            var renamed = name != folder.Name;
            folder.Name = name;
            await folders.UpdateAsync(folder.Id, folder, cancellationToken);
            if (renamed)
            {
                // Paths below change with it.
                var all = await folders.ListAsync(caller.ClientId, cancellationToken);
                foreach (var f in (await folders.SubtreeAsync(folder.Id, cancellationToken)).OrderBy(f => f.AncestorIds.Count))
                {
                    var current = f.Id == folder.Id ? folder : f;
                    var names = current.AncestorIds.Select(a => a == folder.Id ? folder.Name : all.FirstOrDefault(x => x.Id == a)?.Name ?? "?").Append(current.Name);
                    current.Path = string.Join(" / ", names);
                    await folders.UpdateAsync(current.Id, current, cancellationToken);
                    await documents.SetFolderPathAsync(current.Id, current.Path, cancellationToken);
                }
            }

            await eventLogger.LogAsync(Entity, folder.Id, folder.Path, EventAction.Updated, cancellationToken);
            return Results.Ok(folder);
        }, A360Actions.Edit);

    private static Task<IResult> DeleteAsync(
        string id, HttpContext context, DocumentFolderRepository folders, PlatformDocumentRepository documents, DocumentGroupRepository groups,
        DocumentPolicyRepository policies, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var folder = await EditableAsync(id, caller, folders, cancellationToken);
            if (await folders.HasChildrenAsync(folder.Id, cancellationToken)) throw PlatformException.Conflict($"{folder.Path} has folders in it; remove them first");
            if (await documents.AnyInFolderAsync(folder.Id, cancellationToken)) throw PlatformException.Conflict($"{folder.Path} has documents in it; move or delete them first");
            if (await groups.UsesFolderAsync(folder.Id, cancellationToken) || await policies.UsesScopeAsync(DocumentScopeItems.Folder, folder.Id, cancellationToken))
            {
                throw PlatformException.Conflict($"{folder.Path} is used by a user group's permissions or an access policy; take it out there first");
            }

            folder.IsDeleted = true;
            folder.UpdatedAt = DateTime.UtcNow;
            folder.UpdatedBy = caller.Actor.Name;
            await folders.UpdateAsync(folder.Id, folder, cancellationToken);
            await eventLogger.LogAsync(Entity, folder.Id, folder.Path, EventAction.Deleted, cancellationToken);
            return Results.NoContent();
        }, A360Actions.Delete);

    public static IReadOnlyList<FolderNode> Tree(IReadOnlyList<DocumentFolder> all, IReadOnlyDictionary<string, long> counts, string? search)
    {
        var keep = search is null
            ? all.Select(f => f.Id).ToHashSet()
            : all.Where(f => f.Name.Contains(search, StringComparison.OrdinalIgnoreCase)).SelectMany(f => f.AncestorIds.Append(f.Id)).ToHashSet();
        var children = all.Where(f => keep.Contains(f.Id)).ToLookup(f => f.ParentId ?? "");

        FolderNode Node(DocumentFolder f)
        {
            var below = children[f.Id].OrderBy(c => c.SortOrder).ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase).Select(Node).ToList();
            var own = counts.GetValueOrDefault(f.Id);
            return new FolderNode(f.Id, f.Name, f.Path, f.ParentId, f.Description, f.Status ?? DocumentFolderStatus.Active, f.ClientId is null, f.SortOrder,
                own, own + below.Sum(b => b.TotalDocuments), below);
        }

        var ids = all.Select(f => f.Id).ToHashSet();
        // Top: no parent, or a parent the client can't see.
        return all.Where(f => keep.Contains(f.Id) && (f.ParentId is null || !ids.Contains(f.ParentId)))
            .OrderBy(f => f.SortOrder).ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase).Select(Node).ToList();
    }

    private static FolderNode? Find(IEnumerable<FolderNode> nodes, string id)
    {
        foreach (var node in nodes)
        {
            if (node.Id == id) return node;
            if (Find(node.Children, id) is { } found) return found;
        }

        return null;
    }

    private static async Task<DocumentFolder> EditableAsync(string id, PlatformCaller caller, DocumentFolderRepository folders, CancellationToken cancellationToken)
    {
        var folder = await folders.GetVisibleAsync(id, caller.ClientId, cancellationToken) ?? throw PlatformException.NotFound("Folder not found");
        if (folder.ClientId != caller.ClientId && !caller.Actor.FullAccess)
        {
            throw PlatformException.Forbidden($"{folder.Path} is a shared default folder; only an administrator can change it");
        }

        return folder;
    }

    private static string CheckName(string? name) =>
        DocumentText.Clean(name, 200) is { Length: <= 80 } n && !n.Contains('/') ? n : throw PlatformException.Invalid("A folder name is required (at most 80 characters, no /)");

    private static string? Status(string? value) =>
        DocumentFolderStatus.All.FirstOrDefault(s => s.Equals(DocumentText.Clean(value), StringComparison.OrdinalIgnoreCase));
}

/// <summary>Puts the shared default folders in place at start-up (those there already are left alone).</summary>
public sealed class DocumentFolderSeeder(IServiceScopeFactory scopes, ILogger<DocumentFolderSeeder> logger) : BackgroundService
{
    private static readonly (string Key, string Name, (string Key, string Name)[] Children)[] Defaults =
    [
        ("org", "Organization Documents", [("org/policies", "Policies"), ("org/sops", "SOPs"), ("org/hr", "HR"), ("org/compliance", "Compliance")]),
        ("asset360", "Asset360", [("asset360/assets", "Assets"), ("asset360/maintenance", "Maintenance"), ("asset360/inspection", "Inspection"), ("asset360/projects", "Projects")])
    ];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            using var scope = scopes.CreateScope();
            var folders = scope.ServiceProvider.GetRequiredService<DocumentFolderRepository>();
            var order = 0;
            foreach (var (key, name, children) in Defaults)
            {
                var top = await EnsureAsync(folders, key, name, null, order++, stoppingToken);
                var childOrder = 0;
                foreach (var (childKey, childName) in children)
                {
                    await EnsureAsync(folders, childKey, childName, top, childOrder++, stoppingToken);
                }
            }
        }
        catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
        {
            logger.LogWarning(exception, "Default document folders could not be put in place.");
        }
    }

    private static async Task<DocumentFolder> EnsureAsync(
        DocumentFolderRepository folders, string key, string name, DocumentFolder? parent, int order, CancellationToken cancellationToken)
    {
        if (await folders.SeededAsync(key, cancellationToken) is { } existing)
        {
            return existing;
        }

        var now = DateTime.UtcNow;
        return await folders.CreateAsync(new DocumentFolder
        {
            Name = name, ParentId = parent?.Id, AncestorIds = parent is null ? [] : [.. parent.AncestorIds, parent.Id],
            Path = parent is null ? name : $"{parent.Path} / {name}", SortOrder = order, SeedKey = key, Status = DocumentFolderStatus.Active,
            CreatedAt = now, CreatedBy = "built-in", UpdatedAt = now, UpdatedBy = "built-in"
        }, cancellationToken);
    }
}
