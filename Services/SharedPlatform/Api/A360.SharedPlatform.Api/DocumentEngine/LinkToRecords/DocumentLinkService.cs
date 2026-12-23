using A360.Repository.Transactions;
using MongoDB.Driver;

namespace A360.SharedPlatform.Api.DocumentEngine.LinkToRecords;

/// <summary>A document on a record, as the caller may see it.</summary>
public sealed record LinkedDocument(DocumentLink Link, DocumentSummary Document, string? LinkedFrom = null, string? Status = null);

/// <summary>The record as the modules described it when linking (header of "Linked Documents").</summary>
public sealed record RecordHeader(string Module, string RecordType, string RecordId, string? Reference, string? Title, IReadOnlyDictionary<string, string> Info, int Documents);

/// <summary>A record's documents; <c>Hidden</c> counts the ones linked that the caller may not see.</summary>
public sealed record RecordDocuments(string Module, string RecordType, string? RecordId, IReadOnlyList<LinkedDocument> Documents, int Hidden, RecordHeader? Record = null);

public sealed record SharedDocument(string DocumentId, string DocumentCode, string Title);

/// <summary>Another record with the same documents; <c>Status</c> is the record's own, when the caller may see its module.</summary>
public sealed record OtherLinkedRecord(
    string Module, string RecordType, string RecordId, string? Reference, string? Title, IReadOnlyList<SharedDocument> SharedDocuments, DateTime LastLinkedAt, string? Status = null);

/// <summary>The details lists show of a document, with the caller's access.</summary>
public sealed record DocumentSummary(
    string Id, string Code, string Title, string? Category, IReadOnlyList<string> Tags, string FileName, string ContentType, long Size, int CurrentVersion,
    string Status, string Visibility, string Owner, DateTime? ExpiresOn, bool Expired, string? CheckedOutBy, int LinkCount, DateTime? UpdatedAt, string MyLevel,
    string? DocumentType = null, string FileType = "", string SizeText = "", string? FolderId = null, string? FolderPath = null, string? Department = null,
    string? CurrentVersionLabel = null, string? LatestVersionLabel = null, string ApprovalStatus = DocumentApprovalStatus.Approved, DateTime? CreatedAt = null,
    string? CreatedBy = null)
{
    /// <param name="level">The caller's level worked out with user groups (else module permissions, owner and grants only).</param>
    public static DocumentSummary From(PlatformDocument d, PlatformCaller caller, DateTime today, string? level = null) =>
        new(d.Id, d.Code, d.Title, d.Category, d.Tags, d.FileName, d.ContentType, d.Size, d.CurrentVersion, d.Status ?? PlatformDocumentStatus.Active, d.Visibility,
            d.Owner, d.ExpiresOn, d.ExpiresOn is { } e && e < today, d.CheckedOutBy, d.LinkCount, d.UpdatedAt, level ?? DocumentAccessPolicy.LevelOf(d, caller),
            d.Category, DocumentText.FileType(d.Extension), DocumentText.Size(d.Size), d.FolderId, d.FolderPath, d.Department,
            d.CurrentVersionLabel ?? $"v{d.CurrentVersion}.0", d.LatestVersionLabel ?? d.CurrentVersionLabel ?? $"v{Math.Max(d.LatestVersion, d.CurrentVersion)}.0",
            d.ApprovalStatus ?? DocumentApprovalStatus.Approved, d.CreatedAt, d.CreatedBy);
}

