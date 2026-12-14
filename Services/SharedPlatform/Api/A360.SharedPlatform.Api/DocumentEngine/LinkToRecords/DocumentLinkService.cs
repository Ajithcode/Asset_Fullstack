using A360.Repository.Transactions;
using MongoDB.Driver;

namespace A360.SharedPlatform.Api.DocumentEngine.LinkToRecords;

/// <summary>A document on a record, as the caller may see it.</summary>
public sealed record LinkedDocument(DocumentLink Link, DocumentSummary Document);

/// <summary>A record's documents; <c>Hidden</c> counts the ones linked that the caller may not see.</summary>
public sealed record RecordDocuments(string Module, string RecordType, string? RecordId, IReadOnlyList<LinkedDocument> Documents, int Hidden);

/// <summary>The details lists show of a document, with the caller's access.</summary>
public sealed record DocumentSummary(
    string Id, string Code, string Title, string? Category, IReadOnlyList<string> Tags, string FileName, string ContentType, long Size, int CurrentVersion,
    string Status, string Visibility, string Owner, DateTime? ExpiresOn, bool Expired, string? CheckedOutBy, int LinkCount, DateTime? UpdatedAt, string MyLevel)
{
    public static DocumentSummary From(PlatformDocument d, PlatformCaller caller, DateTime today) =>
        new(d.Id, d.Code, d.Title, d.Category, d.Tags, d.FileName, d.ContentType, d.Size, d.CurrentVersion, d.Status ?? PlatformDocumentStatus.Active, d.Visibility,
            d.Owner, d.ExpiresOn, d.ExpiresOn is { } e && e < today, d.CheckedOutBy, d.LinkCount, d.UpdatedAt, DocumentAccessPolicy.LevelOf(d, caller));
}

/// <summary>
/// Link to Records: attaches documents to records of any module (module + record type + record id), lists a record's
/// documents (only those the caller may see) and removes links. Linking needs Edit access to the document.
/// </summary>
public sealed class DocumentLinkService(IMongoClient client, DocumentRecords records, DocumentLinkRepository links)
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

        return new RecordRef(module, recordType, recordId, DocumentText.Clean(record.Reference, 80), DocumentText.Clean(record.Title, 200),
            DocumentText.Clean(record.Purpose, 60));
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
            ClientId = document.ClientId, TenantId = document.TenantId, CreatedAt = now, CreatedBy = caller.Actor.Name
        }, cancellationToken);
        document.LinkCount = (int)await links.CountForDocumentAsync(document.Id, cancellationToken);
        await records.SaveAsync(document, caller, cancellationToken);
        await records.LogAsync(document, DocumentActions.Linked, caller, cancellationToken, detail: Describe(link));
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
            await records.LogAsync(document, DocumentActions.Unlinked, caller, token, detail: Describe(link));
        }, cancellationToken);
    }

    /// <summary>The documents of a record (or of every record of the type when no id) that the caller may see.</summary>
    public async Task<RecordDocuments> ForRecordAsync(string? module, string? recordType, string? recordId, PlatformCaller caller, CancellationToken cancellationToken)
    {
        if (DocumentText.Clean(module, 200) is not { } m || DocumentText.Clean(recordType, 200) is not { } r)
        {
            throw PlatformException.Invalid("Give module and recordType (and recordId for one record)");
        }

        var found = await links.ForRecordAsync(caller.ClientId, m, r, DocumentText.Clean(recordId, 200), cancellationToken);
        var ids = found.Select(l => l.DocumentId).Distinct().ToList();
        var visible = ids.Count == 0
            ? []
            : (await records.Documents.SearchAsync(DocumentAccessPolicy.Query(caller) with { Ids = ids, Limit = 1000 }, cancellationToken)).ToDictionary(d => d.Id);
        var today = DateTime.UtcNow.Date;
        var documents = found.Where(l => visible.ContainsKey(l.DocumentId))
            .Select(l => new LinkedDocument(l, DocumentSummary.From(visible[l.DocumentId], caller, today))).ToList();
        return new RecordDocuments(m, r, DocumentText.Clean(recordId, 200), documents, found.Count - documents.Count);
    }

    public async Task<IReadOnlyList<DocumentLink>> ForDocumentAsync(string id, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var (document, _) = await records.GetAsync(id, caller, DocumentAccessLevels.View, cancellationToken);
        return await links.ForDocumentAsync(document.Id, cancellationToken);
    }

    private static string Describe(DocumentLink link) =>
        $"{link.Module} · {link.RecordType} {link.Reference ?? link.RecordId}{(link.Purpose is null ? "" : $" ({link.Purpose})")}";
}
