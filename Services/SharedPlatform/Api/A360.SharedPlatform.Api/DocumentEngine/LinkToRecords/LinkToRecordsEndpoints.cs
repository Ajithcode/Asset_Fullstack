using A360.Security;
using A360.Domain.Entities;
using A360.Repository.Activity;

namespace A360.SharedPlatform.Api.DocumentEngine.LinkToRecords;

public sealed record LinkDocumentRequest(string? DocumentId, string? Module, string? RecordType, string? RecordId, string? Reference, string? Title, string? Purpose);

/// <summary>
/// Link to Records: a record's documents (GET ?module=&amp;recordType=&amp;recordId=), attaching an existing document to a
/// record, and removing a link. To upload and attach in one step, POST /api/document-engine/documents with the record.
/// </summary>
public static class LinkToRecordsEndpoints
{
    private const string Entity = "DocumentLink";

    public static void MapLinkToRecordsEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/document-engine/links").WithTags("Document Engine · Link to Records");
        group.MapGet("", (string? module, string? recordType, string? recordId, HttpContext c, DocumentLinkService s, ICurrentUserAccessor u, ICallerAccessProvider a, CancellationToken t) =>
            PlatformAccess.RunAsync(c, u, a, t, async caller => Results.Ok(await s.ForRecordAsync(module, recordType, recordId, caller, t)))).WithName("GetRecordDocuments");
        group.MapGet("/document/{id}", (string id, HttpContext c, DocumentLinkService s, ICurrentUserAccessor u, ICallerAccessProvider a, CancellationToken t) =>
            PlatformAccess.RunAsync(c, u, a, t, async caller => Results.Ok(await s.ForDocumentAsync(id, caller, t)))).WithName("GetDocumentLinks");
        group.MapPost("", (LinkDocumentRequest request, HttpContext c, DocumentLinkService s, ICurrentUserAccessor u, ICallerAccessProvider a, IEventLogger log, CancellationToken t) =>
            PlatformAccess.RunAsync(c, u, a, t, async caller =>
            {
                if (string.IsNullOrWhiteSpace(request.DocumentId))
                {
                    return Results.ValidationProblem(new Dictionary<string, string[]> { ["DocumentId"] = ["Choose the document"] });
                }

                var link = await s.LinkAsync(request.DocumentId, new RecordRef(request.Module, request.RecordType, request.RecordId, request.Reference, request.Title, request.Purpose), caller, t);
                await log.LogAsync(Entity, link.Id, $"{link.DocumentCode} → {link.Module} · {link.RecordType} {link.Reference ?? link.RecordId}", EventAction.Created, t);
                return Results.Ok(link);
            })).WithName("LinkDocument");
        group.MapDelete("/{linkId}", (string linkId, HttpContext c, DocumentLinkService s, ICurrentUserAccessor u, ICallerAccessProvider a, IEventLogger log, CancellationToken t) =>
            PlatformAccess.RunAsync(c, u, a, t, async caller =>
            {
                await s.UnlinkAsync(linkId, caller, t);
                await log.LogAsync(Entity, linkId, linkId, EventAction.Deleted, t);
                return Results.NoContent();
            })).WithName("UnlinkDocument");
    }
}
