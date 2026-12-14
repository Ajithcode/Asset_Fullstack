namespace A360.SharedPlatform.Api.DocumentEngine.Shared;

/// <summary>Loads documents with the caller's access, saves them only when unchanged meanwhile, and logs what happened.</summary>
public sealed class DocumentRecords(PlatformDocumentRepository documents, DocumentActivityRepository activity)
{
    public PlatformDocumentRepository Documents => documents;

    /// <summary>The document with the caller's access level (at least <paramref name="needed"/>).</summary>
    public async Task<(PlatformDocument Document, string Level)> GetAsync(string id, PlatformCaller caller, string needed, CancellationToken cancellationToken)
    {
        if (await documents.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } document)
        {
            throw PlatformException.NotFound("Document not found");
        }

        return (document, DocumentAccessPolicy.Require(document, caller, needed));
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

    public Task LogAsync(PlatformDocument document, string action, PlatformCaller caller, CancellationToken cancellationToken, int? version = null, string? detail = null) =>
        activity.CreateAsync(new DocumentActivity
        {
            DocumentId = document.Id, DocumentCode = document.Code, Action = action, Version = version, By = caller.Actor.Name, At = DateTime.UtcNow,
            Detail = detail, ClientId = document.ClientId, TenantId = document.TenantId, CreatedAt = DateTime.UtcNow, CreatedBy = caller.Actor.Name
        }, cancellationToken);
}