/// <summary>
/// Link to Records: attaches documents to records of any module (module + record type + record id), lists a record's
/// documents (only those the caller may see) and removes links. Linking needs Edit access to the document.
/// </summary>
public sealed class DocumentLinkService(IMongoClient client, DocumentRecords records, DocumentLinkRepository links, DocumentActivityRepository? activity = null)
{
    public static RecordRef CheckRecord(RecordRef record)
    {
        var module = DocumentText.Clean(record.Module, 200);
        var recordType = DocumentText.Clean(record.RecordType, 200);
        var recordId = DocumentText.Clean(record.RecordId, 200);
        if (module is null || module.Length > 80 || recordType is null || recordType.Length > 80 || recordId is null || recordId.Length > 100)
        {
            throw PlatformException.Invalid("Give the record's module, record type and id (e.g. Maintenance · Work Order · its id)");
        }

        var info = (record.Info ?? new Dictionary<string, string>())
            .Where(i => DocumentText.Clean(i.Key, 40) is not null && DocumentText.Clean(i.Value, 300) is not null).Take(20)
            .ToDictionary(i => DocumentText.Clean(i.Key, 40)!, i => DocumentText.Clean(i.Value, 300)!);
        return new RecordRef(module, recordType, recordId, DocumentText.Clean(record.Reference, 80), DocumentText.Clean(record.Title, 200),
            DocumentText.Clean(record.Purpose, 60), DocumentText.Clean(record.LinkedFrom, 80), info);
    }

    /// <summary>Adds the link (or returns the one there) and updates the document's link count; joins the running transaction.</summary>
    public static async Task<DocumentLink> AddAsync(
        PlatformDocument document, RecordRef record, PlatformCaller caller, DocumentLinkRepository links, DocumentRecords records, CancellationToken cancellationToken)
    {
        if (await links.FindAsync(document.Id, record.Module!, record.RecordType!, record.RecordId!, cancellationToken) is { } existing)
        {
            return existing;
        }

        var now = DateTime.UtcNow;
        var link = await links.CreateAsync(new DocumentLink
        {
            DocumentId = document.Id, DocumentCode = document.Code, Module = record.Module!, RecordType = record.RecordType!, RecordId = record.RecordId!,
            Reference = record.Reference, Title = record.Title, Purpose = record.Purpose, LinkedBy = caller.Actor.Name, LinkedAt = now,
            LinkedFrom = record.LinkedFrom, RecordInfo = record.Info is null ? [] : new Dictionary<string, string>(record.Info),
            ClientId = document.ClientId, TenantId = document.TenantId, CreatedAt = now, CreatedBy = caller.Actor.Name
        }, cancellationToken);
        document.LinkCount = (int)await links.CountForDocumentAsync(document.Id, cancellationToken);
        await records.SaveAsync(document, caller, cancellationToken);
        await records.LogAsync(document, DocumentActions.Linked, caller, cancellationToken, detail: Describe(link), record: KeyOf(link));
        return link;
    }

    public async Task<DocumentLink> LinkAsync(string documentId, RecordRef record, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var checkedRecord = CheckRecord(record);
        var (document, _) = await records.GetAsync(documentId, caller, DocumentAccessLevels.Edit, cancellationToken);
        DocumentRecords.RequireActive(document);
        var revision = document.Revision;
        DocumentLink? link = null;
        await MongoTransactions.RunAsync(client, async token =>
        {
            document.Revision = revision;
            link = await AddAsync(document, checkedRecord, caller, links, records, token);
        }, cancellationToken);
        return link!;
    }

    public async Task UnlinkAsync(string linkId, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var link = await links.GetVisibleAsync(linkId, caller.ClientId, cancellationToken) ?? throw PlatformException.NotFound("Link not found");
        var (document, _) = await records.GetAsync(link.DocumentId, caller, DocumentAccessLevels.Edit, cancellationToken);
        var revision = document.Revision;
        await MongoTransactions.RunAsync(client, async token =>
        {
            document.Revision = revision;
            await links.RemoveAsync(link.Id, token);
            document.LinkCount = (int)await links.CountForDocumentAsync(document.Id, token);
            await records.SaveAsync(document, caller, token);
            await records.LogAsync(document, DocumentActions.Unlinked, caller, token, detail: Describe(link), record: KeyOf(link));
        }, cancellationToken);
    }

