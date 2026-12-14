using A360.Repository.Transactions;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Api.DocumentEngine.VersionControl;

public sealed record AddVersionCommand(Stream Content, string? FileName, string? Comment, bool KeepCheckedOut = false);

/// <summary>
/// Version Control: new versions (Edit), restoring an old version as a new one, and check-out / check-in so two people
/// don't change the same document at once. While a document is checked out only that person adds versions; a manager
/// of the document may cancel someone else's check-out.
/// </summary>
public sealed class DocumentVersionService(
    IMongoClient client,
    DocumentRecords records,
    DocumentVersionRepository versions,
    DocumentFileStore files,
    DocumentStorageService storage)
{
    public static DocumentVersion NewVersion(PlatformDocument document, int number, StoredFile file, string fileName, string? comment, PlatformCaller caller, DateTime now) => new()
    {
        DocumentId = document.Id, Number = number, FileId = file.Id, FileName = fileName, ContentType = DocumentText.ContentType(fileName), Size = file.Size,
        Sha256 = file.Sha256, Comment = comment, UploadedBy = caller.Actor.Name, UploadedAt = now, Status = DocumentVersionStatus.Current,
        ClientId = document.ClientId, TenantId = document.TenantId, CreatedAt = now, CreatedBy = caller.Actor.Name
    };

    public async Task<IReadOnlyList<DocumentVersion>> ListAsync(string id, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var (document, _) = await records.GetAsync(id, caller, DocumentAccessLevels.View, cancellationToken);
        return await versions.ForDocumentAsync(document.Id, cancellationToken);
    }

    /// <summary>Adds a version with a new file; checks the document in unless <c>KeepCheckedOut</c>.</summary>
    public async Task<(PlatformDocument Document, DocumentVersion Version)> AddAsync(string id, AddVersionCommand command, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var (document, level) = await records.GetAsync(id, caller, DocumentAccessLevels.Edit, cancellationToken);
        DocumentRecords.RequireActive(document);
        RequireNotCheckedOutByOther(document, caller, level);

        var fileName = DocumentText.FileName(command.FileName);
        var stored = await storage.StoreAsync(command.Content, fileName, document.ClientId, cancellationToken);
        if (stored.Sha256 == document.Sha256)
        {
            await files.DeleteAsync(stored.Id, CancellationToken.None);
            throw PlatformException.Conflict($"This file is the same as version {document.CurrentVersion}; nothing to add");
        }

        var comment = DocumentText.Clean(command.Comment, 1000);
        if (comment is { Length: > 500 })
        {
            await files.DeleteAsync(stored.Id, CancellationToken.None);
            throw PlatformException.Invalid("The comment is at most 500 characters");
        }

        try
        {
            var version = await SaveVersionAsync(document, stored, fileName, comment, null, !command.KeepCheckedOut, caller, cancellationToken);
            return (document, version);
        }
        catch
        {
            await files.DeleteAsync(stored.Id, CancellationToken.None);
            throw;
        }
    }

    /// <summary>Brings an old version back as the newest one (the old file is shared, not copied).</summary>
    public async Task<(PlatformDocument Document, DocumentVersion Version)> RestoreAsync(string id, int number, string? comment, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var (document, level) = await records.GetAsync(id, caller, DocumentAccessLevels.Edit, cancellationToken);
        DocumentRecords.RequireActive(document);
        RequireNotCheckedOutByOther(document, caller, level);
        if (number == document.CurrentVersion)
        {
            throw PlatformException.Conflict($"Version {number} is already the current version");
        }

        var old = await versions.GetAsync(document.Id, number, cancellationToken) ?? throw PlatformException.NotFound($"{document.Code} has no version {number}");
        var version = await SaveVersionAsync(document, new StoredFile(old.FileId, old.Size, old.Sha256), old.FileName,
            DocumentText.Clean(comment, 500) ?? $"Restored version {number}", number, true, caller, cancellationToken);
        return (document, version);
    }

    public async Task<PlatformDocument> CheckOutAsync(string id, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var (document, _) = await records.GetAsync(id, caller, DocumentAccessLevels.Edit, cancellationToken);
        DocumentRecords.RequireActive(document);
        if (document.CheckedOutBy is not null)
        {
            if (IsHolder(document, caller)) return document;
            throw PlatformException.Conflict($"{document.Code} is checked out by {document.CheckedOutBy} since {document.CheckedOutAt:yyyy-MM-dd HH:mm} UTC");
        }

        document.CheckedOutBy = caller.Actor.Name;
        document.CheckedOutKeys = DocumentAccessPolicy.UserKeys(caller.Actor.Keys);
        document.CheckedOutAt = DateTime.UtcNow;
        await records.SaveAsync(document, caller, cancellationToken);
        await records.LogAsync(document, DocumentActions.CheckedOut, caller, cancellationToken, document.CurrentVersion);
        return document;
    }

    /// <summary>Ends a check-out without a new version: the holder, or a manager of the document for someone else's.</summary>
    public async Task<PlatformDocument> CancelCheckOutAsync(string id, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var (document, level) = await records.GetAsync(id, caller, DocumentAccessLevels.Edit, cancellationToken);
        if (document.CheckedOutBy is null)
        {
            return document;
        }

        if (!IsHolder(document, caller) && DocumentAccessLevels.Rank(level) < DocumentAccessLevels.Rank(DocumentAccessLevels.Manage))
        {
            throw PlatformException.Forbidden($"{document.Code} is checked out by {document.CheckedOutBy}; only they or a manager of the document can cancel it");
        }

        var holder = document.CheckedOutBy;
        ClearCheckOut(document);
        await records.SaveAsync(document, caller, cancellationToken);
        await records.LogAsync(document, DocumentActions.CheckOutCancelled, caller, cancellationToken, document.CurrentVersion,
            IsHolderName(holder, caller) ? null : $"Check-out of {holder} cancelled");
        return document;
    }

    private async Task<DocumentVersion> SaveVersionAsync(
        PlatformDocument document, StoredFile file, string fileName, string? comment, int? restoredFrom, bool checkIn, PlatformCaller caller,
        CancellationToken cancellationToken)
    {
        var revision = document.Revision;
        var number = document.CurrentVersion + 1;
        var now = DateTime.UtcNow;
        var version = NewVersion(document, number, file, fileName, comment, caller, now);
        version.Id = ObjectId.GenerateNewId().ToString();
        version.RestoredFrom = restoredFrom;
        var wasCheckedOut = document.CheckedOutBy is not null;

        await MongoTransactions.RunAsync(client, async token =>
        {
            document.Revision = revision;
            document.CurrentVersion = number;
            document.CurrentVersionId = version.Id;
            document.FileName = fileName;
            document.ContentType = version.ContentType;
            document.Extension = DocumentText.Extension(fileName);
            document.Size = file.Size;
            document.Sha256 = file.Sha256;
            if (checkIn) ClearCheckOut(document);
            await versions.CreateAsync(version, token);
            await versions.SupersedeOthersAsync(document.Id, version.Id, token);
            await records.SaveAsync(document, caller, token);
            await records.LogAsync(document, restoredFrom is null ? DocumentActions.VersionAdded : DocumentActions.VersionRestored, caller, token, number,
                restoredFrom is null ? $"{fileName} ({DocumentText.Size(file.Size)}){(comment is null ? "" : ": " + comment)}" : $"from version {restoredFrom}");
            if (checkIn && wasCheckedOut)
            {
                await records.LogAsync(document, DocumentActions.CheckedIn, caller, token, number);
            }
        }, cancellationToken);
        return version;
    }

    private static void RequireNotCheckedOutByOther(PlatformDocument document, PlatformCaller caller, string level)
    {
        if (document.CheckedOutBy is not null && !IsHolder(document, caller))
        {
            throw PlatformException.Conflict(
                $"{document.Code} is checked out by {document.CheckedOutBy}" +
                (DocumentAccessLevels.Rank(level) >= DocumentAccessLevels.Rank(DocumentAccessLevels.Manage) ? "; cancel the check-out first" : "; wait until they check it in"));
        }
    }

    private static bool IsHolder(PlatformDocument document, PlatformCaller caller) =>
        !caller.Actor.IsService && document.CheckedOutKeys.Intersect(caller.Actor.AssigneeKeys, StringComparer.OrdinalIgnoreCase).Any();

    private static bool IsHolderName(string? holder, PlatformCaller caller) => string.Equals(holder, caller.Actor.Name, StringComparison.OrdinalIgnoreCase);

    private static void ClearCheckOut(PlatformDocument document)
    {
        document.CheckedOutBy = null;
        document.CheckedOutKeys = [];
        document.CheckedOutAt = null;
    }
}
