using A360.Security;
using Microsoft.AspNetCore.Mvc;

namespace A360.SharedPlatform.Api.DocumentEngine.VersionControl;

public sealed class AddVersionForm
{
    public IFormFile? File { get; set; }
    public string? Comment { get; set; }
    /// <summary>Keep the document checked out after adding the version (default: check it in).</summary>
    public bool? KeepCheckedOut { get; set; }
}

public sealed record RestoreVersionRequest(string? Comment);

/// <summary>Version Control: the versions of a document, adding and restoring versions, check-out and check-in.</summary>
public static class VersionControlEndpoints
{
    public static void MapVersionControlEndpoints(this IEndpointRouteBuilder routes, long maxRequestBytes)
    {
        var group = routes.MapGroup("/api/document-engine/documents/{id}").WithTags("Document Engine · Version Control");
        group.MapGet("/versions", (string id, HttpContext c, DocumentVersionService s, ICurrentUserAccessor u, ICallerAccessProvider a, CancellationToken t) =>
            PlatformAccess.RunAsync(c, u, a, t, async caller => Results.Ok(await s.ListAsync(id, caller, t)))).WithName("GetDocumentVersions");
        group.MapPost("/versions", AddAsync).WithName("AddDocumentVersion").DisableAntiforgery().WithMetadata(new RequestSizeLimitAttribute(maxRequestBytes));
        group.MapGet("/versions/{number:int}/download",
            (string id, int number, bool? inline, HttpContext c, DocumentStorageService s, ICurrentUserAccessor u, ICallerAccessProvider a, CancellationToken t) =>
                DocumentStorageEndpoints.DownloadAsync(id, number, inline, c, s, u, a, t)).WithName("DownloadDocumentVersion");
        group.MapPost("/versions/{number:int}/restore",
            (string id, int number, RestoreVersionRequest? request, HttpContext c, DocumentVersionService s, ICurrentUserAccessor u, ICallerAccessProvider a, CancellationToken t) =>
                PlatformAccess.RunAsync(c, u, a, t, async caller =>
                {
                    var (document, version) = await s.RestoreAsync(id, number, request?.Comment, caller, t);
                    return Results.Ok(new { Document = DocumentSummary.From(document, caller, DateTime.UtcNow.Date), Version = version });
                })).WithName("RestoreDocumentVersion");
        group.MapPost("/check-out", (string id, HttpContext c, DocumentVersionService s, ICurrentUserAccessor u, ICallerAccessProvider a, CancellationToken t) =>
            PlatformAccess.RunAsync(c, u, a, t, async caller => Results.Ok(DocumentSummary.From(await s.CheckOutAsync(id, caller, t), caller, DateTime.UtcNow.Date))))
            .WithName("CheckOutDocument");
        group.MapDelete("/check-out", (string id, HttpContext c, DocumentVersionService s, ICurrentUserAccessor u, ICallerAccessProvider a, CancellationToken t) =>
            PlatformAccess.RunAsync(c, u, a, t, async caller => Results.Ok(DocumentSummary.From(await s.CancelCheckOutAsync(id, caller, t), caller, DateTime.UtcNow.Date))))
            .WithName("CancelDocumentCheckOut");
    }

    /// <summary>Adds a new version (multipart: file, comment, keepCheckedOut); adding it checks the document in.</summary>
    private static Task<IResult> AddAsync(
        string id, [FromForm] AddVersionForm form, HttpContext context, DocumentVersionService service, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (form.File is null || form.File.Length == 0)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["File"] = ["Choose a file"] });
            }

            await using var content = form.File.OpenReadStream();
            var (document, version) = await service.AddAsync(id, new AddVersionCommand(content, form.File.FileName, form.Comment, form.KeepCheckedOut == true),
                caller, cancellationToken);
            return Results.Ok(new { Document = DocumentSummary.From(document, caller, DateTime.UtcNow.Date), Version = version });
        });
}
