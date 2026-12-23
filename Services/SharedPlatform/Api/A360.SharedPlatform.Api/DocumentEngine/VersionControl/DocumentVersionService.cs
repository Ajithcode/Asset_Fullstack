using A360.Repository.Transactions;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Api.DocumentEngine.VersionControl;

public sealed record AddVersionCommand(Stream Content, string? FileName, string? Comment, bool KeepCheckedOut = false, string? VersionType = null);

/// <summary>
/// "Create New Version": Minor (v2.0 → v2.1) or Major (→ v3.0) from the latest version, a change summary with what was
/// added / removed / modified, an approval status (Draft, Pending or Approved) and whether it becomes the current version
/// (approved versions only). The file is optional: without one the version shares the latest version's file.
/// </summary>
public sealed record CreateVersionCommand(
    Stream? Content, string? FileName, string? VersionType, string? ChangeSummary, IEnumerable<string>? Added = null, IEnumerable<string>? Removed = null,
    IEnumerable<string>? Modified = null, string? Status = null, bool SetAsCurrent = false);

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

    /// <summary>v{major}.{minor} of a version (versions before labels: v{number}.0).</summary>
    public static (int Major, int Minor) LabelOf(DocumentVersion? version, int fallback) =>
        version is null ? (Math.Max(1, fallback), 0) : (version.Major ?? version.Number, version.Minor ?? 0);

    public static (int Major, int Minor) Next((int Major, int Minor) latest, string type) =>
        type == DocumentVersionTypes.Major ? (latest.Major + 1, 0) : (latest.Major, latest.Minor + 1);

    public static string TypeOf(string? type) =>
        DocumentVersionTypes.All.FirstOrDefault(t => t.Equals(DocumentText.Clean(type) ?? DocumentVersionTypes.Minor, StringComparison.OrdinalIgnoreCase))
        ?? throw PlatformException.Invalid("Version type is Minor or Major");

    /// <summary>
    /// Who may approve, reject or publish versions: managers of the document, Approve permission, or a group / policy with
    /// Approve on it; also everyone who may edit the document when the client needs no approval.
    /// </summary>
    public async Task<bool> CanApproveAsync(PlatformDocument document, PlatformCaller caller, string level, CancellationToken cancellationToken) =>
        level == DocumentAccessLevels.Manage || caller.Allows(A360.Security.A360Actions.Approve)
        || (level == DocumentAccessLevels.Edit && storage.Governance is not null && !(await storage.Governance.SettingsAsync(document.ClientId, cancellationToken)).ApprovalRequired)
        || (records.Groups is not null && DocumentGroupAccess.ActionsOn(document, await records.Groups.GrantsAsync(caller, cancellationToken)).Contains(DocumentPermissions.Approve));

    public Task<string> LevelAsync(PlatformDocument document, PlatformCaller caller, CancellationToken cancellationToken) => records.LevelAsync(document, caller, cancellationToken);

    /// <summary>The client keeps no history: versions that aren't current any more are archived.</summary>
    private async Task<bool> ArchivesOldAsync(PlatformDocument document, CancellationToken cancellationToken) =>
        storage.Governance is not null && !(await storage.Governance.SettingsAsync(document.ClientId, cancellationToken)).KeepHistory;

    /// <summary>"Create New Version" (see <see cref="CreateVersionCommand"/>).</summary>
    public async Task<(PlatformDocument Document, DocumentVersion Version)> CreateAsync(string id, CreateVersionCommand command, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var (document, level) = await records.GetAsync(id, caller, DocumentAccessLevels.Edit, cancellationToken);
        DocumentRecords.RequireActive(document);
        RequireNotCheckedOutByOther(document, caller, level);
        var type = TypeOf(command.VersionType);
        var summary = DocumentText.Clean(command.ChangeSummary, 1000);
        if (summary is null || summary.Length > 500) throw PlatformException.Invalid("A change summary is required (at most 500 characters)");
        var status = DocumentApprovalStatus.All.FirstOrDefault(s => s.Equals(DocumentText.Clean(command.Status) ?? DocumentApprovalStatus.Pending, StringComparison.OrdinalIgnoreCase));
        if (status is null or DocumentApprovalStatus.Rejected) throw PlatformException.Invalid("Status is Draft, Pending or Approved");
        if (command.SetAsCurrent && status != DocumentApprovalStatus.Approved) throw PlatformException.Invalid("Only an approved version can be set as the current version");
        if (status == DocumentApprovalStatus.Approved && !await CanApproveAsync(document, caller, level, cancellationToken))
        {
            throw PlatformException.Forbidden("You can't approve versions of this document; save it as Pending for an approver");
        }

        var latest = await versions.LatestAsync(document.Id, cancellationToken) ?? throw PlatformException.Conflict($"{document.Code} has no versions");
        var last = await versions.LatestAsync(document.Id, cancellationToken, deletedToo: true) ?? latest;
        var archiveOld = await ArchivesOldAsync(document, cancellationToken);
        StoredFile file;
        string fileName;
        var shared = command.Content is null;
        if (command.Content is { } content)
        {
            fileName = DocumentText.FileName(command.FileName);
            file = await storage.StoreAsync(content, fileName, document.ClientId, cancellationToken);
            if (file.Sha256 == latest.Sha256)
            {
                await files.DeleteAsync(file.Id, CancellationToken.None);
                throw PlatformException.Conflict($"This file is the same as {latest.DisplayLabel}; leave the file out to make a version of the same file");
            }
        }
        else
        {
            (file, fileName) = (new StoredFile(latest.FileId, latest.Size, latest.Sha256), latest.FileName);
        }

        var now = DateTime.UtcNow;
        var (major, minor) = Next(LabelOf(last, last.Number), type);
        var version = NewVersion(document, last.Number + 1, file, fileName, summary, caller, now);
        version.Id = ObjectId.GenerateNewId().ToString();
        (version.Major, version.Minor, version.Label, version.VersionType) = (major, minor, $"v{major}.{minor}", type);
        (version.ChangeSummary, version.Added, version.Removed, version.Modified) = (summary, DocumentText.Lines(command.Added), DocumentText.Lines(command.Removed), DocumentText.Lines(command.Modified));
        version.ApprovalStatus = status;
        version.FileShared = shared;
        version.Status = command.SetAsCurrent ? DocumentVersionStatus.Current : DocumentVersionStatus.Proposed;
        if (status == DocumentApprovalStatus.Approved) (version.DecidedBy, version.DecidedAt) = (caller.Actor.Name, now);

        var revision = document.Revision;
        var wasCheckedOut = document.CheckedOutBy is not null;
        try
        {
            await MongoTransactions.RunAsync(client, async token =>
            {
                document.Revision = revision;
                document.LatestVersion = version.Number;
                document.LatestVersionLabel = version.Label;
                if (command.SetAsCurrent)
                {
                    MakeCurrent(document, version);
                    ClearCheckOut(document);
                }

                await versions.CreateAsync(version, token);
                if (command.SetAsCurrent) await versions.SupersedeOthersAsync(document.Id, version.Id, token, archiveOld);
                await records.SaveAsync(document, caller, token);
                await records.LogAsync(document, DocumentActions.VersionAdded, caller, token, version.Number,
                    $"{version.Label} ({type.ToLowerInvariant()}, {status.ToLowerInvariant()}{(command.SetAsCurrent ? ", current" : "")}): {summary}");
                if (command.SetAsCurrent && wasCheckedOut) await records.LogAsync(document, DocumentActions.CheckedIn, caller, token, version.Number);
            }, cancellationToken);
        }
        catch
        {
            if (!shared) await files.DeleteAsync(file.Id, CancellationToken.None);
            throw;
        }

        return (document, version);
    }

    /// <summary>Approves a pending (or draft) version, and makes it current when <paramref name="setAsCurrent"/>.</summary>
    public async Task<(PlatformDocument Document, DocumentVersion Version)> ApproveAsync(
        string id, int number, string? comment, bool setAsCurrent, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var (document, level, version) = await DecidableAsync(id, number, caller, cancellationToken);
        if (version.EffectiveApproval == DocumentApprovalStatus.Approved && (!setAsCurrent || version.Number == document.CurrentVersion))
        {
            throw PlatformException.Conflict($"{version.DisplayLabel} is already approved");
        }

        if (version.EffectiveApproval == DocumentApprovalStatus.Rejected) throw PlatformException.Conflict($"{version.DisplayLabel} was rejected; create a new version");
        if (setAsCurrent) RequireNotCheckedOutByOther(document, caller, level);
        var now = DateTime.UtcNow;
        if (version.EffectiveApproval != DocumentApprovalStatus.Approved)
        {
            (version.ApprovalStatus, version.DecidedBy, version.DecidedAt, version.DecisionComment) = (DocumentApprovalStatus.Approved, caller.Actor.Name, now, DocumentText.Clean(comment, 500));
        }

        await DecideAsync(document, version, setAsCurrent, DocumentActions.VersionApproved, caller, cancellationToken);
        return (document, version);
    }

    public async Task<(PlatformDocument Document, DocumentVersion Version)> RejectAsync(string id, int number, string? reason, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var (document, _, version) = await DecidableAsync(id, number, caller, cancellationToken);
        if (version.EffectiveApproval is not (DocumentApprovalStatus.Pending or DocumentApprovalStatus.Draft))
        {
            throw PlatformException.Conflict($"{version.DisplayLabel} is {version.EffectiveApproval.ToLowerInvariant()}; only pending or draft versions can be rejected");
        }

        if (DocumentText.Clean(reason, 1000) is not { Length: <= 500 } why) throw PlatformException.Invalid("Give the reason (at most 500 characters)");
        (version.ApprovalStatus, version.DecidedBy, version.DecidedAt, version.DecisionComment) = (DocumentApprovalStatus.Rejected, caller.Actor.Name, DateTime.UtcNow, why);
        await DecideAsync(document, version, false, DocumentActions.VersionRejected, caller, cancellationToken);
        return (document, version);
    }

    /// <summary>Makes an approved version the current one (newer or older than the current).</summary>
    public async Task<(PlatformDocument Document, DocumentVersion Version)> SetCurrentAsync(string id, int number, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var (document, level, version) = await DecidableAsync(id, number, caller, cancellationToken);
        if (version.EffectiveApproval != DocumentApprovalStatus.Approved) throw PlatformException.Invalid("Only an approved version can be set as the current version");
        if (version.Number == document.CurrentVersion) throw PlatformException.Conflict($"{version.DisplayLabel} is already the current version");
        RequireNotCheckedOutByOther(document, caller, level);
        await DecideAsync(document, version, true, DocumentActions.VersionMadeCurrent, caller, cancellationToken);
        return (document, version);
    }

    /// <summary>Puts a version that isn't current away, or takes it back (approvers).</summary>
    public async Task<(PlatformDocument Document, DocumentVersion Version)> SetArchivedAsync(string id, int number, bool archived, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var (document, _, version) = await DecidableAsync(id, number, caller, cancellationToken);
        if (archived && version.Number == document.CurrentVersion) throw PlatformException.Conflict($"{version.DisplayLabel} is the current version; make another one current first");
        if (version.Archived == archived) return (document, version);
        (version.Archived, version.UpdatedAt, version.UpdatedBy) = (archived, DateTime.UtcNow, caller.Actor.Name);
        await versions.SetPlaceAsync(version, cancellationToken);
        await records.LogAsync(document, DocumentActions.VersionArchived, caller, cancellationToken, version.Number, archived ? version.DisplayLabel : $"{version.DisplayLabel} taken back");
        return (document, version);
    }

    /// <summary>
    /// Deletes a version (Manage): not the current one, one that was signed or is out for signature, or while the document
    /// is on legal hold. Its number isn't used again.
    /// </summary>
    public async Task<PlatformDocument> DeleteAsync(string id, int number, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var (document, _) = await records.GetAsync(id, caller, DocumentAccessLevels.Manage, cancellationToken);
        DocumentRecords.RequireActive(document);
        var version = await versions.GetAsync(document.Id, number, cancellationToken) ?? throw PlatformException.NotFound($"{document.Code} has no version {number}");
        if (version.Number == document.CurrentVersion) throw PlatformException.Conflict($"{version.DisplayLabel} is the current version; make another one current first");
        if (storage.Governance is not null) await storage.Governance.RequireNoHoldAsync(document, cancellationToken);
        if (await versions.SignedAsync(document.Id, number, cancellationToken)) throw PlatformException.Conflict($"{version.DisplayLabel} was signed or is out for signature; archive it instead");
        var latest = (await versions.ForDocumentAsync(document.Id, cancellationToken)).First(v => v.Number != number);
        (version.IsDeleted, version.UpdatedAt, version.UpdatedBy) = (true, DateTime.UtcNow, caller.Actor.Name);
        var revision = document.Revision;
        await MongoTransactions.RunAsync(client, async token =>
        {
            document.Revision = revision;
            (document.LatestVersion, document.LatestVersionLabel) = (latest.Number, latest.DisplayLabel);
            await versions.SetPlaceAsync(version, token);
            await records.SaveAsync(document, caller, token);
            await records.LogAsync(document, DocumentActions.VersionDeleted, caller, token, version.Number, version.DisplayLabel);
        }, cancellationToken);
        return document;
    }

    private async Task<(PlatformDocument Document, string Level, DocumentVersion Version)> DecidableAsync(
        string id, int number, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var (document, level) = await records.GetAsync(id, caller, DocumentAccessLevels.View, cancellationToken);
        DocumentRecords.RequireActive(document);
        var version = await versions.GetAsync(document.Id, number, cancellationToken) ?? throw PlatformException.NotFound($"{document.Code} has no version {number}");
        if (!await CanApproveAsync(document, caller, level, cancellationToken))
        {
            throw PlatformException.Forbidden($"You can't approve versions of {document.Code}. Ask its owner ({document.Owner}) or an approver.");
        }

        return (document, level, version);
    }

    private async Task DecideAsync(PlatformDocument document, DocumentVersion version, bool makeCurrent, string action, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var revision = document.Revision;
        var archiveOld = makeCurrent && await ArchivesOldAsync(document, cancellationToken);
        await MongoTransactions.RunAsync(client, async token =>
        {
            document.Revision = revision;
            if (makeCurrent)
            {
                MakeCurrent(document, version);
                version.Status = DocumentVersionStatus.Current;
                version.Archived = false;
            }

            await versions.SetApprovalAsync(version, token);
            if (makeCurrent)
            {
                await versions.SupersedeOthersAsync(document.Id, version.Id, token, archiveOld);
                await records.SaveAsync(document, caller, token);
            }

            await records.LogAsync(document, action, caller, token, version.Number,
                $"{version.DisplayLabel}{(version.DecisionComment is null ? "" : ": " + version.DecisionComment)}{(makeCurrent && action != DocumentActions.VersionMadeCurrent ? " (now current)" : "")}");
        }, cancellationToken);
    }

    private static void MakeCurrent(PlatformDocument document, DocumentVersion version)
    {
        document.CurrentVersion = version.Number;
        document.CurrentVersionId = version.Id;
        document.CurrentVersionLabel = version.DisplayLabel;
        document.ApprovalStatus = version.EffectiveApproval;
        document.FileName = version.FileName;
        document.ContentType = version.ContentType;
        document.Extension = DocumentText.Extension(version.FileName);
        document.Size = version.Size;
        document.Sha256 = version.Sha256;
    }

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
            var version = await SaveVersionAsync(document, stored, fileName, comment, null, !command.KeepCheckedOut, caller, cancellationToken, TypeOf(command.VersionType));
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
        CancellationToken cancellationToken, string type = DocumentVersionTypes.Minor)
    {
        var revision = document.Revision;
        var latest = await versions.LatestAsync(document.Id, cancellationToken, deletedToo: true);
        var archiveOld = await ArchivesOldAsync(document, cancellationToken);
        var number = Math.Max(latest?.Number ?? 0, document.CurrentVersion) + 1;
        var now = DateTime.UtcNow;
        var version = NewVersion(document, number, file, fileName, comment, caller, now);
        version.Id = ObjectId.GenerateNewId().ToString();
        version.RestoredFrom = restoredFrom;
        var (major, minor) = Next(LabelOf(latest, document.CurrentVersion), type);
        (version.Major, version.Minor, version.Label, version.VersionType) = (major, minor, $"v{major}.{minor}", type);
        (version.ApprovalStatus, version.DecidedBy, version.DecidedAt, version.ChangeSummary) = (DocumentApprovalStatus.Approved, caller.Actor.Name, now, comment);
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
            document.CurrentVersionLabel = version.Label;
            document.LatestVersion = number;
            document.LatestVersionLabel = version.Label;
            document.ApprovalStatus = DocumentApprovalStatus.Approved;
            if (checkIn) ClearCheckOut(document);
            await versions.CreateAsync(version, token);
            await versions.SupersedeOthersAsync(document.Id, version.Id, token, archiveOld);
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