    /// <summary>Marks a link Inactive (still listed, no longer in use on the record) or Active again (Edit).</summary>
    public async Task<DocumentLink> SetStatusAsync(string linkId, string? status, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var next = DocumentLinkStatus.All.FirstOrDefault(s => s.Equals(status?.Trim(), StringComparison.OrdinalIgnoreCase))
                   ?? throw PlatformException.Invalid($"Status is {string.Join(" or ", DocumentLinkStatus.All)}");
        var link = await links.GetVisibleAsync(linkId, caller.ClientId, cancellationToken) ?? throw PlatformException.NotFound("Link not found");
        var (document, _) = await records.GetAsync(link.DocumentId, caller, DocumentAccessLevels.Edit, cancellationToken);
        if ((link.Status ?? DocumentLinkStatus.Active) == next) return link;
        link.Status = next;
        await links.SetStatusAsync(link.Id, next, caller.Actor.Name, cancellationToken);
        await records.LogAsync(document, next == DocumentLinkStatus.Active ? DocumentActions.LinkActivated : DocumentActions.LinkDeactivated, caller, cancellationToken, detail: Describe(link),
            record: KeyOf(link));
        return link;
    }

    /// <summary>The document already on the record whose current file has this name, when the caller may change it.</summary>
    public async Task<PlatformDocument?> SameFileAsync(RecordRef record, string? fileName, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var name = DocumentText.FileName(fileName);
        var (m, r, id) = Record(record.Module, record.RecordType, record.RecordId);
        var on = await VisibleAsync((await links.ForRecordAsync(caller.ClientId, m, r, id, cancellationToken)).Select(l => l.DocumentId), caller, cancellationToken);
        var level = await records.LevelsAsync(caller, cancellationToken);
        return on.Values.FirstOrDefault(d => Same(d.FileName, name) && d.Status != PlatformDocumentStatus.Archived
                                             && DocumentAccessLevels.Rank(level(d)) >= DocumentAccessLevels.Rank(DocumentAccessLevels.Edit));
    }

    /// <summary>The documents of a record (or of every record of the type when no id) that the caller may see.</summary>
    public async Task<RecordDocuments> ForRecordAsync(string? module, string? recordType, string? recordId, PlatformCaller caller, CancellationToken cancellationToken)
    {
        if (DocumentText.Clean(module, 200) is not { } m || DocumentText.Clean(recordType, 200) is not { } r)
        {
            throw PlatformException.Invalid("Give module and recordType (and recordId for one record)");
        }

        var found = await links.ForRecordAsync(caller.ClientId, m, r, DocumentText.Clean(recordId, 200), cancellationToken);
        var visible = await VisibleAsync(found.Select(l => l.DocumentId), caller, cancellationToken);
        var level = await records.LevelsAsync(caller, cancellationToken);
        var today = DateTime.UtcNow.Date;
        var documents = found.Where(l => visible.ContainsKey(l.DocumentId))
            .Select(l =>
            {
                var summary = DocumentSummary.From(visible[l.DocumentId], caller, today, level(visible[l.DocumentId]));
                return new LinkedDocument(l, summary, l.LinkedFrom ?? l.Module, l.Status == DocumentLinkStatus.Inactive ? l.Status : summary.Expired ? "Expired" : summary.Status);
            }).ToList();
        var header = DocumentText.Clean(recordId, 200) is { } id && found.Count > 0
            ? new RecordHeader(m, r, id, found.Select(l => l.Reference).FirstOrDefault(x => x is not null), found.Select(l => l.Title).FirstOrDefault(x => x is not null),
                found.OrderByDescending(l => l.LinkedAt).Select(l => l.RecordInfo).FirstOrDefault(i => i.Count > 0) ?? new Dictionary<string, string>(), documents.Count)
            : null;
        return new RecordDocuments(m, r, DocumentText.Clean(recordId, 200), documents, found.Count - documents.Count, header);
    }

