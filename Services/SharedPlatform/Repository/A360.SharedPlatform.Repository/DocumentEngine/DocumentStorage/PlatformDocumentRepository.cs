using A360.Repository.Repositories;
using A360.SharedPlatform.Repository.Common;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Repository.DocumentEngine.DocumentStorage;

/// <summary>
/// Which documents to list. <c>AccessKeys</c> null: every document of the client (full access); otherwise documents
/// with one of these keys (owner / grant), plus Everyone documents when <c>IncludeEveryone</c>.
/// </summary>
public sealed record DocumentQuery(
    string? ClientId,
    IReadOnlyList<string>? AccessKeys,
    bool IncludeEveryone,
    string? Search = null,
    string? Category = null,
    string? Tag = null,
    string? Status = null,
    DateTime? ExpiresBefore = null,
    IReadOnlyList<string>? OwnerKeys = null,
    IReadOnlyCollection<string>? Ids = null,
    int Limit = 200,
    IReadOnlyCollection<string>? FolderIds = null,
    string? Extension = null,
    DocumentGroupScope? GroupScope = null);

/// <summary>
/// The Everyone documents a person's user groups and access policies let them see (on top of module permissions):
/// all of them, or those in these folders (and below), of these types, with these tags, owned by these users, or these ids.
/// </summary>
public sealed record DocumentGroupScope(
    bool All,
    IReadOnlyCollection<string> FolderIds,
    IReadOnlyCollection<string> Categories,
    IReadOnlyCollection<string> Tags,
    IReadOnlyCollection<string> OwnerKeys,
    IReadOnlyCollection<string> DocumentIds)
{
    public bool IsEmpty => !All && FolderIds.Count == 0 && Categories.Count == 0 && Tags.Count == 0 && OwnerKeys.Count == 0 && DocumentIds.Count == 0;

    public FilterDefinition<PlatformDocument> ToFilter()
    {
        var f = Builders<PlatformDocument>.Filter;
        if (All) return f.Empty;
        var parts = new List<FilterDefinition<PlatformDocument>>();
        if (FolderIds.Count > 0) parts.Add(f.AnyIn(x => x.FolderIds, FolderIds));
        if (Categories.Count > 0) parts.Add(f.Or(Categories.Select(c => f.Regex(x => x.Category, MongoText.Exactly(c)))));
        if (Tags.Count > 0) parts.Add(f.Or(Tags.Select(t => f.Regex("tags", MongoText.Exactly(t)))));
        if (OwnerKeys.Count > 0) parts.Add(f.AnyIn(x => x.OwnerKeys, OwnerKeys));
        if (DocumentIds.Count > 0) parts.Add(f.In(x => x.Id, DocumentIds.Where(MongoObjectId.IsValid)));
        return parts.Count == 0 ? f.Eq(x => x.Id, "-") : f.Or(parts);
    }
}

/// <summary>The Document Storage cards.</summary>
public sealed record DocumentStorageFigures(long Total, long Active, long Archived, int FileTypes, long ExpiringSoon, long AddedThisMonth, long Draft = 0);

/// <summary>What retention needs to know of a document.</summary>
public sealed record DocumentAge(string Id, string? Category, DateTime? CreatedAt, string? Status, int LinkCount, string? CheckedOutBy, string? ReviewPolicyId);

