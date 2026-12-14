using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;
using Microsoft.AspNetCore.Mvc;

namespace A360.SharedPlatform.Api.DocumentEngine.DocumentStorage;

/// <summary>The upload form: the file, its details, and optionally the record to attach it to.</summary>
public sealed class UploadDocumentForm
{
    public IFormFile? File { get; set; }
    public string? Title { get; set; }
    public string? Description { get; set; }
    public string? Category { get; set; }
    /// <summary>Comma separated.</summary>
    public string? Tags { get; set; }
    public DateTime? ExpiresOn { get; set; }
    public string? Visibility { get; set; }
    public string? Module { get; set; }
    public string? RecordType { get; set; }
    public string? RecordId { get; set; }
    public string? Reference { get; set; }
    public string? RecordTitle { get; set; }
    public string? Purpose { get; set; }
    /// <summary>Only for services uploading for a client.</summary>
    public string? ClientId { get; set; }
}

public sealed record UpdateDocumentRequest(string? Title, string? Description, string? Category, List<string>? Tags, DateTime? ExpiresOn, bool? ClearExpiry);

/// <summary>
/// Document Storage: upload (with details, and optionally straight onto a record), search, details, download (only for
/// people allowed to see the document; every download is noted), archive and delete.
/// </summary>
public static class DocumentStorageEndpoints
{
    private const string Entity = "Document";

    public static void MapDocumentStorageEndpoints(this IEndpointRouteBuilder routes, long maxRequestBytes)
    {
        var group = routes.MapGroup("/api/document-engine/documents").WithTags("Document Engine · Document Storage");
        group.MapGet("", SearchAsync).WithName("GetDocuments");
        group.MapGet("/options", OptionsAsync).WithName("GetDocumentOptions");
        group.MapGet("/{id}", GetAsync).WithName("GetDocument");
        group.MapGet("/{id}/download", DownloadAsync).WithName("DownloadDocument");
        group.MapPost("", UploadAsync).WithName("UploadDocument").DisableAntiforgery().WithMetadata(new RequestSizeLimitAttribute(maxRequestBytes));
        group.MapPut("/{id}", UpdateAsync).WithName("UpdateDocument");
        group.MapPost("/{id}/archive", (string id, HttpContext c, DocumentStorageService s, ICurrentUserAccessor u, ICallerAccessProvider a, CancellationToken t) =>
            PlatformAccess.RunAsync(c, u, a, t, async caller => Results.Ok(await s.SetArchivedAsync(id, true, caller, t)))).WithName("ArchiveDocument");
        group.MapPost("/{id}/reactivate", (string id, HttpContext c, DocumentStorageService s, ICurrentUserAccessor u, ICallerAccessProvider a, CancellationToken t) =>
            PlatformAccess.RunAsync(c, u, a, t, async caller => Results.Ok(await s.SetArchivedAsync(id, false, caller, t)))).WithName("ReactivateDocument");
        group.MapDelete("/{id}", DeleteAsync).WithName("DeleteDocument");
    }

