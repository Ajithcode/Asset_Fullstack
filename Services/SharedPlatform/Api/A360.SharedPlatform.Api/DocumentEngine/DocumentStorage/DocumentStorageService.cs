using A360.Security;
using A360.Repository.Transactions;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Api.DocumentEngine.DocumentStorage;

/// <summary>A record to attach a new document to straight away.</summary>
public sealed record RecordRef(
    string? Module, string? RecordType, string? RecordId, string? Reference = null, string? Title = null, string? Purpose = null, string? LinkedFrom = null,
    IReadOnlyDictionary<string, string>? Info = null);

/// <summary>Details of the Document Storage screens: folder, department, pages, effective and review dates, status (Active, Draft or Archived), and metadata by field name.</summary>
public sealed record DocumentExtras(
    string? FolderId = null, string? Department = null, int? Pages = null, DateTime? EffectiveDate = null, DateTime? NextReviewDate = null, string? Status = null,
    IReadOnlyDictionary<string, string?>? Metadata = null);

public sealed record UploadDocumentCommand(
    Stream Content,
    string? FileName,
    string? Title,
    string? Description = null,
    string? Category = null,
    IEnumerable<string>? Tags = null,
    DateTime? ExpiresOn = null,
    string? Visibility = null,
    RecordRef? Link = null,
    string? ClientId = null,
    DocumentExtras? Extras = null);

/// <summary>A change of details; FolderId moves the document. Null keeps a value.</summary>
public sealed record UpdateDocumentCommand(
    string? Title, string? Description, string? Category, IEnumerable<string>? Tags, DateTime? ExpiresOn, bool ClearExpiry, string? FolderId = null,
    string? Department = null, int? Pages = null, DateTime? EffectiveDate = null, DateTime? NextReviewDate = null, IReadOnlyDictionary<string, string?>? Metadata = null);

public sealed record UploadedDocument(PlatformDocument Document, DocumentVersion Version, DocumentLink? Link);

/// <summary>A file to send back: its content and how to name it.</summary>
public sealed record DocumentDownload(PlatformDocument Document, DocumentVersion Version, Stream Content);