public sealed class PlatformDocumentRepository(IMongoDatabase database)
    : MongoRepository<PlatformDocument>(database.GetCollection<PlatformDocument>(CollectionName)), IMongoIndexConfigurator
{
    public const string CollectionName = "platform_documents";

    private static readonly Collation IgnoreCase = new("en", strength: CollationStrength.Secondary);

    private static FilterDefinitionBuilder<PlatformDocument> F => Builders<PlatformDocument>.Filter;

    public static FilterDefinition<PlatformDocument> Visible(string? clientId)
    {
        var query = F.Eq(x => x.IsDeleted, false);
        return string.IsNullOrWhiteSpace(clientId) ? query : query & F.Eq(x => x.ClientId, clientId);
    }

    public async Task<IReadOnlyList<PlatformDocument>> SearchAsync(DocumentQuery query, CancellationToken cancellationToken = default)
    {
        var filter = Visible(query.ClientId);
        if (query.AccessKeys is { } keys)
        {
            var allowed = F.AnyIn(x => x.AccessKeys, keys);
            var everyone = F.Eq(x => x.Visibility, DocumentVisibility.Everyone);
            filter &= query.IncludeEveryone ? allowed | everyone
                : query.GroupScope is { IsEmpty: false } scope ? allowed | (everyone & scope.ToFilter())
                : allowed;
        }

        if (query.FolderIds is { Count: > 0 } folders) filter &= F.AnyIn(x => x.FolderIds, folders);
        if (!string.IsNullOrWhiteSpace(query.Extension))
        {
            var extension = query.Extension.Trim().ToLowerInvariant();
            filter &= F.Eq(x => x.Extension, extension.StartsWith('.') ? extension : "." + extension);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = MongoText.Containing(query.Search);
            filter &= F.Regex(x => x.Title, pattern) | F.Regex(x => x.Code, pattern) | F.Regex(x => x.FileName, pattern)
                      | F.Regex(x => x.Description, pattern) | F.Regex("tags", pattern) | F.Regex(x => x.IndexText, pattern);
        }

        if (!string.IsNullOrWhiteSpace(query.Category)) filter &= F.Regex(x => x.Category, MongoText.Exactly(query.Category));
        if (!string.IsNullOrWhiteSpace(query.Tag)) filter &= F.Regex("tags", MongoText.Exactly(query.Tag));
        if (!string.IsNullOrWhiteSpace(query.Status)) filter &= F.Regex(x => x.Status, MongoText.Exactly(query.Status));
        if (query.ExpiresBefore is { } before) filter &= F.Ne(x => x.ExpiresOn, null) & F.Lt(x => x.ExpiresOn, before);
        if (query.OwnerKeys is { Count: > 0 } owner) filter &= F.AnyIn(x => x.OwnerKeys, owner);
        if (query.Ids is { } ids) filter &= F.In(x => x.Id, ids.Where(MongoObjectId.IsValid));

        var sort = query.ExpiresBefore is null
            ? Builders<PlatformDocument>.Sort.Descending(x => x.UpdatedAt)
            : Builders<PlatformDocument>.Sort.Ascending(x => x.ExpiresOn);
        return await Find(filter).Sort(sort).Limit(Math.Clamp(query.Limit, 1, 1000)).ToListAsync(cancellationToken);
    }

    public async Task<PlatformDocument?> GetVisibleAsync(string id, string? clientId, CancellationToken cancellationToken = default) =>
        MongoObjectId.IsValid(id) ? await Find(Visible(clientId) & F.Eq(x => x.Id, id)).FirstOrDefaultAsync(cancellationToken) : null;

    /// <summary>Categories in use by the client, for pickers.</summary>
    public async Task<IReadOnlyList<string>> CategoriesAsync(string? clientId, CancellationToken cancellationToken = default)
    {
        var values = await Collection.DistinctAsync(x => x.Category, Visible(clientId) & F.Ne(x => x.Category, null), cancellationToken: cancellationToken);
        return (await values.ToListAsync(cancellationToken)).Where(c => !string.IsNullOrWhiteSpace(c)).Select(c => c!)
            .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Tags in use by the client, for pickers.</summary>
    public async Task<IReadOnlyList<string>> TagsAsync(string? clientId, CancellationToken cancellationToken = default)
    {
        var values = await Collection.DistinctAsync<string>("tags", Visible(clientId), cancellationToken: cancellationToken);
        return (await values.ToListAsync(cancellationToken)).Where(t => !string.IsNullOrWhiteSpace(t))
            .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Documents per folder (the folder itself, not below), not counting deleted ones.</summary>
    public async Task<Dictionary<string, long>> FolderCountsAsync(string? clientId, CancellationToken cancellationToken = default)
    {
        var rows = await Collection.Aggregate().Match(Visible(clientId) & F.Ne(x => x.FolderId, null))
            .Group(x => x.FolderId, g => new { Folder = g.Key, Count = g.LongCount() }).ToListAsync(cancellationToken);
        return rows.Where(r => r.Folder is not null).ToDictionary(r => r.Folder!, r => r.Count);
    }

    public async Task<bool> AnyInFolderAsync(string folderId, CancellationToken cancellationToken = default) =>
        await Find(F.Eq(x => x.IsDeleted, false) & F.AnyEq(x => x.FolderIds, folderId)).AnyAsync(cancellationToken);

    /// <summary>Copies a renamed folder's path onto its documents.</summary>
    public Task SetFolderPathAsync(string folderId, string path, CancellationToken cancellationToken = default) =>
        Collection.UpdateManyAsync(F.Eq(x => x.FolderId, folderId), Builders<PlatformDocument>.Update.Set(x => x.FolderPath, path), cancellationToken: cancellationToken);

    public async Task<DocumentStorageFigures> FiguresAsync(string? clientId, DateTime today, CancellationToken cancellationToken = default)
    {
        var visible = Visible(clientId);
        var total = await Collection.CountDocumentsAsync(visible, cancellationToken: cancellationToken);
        var archived = await Collection.CountDocumentsAsync(visible & F.Eq(x => x.Status, PlatformDocumentStatus.Archived), cancellationToken: cancellationToken);
        var types = await (await Collection.DistinctAsync(x => x.Extension, visible, cancellationToken: cancellationToken)).ToListAsync(cancellationToken);
        var expiring = await Collection.CountDocumentsAsync(visible & F.Eq(x => x.Status, PlatformDocumentStatus.Active) & F.Ne(x => x.ExpiresOn, null)
                                                            & F.Lt(x => x.ExpiresOn, today.AddDays(31)), cancellationToken: cancellationToken);
        var added = await Collection.CountDocumentsAsync(visible & F.Gte(x => x.CreatedAt, new DateTime(today.Year, today.Month, 1, 0, 0, 0, DateTimeKind.Utc)),
            cancellationToken: cancellationToken);
        var draft = await Collection.CountDocumentsAsync(visible & F.Eq(x => x.Status, PlatformDocumentStatus.Draft), cancellationToken: cancellationToken);
        return new DocumentStorageFigures(total, total - archived - draft, archived, types.Count(t => !string.IsNullOrWhiteSpace(t)), expiring, added, draft);
    }

    /// <summary>Documents whose current version is approved (those from before approvals count as approved).</summary>
    public Task<long> ApprovedAsync(string? clientId, CancellationToken cancellationToken = default) =>
        Collection.CountDocumentsAsync(Visible(clientId) & F.In(x => x.ApprovalStatus, [null, DocumentApprovalStatus.Approved]), cancellationToken: cancellationToken);

    /// <summary>These documents, deleted ones too (for the audit trail).</summary>
    public async Task<IReadOnlyList<PlatformDocument>> ByIdsAsync(IEnumerable<string> ids, CancellationToken cancellationToken = default)
    {
        var valid = ids.Where(MongoObjectId.IsValid).Distinct().ToList();
        return valid.Count == 0 ? [] : await Find(F.In(x => x.Id, valid)).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<string>> DeletedIdsAsync(string? clientId, CancellationToken cancellationToken = default)
    {
        var filter = F.Eq(x => x.IsDeleted, true);
        if (!string.IsNullOrWhiteSpace(clientId)) filter &= F.Eq(x => x.ClientId, clientId);
        return await Find(filter).Project(x => x.Id).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<DocumentAge>> AgesAsync(string? clientId, CancellationToken cancellationToken = default) =>
        await Find(Visible(clientId)).Project(x => new DocumentAge(x.Id, x.Category, x.CreatedAt, x.Status, x.LinkCount, x.CheckedOutBy, x.ReviewPolicyId)).ToListAsync(cancellationToken);

    /// <summary>Documents in all, those indexed since <paramref name="since"/>, and when one was last indexed.</summary>
    public async Task<(long Total, long Indexed, DateTime? LastAt)> IndexFiguresAsync(string? clientId, DateTime? since, CancellationToken cancellationToken = default)
    {
        var total = await Collection.CountDocumentsAsync(Visible(clientId), cancellationToken: cancellationToken);
        var done = Visible(clientId) & F.Ne(x => x.IndexedAt, null);
        var last = await Find(done).SortByDescending(x => x.IndexedAt).Project(x => x.IndexedAt).FirstOrDefaultAsync(cancellationToken);
        if (since is { } at) done &= F.Gte(x => x.IndexedAt, at);
        return (total, await Collection.CountDocumentsAsync(done, cancellationToken: cancellationToken), last);
    }

    /// <summary>Works out the indexed values of every document again; gives how many there were.</summary>
    public async Task<long> ReindexAsync(string? clientId, Func<IReadOnlyList<DocumentMetadataValue>, string?> textOf, DateTime now, CancellationToken cancellationToken = default)
    {
        long done = 0;
        using var cursor = await Find(Visible(clientId)).Project(x => new { x.Id, x.Metadata }).ToCursorAsync(cancellationToken);
        while (await cursor.MoveNextAsync(cancellationToken))
        {
            var writes = cursor.Current.Select(d => (WriteModel<PlatformDocument>)new UpdateOneModel<PlatformDocument>(F.Eq(x => x.Id, d.Id),
                Builders<PlatformDocument>.Update.Set(x => x.IndexText, textOf(d.Metadata ?? [])).Set(x => x.IndexedAt, now))).ToList();
            if (writes.Count == 0) continue;
            await Collection.BulkWriteAsync(writes, new BulkWriteOptions { IsOrdered = false }, cancellationToken);
            done += writes.Count;
        }

        return done;
    }

    public async Task<bool> ReplaceIfRevisionAsync(PlatformDocument document, long expectedRevision, CancellationToken cancellationToken = default)
    {
        var filter = F.Eq(x => x.Id, document.Id) & F.Eq(x => x.Revision, expectedRevision);
        var result = Session is { } session
            ? await Collection.ReplaceOneAsync(session, filter, document, cancellationToken: cancellationToken)
            : await Collection.ReplaceOneAsync(filter, document, cancellationToken: cancellationToken);
        return result.MatchedCount == 1;
    }

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            new CreateIndexModel<PlatformDocument>(
                Builders<PlatformDocument>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Code),
                new CreateIndexOptions<PlatformDocument>
                {
                    Name = "ux_platform_document_code", Unique = true, Collation = IgnoreCase,
                    PartialFilterExpression = new BsonDocument("is_deleted", false)
                }),
            new CreateIndexModel<PlatformDocument>(
                Builders<PlatformDocument>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.AccessKeys),
                new CreateIndexOptions { Name = "ix_platform_document_access" }),
            new CreateIndexModel<PlatformDocument>(
                Builders<PlatformDocument>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.ExpiresOn),
                new CreateIndexOptions { Name = "ix_platform_document_expires" }),
            new CreateIndexModel<PlatformDocument>(
                Builders<PlatformDocument>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.FolderIds),
                new CreateIndexOptions { Name = "ix_platform_document_folders" })
        ], cancellationToken);
}
