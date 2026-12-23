namespace A360.SharedPlatform.Api.DocumentEngine.Shared;

/// <summary>Loads documents with the caller's access, saves them only when unchanged meanwhile, and logs what happened.</summary>
public sealed class DocumentRecords(PlatformDocumentRepository documents, DocumentActivityRepository activity, DocumentGroupAccess? groups = null)
{
    public PlatformDocumentRepository Documents => documents;

    public DocumentGroupAccess? Groups => groups;

    /// <summary>The document with the caller's access level (at least <paramref name="needed"/>); user groups and policies count.</summary>
    public async Task<(PlatformDocument Document, string Level)> GetAsync(string id, PlatformCaller caller, string needed, CancellationToken cancellationToken)
    {
        if (await documents.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } document)
        {
            throw PlatformException.NotFound("Document not found");
        }

        return (document, DocumentAccessPolicy.Require(document, needed, await LevelAsync(document, caller, cancellationToken)));
    }

    /// <summary>The caller's level on the document: module permissions, owner and grants, and their user groups / policies.</summary>
    public async Task<string> LevelAsync(PlatformDocument document, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var level = DocumentAccessPolicy.LevelOf(document, caller);
        return groups is null || level == DocumentAccessLevels.Manage
            ? level
            : DocumentAccessLevels.Max(level, DocumentGroupAccess.LevelOf(document, await groups.GrantsAsync(caller, cancellationToken)));
    }

    /// <summary>The documents the caller may list, user groups and policies included.</summary>
    public async Task<DocumentQuery> QueryAsync(PlatformCaller caller, CancellationToken cancellationToken)
    {
        var query = DocumentAccessPolicy.Query(caller);
        return groups is null || query.AccessKeys is null || query.IncludeEveryone
            ? query
            : query with { GroupScope = DocumentGroupAccess.ScopeOf(await groups.GrantsAsync(caller, cancellationToken)) };
    }

    /// <summary>Levels for a list of documents (one look-up of the caller's groups).</summary>
    public async Task<Func<PlatformDocument, string>> LevelsAsync(PlatformCaller caller, CancellationToken cancellationToken)
    {
        var grants = groups is null ? [] : await groups.GrantsAsync(caller, cancellationToken);
        return document => DocumentAccessLevels.Max(DocumentAccessPolicy.LevelOf(document, caller), DocumentGroupAccess.LevelOf(document, grants));
    }

    /// <summary>A document that can be changed (not archived).</summary>
    public static void RequireActive(PlatformDocument document)
    {
        if (document.Status == PlatformDocumentStatus.Archived)
        {
            throw PlatformException.Conflict($"{document.Code} is archived; reactivate it to change it");
        }
    }

    /// <summary>Saves the document if nobody changed it since it was read (the revision moves on).</summary>
    public async Task SaveAsync(PlatformDocument document, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var expected = document.Revision;
        document.Revision = expected + 1;
        document.UpdatedAt = DateTime.UtcNow;
        document.UpdatedBy = caller.Actor.Name;
        if (!await documents.ReplaceIfRevisionAsync(document, expected, cancellationToken))
        {
            document.Revision = expected;
            throw PlatformException.Conflict($"{document.Code} was changed by someone else meanwhile; reload it and try again");
        }
    }

    public Task LogAsync(PlatformDocument document, string action, PlatformCaller caller, CancellationToken cancellationToken, int? version = null, string? detail = null, string? record = null) =>
        activity.CreateAsync(new DocumentActivity
        {
            DocumentId = document.Id, DocumentCode = document.Code, Action = action, Version = version, By = caller.Actor.Name, At = DateTime.UtcNow,
            Detail = detail, Subject = document.FileName, Record = record, ClientId = document.ClientId, TenantId = document.TenantId, CreatedAt = DateTime.UtcNow, CreatedBy = caller.Actor.Name
        }, cancellationToken);

    /// <summary>Notes a change of the engine itself (a group, policy, field, the settings) in the audit trail.</summary>
    public Task LogEngineAsync(string action, string subject, string? detail, PlatformCaller caller, CancellationToken cancellationToken) =>
        activity.CreateAsync(new DocumentActivity
        {
            DocumentId = "", DocumentCode = "", Subject = subject, Action = action, Detail = detail, By = caller.Actor.Name, At = DateTime.UtcNow,
            ClientId = caller.ClientId, TenantId = caller.TenantId, CreatedAt = DateTime.UtcNow, CreatedBy = caller.Actor.Name
        }, cancellationToken);
}