/// <summary>Document Storage: stores files with their details, reads them back for people allowed to, archives and deletes.</summary>
public sealed class DocumentStorageService(
    IMongoClient client,
    DocumentRecords records,
    DocumentVersionRepository versions,
    DocumentLinkRepository links,
    DocumentFileStore files,
    DocumentNumbers numbers,
    DocumentEngineSettings settings,
    DocumentFolderRepository? folders = null,
    DocumentGovernanceService? governance = null)
{
    public DocumentGovernanceService? Governance => governance;

    public async Task<UploadedDocument> UploadAsync(UploadDocumentCommand command, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var clientId = caller.Actor.IsService ? DocumentText.Clean(command.ClientId, 100) : caller.ClientId;
        var extras = command.Extras ?? new DocumentExtras();
        var folder = await FolderAsync(extras.FolderId, clientId, cancellationToken);
        if (!caller.Allows(A360Actions.Create)
            && !(folder is not null && records.Groups is not null && DocumentGroupAccess.CanUploadTo(folder, await records.Groups.GrantsAsync(caller, cancellationToken))))
        {
            throw PlatformException.Forbidden(
                $"Your role doesn't allow you to add documents{(folder is null ? "" : " to " + folder.Path)} in {PlatformAccess.PermissionModule}. Ask an administrator for access.");
        }

        var status = PlatformDocumentStatus.All.FirstOrDefault(s => s.Equals(DocumentText.Clean(extras.Status) ?? PlatformDocumentStatus.Active, StringComparison.OrdinalIgnoreCase))
                     ?? throw PlatformException.Invalid($"Status is {string.Join(", ", PlatformDocumentStatus.All)}");
        var (department, pages) = CheckExtras(extras.Department, extras.Pages);
        var fileName = DocumentText.FileName(command.FileName);
        var details = CheckDetails(command.Title ?? Path.GetFileNameWithoutExtension(fileName), command.Description, command.Category, command.ExpiresOn);
        var visibility = DocumentVisibility.All.FirstOrDefault(v => v.Equals(DocumentText.Clean(command.Visibility) ?? DocumentVisibility.Everyone, StringComparison.OrdinalIgnoreCase))
                         ?? throw PlatformException.Invalid($"Visibility is {string.Join(" or ", DocumentVisibility.All)}");
        var link = command.Link is null ? null : DocumentLinkService.CheckRecord(command.Link);
        // Required fields are asked for by the upload form (which sends its fields, even when empty), not of files other modules attach.
        var metadata = governance is null || extras.Metadata is null
            ? []
            : await governance.CheckAsync(clientId, extras.Metadata, [], folder?.Path, details.Category, true, cancellationToken);

        var stored = await StoreAsync(command.Content, fileName, clientId, cancellationToken);
        var now = DateTime.UtcNow;
        var document = new PlatformDocument
        {
            Id = ObjectId.GenerateNewId().ToString(),
            Title = details.Title, Description = details.Description, Category = details.Category, Tags = DocumentText.Tags(command.Tags), ExpiresOn = details.ExpiresOn,
            CurrentVersion = 1, CurrentVersionId = ObjectId.GenerateNewId().ToString(), FileName = fileName, ContentType = DocumentText.ContentType(fileName),
            Extension = DocumentText.Extension(fileName), Size = stored.Size, Sha256 = stored.Sha256,
            Owner = caller.Actor.Name, OwnerKeys = DocumentAccessPolicy.UserKeys(caller.Actor.Keys), Visibility = visibility,
            Status = status, ClientId = clientId, TenantId = caller.TenantId, CreatedAt = now, CreatedBy = caller.Actor.Name,
            UpdatedAt = now, UpdatedBy = caller.Actor.Name,
            Department = department, Pages = pages, EffectiveDate = DocumentText.Day(extras.EffectiveDate), NextReviewDate = DocumentText.Day(extras.NextReviewDate),
            CurrentVersionLabel = "v1.0", LatestVersion = 1, LatestVersionLabel = "v1.0", ApprovalStatus = DocumentApprovalStatus.Approved
        };
        PlaceIn(document, folder);
        if (governance is not null) await governance.IndexAsync(document, metadata, cancellationToken);
        DocumentAccessPolicy.RefreshKeys(document);
        var version = DocumentVersionService.NewVersion(document, 1, stored, fileName, "First version", caller, now);
        version.Id = document.CurrentVersionId;
        (version.Major, version.Minor, version.Label, version.ApprovalStatus) = (1, 0, "v1.0", DocumentApprovalStatus.Approved);

        try
        {
            document.Code = await numbers.NextAsync(clientId, cancellationToken);
            DocumentLink? created = null;
            await MongoTransactions.RunAsync(client, async token =>
            {
                // The driver may run this again after a write conflict: start from the same state.
                document.Revision = 1;
                document.LinkCount = 0;
                created = null;
                await records.Documents.CreateAsync(document, token);
                await versions.CreateAsync(version, token);
                await records.LogAsync(document, DocumentActions.Uploaded, caller, token, 1, $"{fileName} ({DocumentText.Size(stored.Size)})");
                if (link is not null)
                {
                    created = await DocumentLinkService.AddAsync(document, link, caller, links, records, token);
                }
            }, cancellationToken);
            return new UploadedDocument(document, version, created);
        }
        catch
        {
            await files.DeleteAsync(stored.Id, CancellationToken.None);
            throw;
        }
    }

    /// <summary>Stores the file after checking its type; refuses empty and too large files.</summary>
    public async Task<StoredFile> StoreAsync(Stream content, string fileName, string? clientId, CancellationToken cancellationToken)
    {
        var extension = DocumentText.Extension(fileName);
        var rules = governance is null ? null : await governance.SettingsAsync(clientId, cancellationToken);
        var accepted = rules?.Extensions ?? settings.AllowedExtensions;
        if (!accepted.Contains(extension, StringComparer.OrdinalIgnoreCase))
        {
            throw PlatformException.Invalid($"{(extension.Length == 0 ? "Files without a type" : extension + " files")} aren't accepted. Accepted: {string.Join(" ", accepted)}");
        }

        StoredFile stored;
        try
        {
            stored = await files.UploadAsync(content, fileName, DocumentText.ContentType(fileName), clientId, rules?.MaxBytes ?? settings.MaxBytes, cancellationToken);
        }
        catch (DocumentFileTooLargeException)
        {
            throw PlatformException.Invalid($"The file is larger than {rules?.MaxFileSizeMb ?? settings.MaxFileSizeMb} MB");
        }

        if (stored.Size == 0)
        {
            await files.DeleteAsync(stored.Id, CancellationToken.None);
            throw PlatformException.Invalid("The file is empty");
        }

        return stored;
    }

    public async Task<PlatformDocument> UpdateAsync(string id, UpdateDocumentCommand command, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var (document, _) = await records.GetAsync(id, caller, DocumentAccessLevels.Edit, cancellationToken);
        DocumentRecords.RequireActive(document);
        // Null keeps a value; "" clears it.
        var details = CheckDetails(command.Title ?? document.Title, command.Description ?? document.Description, command.Category ?? document.Category,
            command.ClearExpiry ? null : command.ExpiresOn ?? document.ExpiresOn);
        document.Title = details.Title;
        document.Description = details.Description;
        document.Category = details.Category;
        document.ExpiresOn = details.ExpiresOn;
        if (command.Tags is not null) document.Tags = DocumentText.Tags(command.Tags);
        var (department, pages) = CheckExtras(command.Department ?? document.Department, command.Pages ?? document.Pages);
        document.Department = department;
        document.Pages = pages;
        if (command.EffectiveDate is not null) document.EffectiveDate = DocumentText.Day(command.EffectiveDate);
        if (command.NextReviewDate is not null) document.NextReviewDate = DocumentText.Day(command.NextReviewDate);
        var movedFrom = document.FolderPath;
        var moved = command.FolderId is not null && command.FolderId != document.FolderId;
        if (moved)
        {
            PlaceIn(document, await FolderAsync(command.FolderId, document.ClientId, cancellationToken));
        }

        if (governance is not null && command.Metadata is not null)
        {
            await governance.IndexAsync(document,
                await governance.CheckAsync(document.ClientId, command.Metadata, document.Metadata, document.FolderPath, document.Category, true, cancellationToken), cancellationToken);
        }

        await records.SaveAsync(document, caller, cancellationToken);
        await records.LogAsync(document, DocumentActions.DetailsChanged, caller, cancellationToken);
        if (moved)
        {
            await records.LogAsync(document, DocumentActions.Moved, caller, cancellationToken, detail: $"{movedFrom ?? "(no folder)"} → {document.FolderPath ?? "(no folder)"}");
        }

        return document;
    }

    /// <summary>Opens the current (or a given) version for the caller (View) and notes the download, or that it was viewed.</summary>
    public async Task<DocumentDownload> OpenAsync(string id, int? number, PlatformCaller caller, CancellationToken cancellationToken, bool viewing = false)
    {
        var (document, _) = await records.GetAsync(id, caller, DocumentAccessLevels.View, cancellationToken);
        var version = await versions.GetAsync(document.Id, number ?? document.CurrentVersion, cancellationToken)
                      ?? throw PlatformException.NotFound($"{document.Code} has no version {number}");
        var content = await files.OpenAsync(version.FileId, cancellationToken)
                      ?? throw PlatformException.NotFound($"The file of {document.Code} version {version.Number} is missing from storage");
        await records.LogAsync(document, viewing ? DocumentActions.Viewed : DocumentActions.Downloaded, caller, cancellationToken, version.Number);
        return new DocumentDownload(document, version, content);
    }

    /// <summary>Archived documents can be seen and downloaded but not changed (Manage).</summary>
    public async Task<PlatformDocument> SetArchivedAsync(string id, bool archived, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var (document, _) = await records.GetAsync(id, caller, DocumentAccessLevels.Manage, cancellationToken);
        var status = archived ? PlatformDocumentStatus.Archived : PlatformDocumentStatus.Active;
        if (document.Status == status)
        {
            return document;
        }

        var draft = document.Status == PlatformDocumentStatus.Draft;
        document.Status = status;
        document.CheckedOutBy = null;
        document.CheckedOutKeys = [];
        document.CheckedOutAt = null;
        await records.SaveAsync(document, caller, cancellationToken);
        await records.LogAsync(document, archived ? DocumentActions.Archived : draft ? DocumentActions.Published : DocumentActions.Reactivated, caller, cancellationToken);
        return document;
    }

    /// <summary>
    /// Deletes the document (Manage, and not while linked to records unless <paramref name="unlink"/>). Its versions and
    /// files are kept, so it can be brought back from the database if needed.
    /// </summary>
    public async Task DeleteAsync(string id, bool unlink, PlatformCaller caller, CancellationToken cancellationToken, string? reason = null)
    {
        var (document, _) = await records.GetAsync(id, caller, DocumentAccessLevels.Manage, cancellationToken);
        if (governance is not null) await governance.RequireNoHoldAsync(document, cancellationToken);
        var linked = await links.ForDocumentAsync(document.Id, cancellationToken);
        if (linked.Count > 0 && !unlink)
        {
            throw PlatformException.Conflict($"{document.Code} is linked to {linked.Count} record(s) ({string.Join(", ", linked.Take(3).Select(l => l.Reference ?? l.RecordId))}); unlink it first or delete with unlink=true");
        }

        var revision = document.Revision;
        await MongoTransactions.RunAsync(client, async token =>
        {
            document.Revision = revision;
            foreach (var link in linked)
            {
                await links.RemoveAsync(link.Id, token);
            }

            document.IsDeleted = true;
            document.LinkCount = 0;
            await records.SaveAsync(document, caller, token);
            await records.LogAsync(document, DocumentActions.Deleted, caller, token, detail: reason ?? (linked.Count > 0 ? $"Unlinked from {linked.Count} record(s)" : null));
        }, cancellationToken);
    }

    /// <summary>Does what the retention policy asks for with a document past its time (Manage).</summary>
    public async Task RetireAsync(DocumentGovernanceService.Due due, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var why = due.Policy is null ? "Default retention" : $"Retention policy {due.Policy.Name}";
        if (due.Action == DocumentRetentionActions.Delete)
        {
            await DeleteAsync(due.Document.Id, false, caller, cancellationToken, why);
            return;
        }

        var (document, _) = await records.GetAsync(due.Document.Id, caller, DocumentAccessLevels.Manage, cancellationToken);
        if (document.CheckedOutBy is not null) throw PlatformException.Conflict($"{document.Code} is checked out by {document.CheckedOutBy}");
        if (due.Action == DocumentRetentionActions.Review)
        {
            document.ReviewPolicyId = due.Policy?.Id;
            document.NextReviewDate = DateTime.UtcNow.Date;
        }
        else
        {
            document.Status = PlatformDocumentStatus.Archived;
        }

        await records.SaveAsync(document, caller, cancellationToken);
        await records.LogAsync(document, due.Action == DocumentRetentionActions.Review ? DocumentActions.ReviewDue : DocumentActions.Archived, caller, cancellationToken, detail: why);
    }

    /// <summary>The folder to upload to or move into: one the client sees and that is active ("" or none: no folder).</summary>
    private async Task<DocumentFolder?> FolderAsync(string? folderId, string? clientId, CancellationToken cancellationToken)
    {
        if (DocumentText.Clean(folderId, 100) is not { } id)
        {
            return null;
        }

        var folder = folders is null ? null : await folders.GetVisibleAsync(id, clientId, cancellationToken);
        if (folder is null) throw PlatformException.Invalid("The folder was not found");
        if (folder.Status == DocumentFolderStatus.Inactive) throw PlatformException.Invalid($"{folder.Path} is inactive; choose another folder");
        return folder;
    }

    private static void PlaceIn(PlatformDocument document, DocumentFolder? folder)
    {
        document.FolderId = folder?.Id;
        document.FolderIds = folder is null ? [] : [.. folder.AncestorIds, folder.Id];
        document.FolderPath = folder?.Path;
    }

    private static (string? Department, int? Pages) CheckExtras(string? department, int? pages)
    {
        var d = DocumentText.Clean(department, 500);
        if (d is { Length: > 100 }) throw PlatformException.Invalid("The department is at most 100 characters");
        if (pages is < 0 or > 100_000) throw PlatformException.Invalid("Pages is 0 to 100000");
        return (d, pages is 0 ? null : pages);
    }

    private static (string Title, string? Description, string? Category, DateTime? ExpiresOn) CheckDetails(
        string? title, string? description, string? category, DateTime? expiresOn)
    {
        var t = DocumentText.Clean(title, 1000);
        if (t is null || t.Length > 200) throw PlatformException.Invalid("A title is required (at most 200 characters)");
        var d = DocumentText.Clean(description, 5000);
        if (d is { Length: > 2000 }) throw PlatformException.Invalid("The description is at most 2000 characters");
        var c = DocumentText.Clean(category, 1000);
        if (c is { Length: > 60 }) throw PlatformException.Invalid("The category is at most 60 characters");
        return (t, d, c, expiresOn is { } e ? DateTime.SpecifyKind(e.Date, DateTimeKind.Utc) : null);
    }
}