    /// <summary>
    /// "Document History" of a record: what happened to the documents on it that the caller may see, and the links to it that
    /// were made and removed. What was done to the same documents on other records is left out.
    /// </summary>
    public async Task<IReadOnlyList<DocumentActivity>> HistoryAsync(
        string? module, string? recordType, string? recordId, int? limit, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var (m, r, id) = Record(module, recordType, recordId);
        if (activity is null) return [];
        var take = Math.Clamp(limit ?? 200, 1, 1000);
        var key = DocumentActivity.RecordKey(m, r, id);
        var on = (await links.ForRecordAsync(caller.ClientId, m, r, id, cancellationToken)).Select(l => l.DocumentId).ToHashSet();
        var linking = await activity.ForRecordAsync(caller.ClientId, key, take, cancellationToken);
        var visible = await VisibleAsync(on.Concat(linking.Select(a => a.DocumentId)), caller, cancellationToken);
        var done = await activity.ForDocumentsAsync(visible.Keys.Where(on.Contains).ToList(), 1000, cancellationToken);
        return done.Where(a => a.Record is null || a.Record == key).Concat(linking.Where(a => visible.ContainsKey(a.DocumentId))).DistinctBy(a => a.Id)
            .OrderByDescending(a => a.At).Take(take).ToList();
    }

    /// <summary>"Related Records": the other records the documents on this record are linked to.</summary>
    public async Task<IReadOnlyList<OtherLinkedRecord>> RelatedAsync(string? module, string? recordType, string? recordId, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var (m, r, id) = Record(module, recordType, recordId);
        var visible = await VisibleAsync((await links.ForRecordAsync(caller.ClientId, m, r, id, cancellationToken)).Select(l => l.DocumentId), caller, cancellationToken);
        var others = (await links.ForDocumentsAsync(visible.Keys.ToList(), cancellationToken))
            .Where(l => !(Same(l.Module, m) && Same(l.RecordType, r) && l.RecordId == id));
        return others.GroupBy(l => (l.Module.ToLowerInvariant(), l.RecordType.ToLowerInvariant(), l.RecordId))
            .Select(g => new OtherLinkedRecord(g.First().Module, g.First().RecordType, g.First().RecordId, g.Select(l => l.Reference).FirstOrDefault(x => x is not null),
                g.Select(l => l.Title).FirstOrDefault(x => x is not null),
                g.Select(l => new SharedDocument(l.DocumentId, l.DocumentCode, visible[l.DocumentId].Title)).DistinctBy(d => d.DocumentId).ToList(), g.Max(l => l.LinkedAt))).ToList();
    }

    /// <summary>The documents (by id) the caller may see, with groups and policies.</summary>
    private async Task<Dictionary<string, PlatformDocument>> VisibleAsync(IEnumerable<string> documentIds, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var ids = documentIds.Distinct().ToList();
        return ids.Count == 0
            ? []
            : (await records.Documents.SearchAsync(await records.QueryAsync(caller, cancellationToken) with { Ids = ids, Status = null, Limit = 1000 }, cancellationToken))
                .ToDictionary(d => d.Id);
    }

    private static (string Module, string RecordType, string RecordId) Record(string? module, string? recordType, string? recordId) =>
        DocumentText.Clean(module, 200) is { } m && DocumentText.Clean(recordType, 200) is { } r && DocumentText.Clean(recordId, 200) is { } id
            ? (m, r, id)
            : throw PlatformException.Invalid("Give module, recordType and recordId");

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    public async Task<IReadOnlyList<DocumentLink>> ForDocumentAsync(string id, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var (document, _) = await records.GetAsync(id, caller, DocumentAccessLevels.View, cancellationToken);
        return await links.ForDocumentAsync(document.Id, cancellationToken);
    }

    private static string KeyOf(DocumentLink link) => DocumentActivity.RecordKey(link.Module, link.RecordType, link.RecordId);

    private static string Describe(DocumentLink link) =>
        $"{link.Module} · {link.RecordType} {link.Reference ?? link.RecordId}{(link.Purpose is null ? "" : $" ({link.Purpose})")}";
}