    /// <summary>The documents the caller may see. expiringWithinDays lists those expiring by then (expired ones too).</summary>
    private static Task<IResult> SearchAsync(
        string? search, string? category, string? tag, string? status, int? expiringWithinDays, bool? mine, int? limit, HttpContext context,
        PlatformDocumentRepository documents, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var today = DateTime.UtcNow.Date;
            var query = DocumentAccessPolicy.Query(caller) with
            {
                Search = search, Category = category, Tag = tag, Status = status ?? PlatformDocumentStatus.Active,
                ExpiresBefore = expiringWithinDays is { } days ? today.AddDays(Math.Clamp(days, 0, 3650) + 1) : null,
                OwnerKeys = mine == true ? DocumentAccessPolicy.UserKeys(caller.Actor.Keys) : null,
                Limit = limit ?? 200
            };
            var found = await documents.SearchAsync(query, cancellationToken);
            return Results.Ok(found.Select(d => DocumentSummary.From(d, caller, today)));
        });

    private static Task<IResult> OptionsAsync(
        HttpContext context, PlatformDocumentRepository documents, DocumentEngineSettings settings, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller => Results.Ok(new
        {
            Categories = (await documents.CategoriesAsync(caller.ClientId, cancellationToken)).Union(["Manual", "Certificate", "Drawing", "Warranty", "Invoice", "Report", "Photo", "Contract"], StringComparer.OrdinalIgnoreCase),
            Statuses = PlatformDocumentStatus.All,
            Visibilities = DocumentVisibility.All,
            Levels = DocumentAccessLevels.Grantable,
            GrantTypes = DocumentGrantTypes.All,
            settings.AllowedExtensions,
            settings.MaxFileSizeMb,
            CanUpload = caller.Allows(A360Actions.Create)
        }));

    /// <summary>Details with versions, links and access as the caller may see them.</summary>
    private static Task<IResult> GetAsync(
        string id, HttpContext context, DocumentRecords records, DocumentVersionRepository versions, DocumentLinkRepository links,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var (document, level) = await records.GetAsync(id, caller, DocumentAccessLevels.View, cancellationToken);
            return Results.Ok(new
            {
                Summary = DocumentSummary.From(document, caller, DateTime.UtcNow.Date),
                document.Description,
                document.CheckedOutAt,
                CheckedOutByMe = document.CheckedOutKeys.Intersect(caller.Actor.AssigneeKeys, StringComparer.OrdinalIgnoreCase).Any(),
                Grants = level == DocumentAccessLevels.Manage ? document.Grants : null,
                Versions = await versions.ForDocumentAsync(document.Id, cancellationToken),
                Links = await links.ForDocumentAsync(document.Id, cancellationToken),
                document.CreatedAt,
                document.CreatedBy,
                document.UpdatedBy
            });
        });

    /// <summary>The file (current version, or ?version=n). ?inline=true shows PDFs, pictures and text in the browser.</summary>
    public static Task<IResult> DownloadAsync(
        string id, int? version, bool? inline, HttpContext context, DocumentStorageService storage, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var download = await storage.OpenAsync(id, version, caller, cancellationToken);
            var name = download.Version.FileName;
            context.Response.Headers["X-Content-Type-Options"] = "nosniff";
            context.Response.Headers["Cache-Control"] = "private, no-store";
            if (inline == true && DocumentText.ShowsInline(DocumentText.Extension(name)))
            {
                context.Response.Headers.ContentDisposition = new System.Net.Mime.ContentDisposition { Inline = true, FileName = name }.ToString();
                return Results.File(download.Content, download.Version.ContentType, enableRangeProcessing: true);
            }

            return Results.File(download.Content, download.Version.ContentType, name, enableRangeProcessing: true);
        });

    private static Task<IResult> UploadAsync(
        [FromForm] UploadDocumentForm form, HttpContext context, DocumentStorageService storage, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (form.File is null || form.File.Length == 0)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["File"] = ["Choose a file"] });
            }

            var link = form.Module is null && form.RecordType is null && form.RecordId is null
                ? null
                : new RecordRef(form.Module, form.RecordType, form.RecordId, form.Reference, form.RecordTitle, form.Purpose);
            await using var content = form.File.OpenReadStream();
            var uploaded = await storage.UploadAsync(new UploadDocumentCommand(content, form.File.FileName, form.Title, form.Description, form.Category,
                form.Tags is null ? null : [form.Tags], form.ExpiresOn, form.Visibility, link, form.ClientId), caller, cancellationToken);
            await eventLogger.LogAsync(Entity, uploaded.Document.Id, $"{uploaded.Document.Code} {uploaded.Document.Title}", EventAction.Created, cancellationToken);
            return Results.Created($"/api/document-engine/documents/{uploaded.Document.Id}",
                new { Document = DocumentSummary.From(uploaded.Document, caller, DateTime.UtcNow.Date), uploaded.Version, uploaded.Link });
        });

    private static Task<IResult> UpdateAsync(
        string id, UpdateDocumentRequest request, HttpContext context, DocumentStorageService storage, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var document = await storage.UpdateAsync(id, new UpdateDocumentCommand(request.Title, request.Description, request.Category, request.Tags,
                request.ExpiresOn, request.ClearExpiry == true), caller, cancellationToken);
            await eventLogger.LogAsync(Entity, document.Id, $"{document.Code} {document.Title}", EventAction.Updated, cancellationToken);
            return Results.Ok(DocumentSummary.From(document, caller, DateTime.UtcNow.Date));
        });

    private static Task<IResult> DeleteAsync(
        string id, bool? unlink, HttpContext context, DocumentStorageService storage, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            await storage.DeleteAsync(id, unlink == true, caller, cancellationToken);
            await eventLogger.LogAsync(Entity, id, id, EventAction.Deleted, cancellationToken);
            return Results.NoContent();
        });
}
