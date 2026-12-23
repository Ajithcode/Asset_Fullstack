using A360.Security;
using Microsoft.AspNetCore.Mvc;

namespace A360.SharedPlatform.Api.DocumentEngine.VersionControl;

public sealed class AddVersionForm
{
    public IFormFile? File { get; set; }
    public string? Comment { get; set; }
    /// <summary>Keep the document checked out after adding the version (default: check it in).</summary>
    public bool? KeepCheckedOut { get; set; }
    /// <summary>Minor (default) or Major.</summary>
    public string? VersionType { get; set; }
}

public sealed record RestoreVersionRequest(string? Comment);

/// <summary>"Create New Version" as JSON (no file: the version shares the latest version's file). Added / Removed / Modified: one item per entry or per line.</summary>
public sealed record CreateVersionRequest(
    string? VersionType, string? ChangeSummary, List<string>? Added, List<string>? Removed, List<string>? Modified, string? Status, bool? SetAsCurrent);

public sealed record ApproveVersionRequest(string? Comment, bool? SetAsCurrent);

public sealed record RejectVersionRequest(string? Reason);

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
        group.MapGet("/versions/next", NextAsync).WithName("PreviewNextDocumentVersion");
        group.MapGet("/versions/{number:int}", VersionAsync).WithName("GetDocumentVersion");
        group.MapPost("/versions/new", CreateAsync).WithName("CreateDocumentVersion").DisableAntiforgery().WithMetadata(new RequestSizeLimitAttribute(maxRequestBytes));
        group.MapPost("/versions/{number:int}/approve",
            (string id, int number, ApproveVersionRequest? request, HttpContext c, DocumentVersionService s, ICurrentUserAccessor u, ICallerAccessProvider a, CancellationToken t) =>
                PlatformAccess.RunAsync(c, u, a, t, async caller =>
                    Answer(await s.ApproveAsync(id, number, request?.Comment, request?.SetAsCurrent == true, caller, t), caller))).WithName("ApproveDocumentVersion");
        group.MapPost("/versions/{number:int}/reject",
            (string id, int number, RejectVersionRequest? request, HttpContext c, DocumentVersionService s, ICurrentUserAccessor u, ICallerAccessProvider a, CancellationToken t) =>
                PlatformAccess.RunAsync(c, u, a, t, async caller => Answer(await s.RejectAsync(id, number, request?.Reason, caller, t), caller))).WithName("RejectDocumentVersion");
        group.MapPost("/versions/{number:int}/set-current",
            (string id, int number, HttpContext c, DocumentVersionService s, ICurrentUserAccessor u, ICallerAccessProvider a, CancellationToken t) =>
                PlatformAccess.RunAsync(c, u, a, t, async caller => Answer(await s.SetCurrentAsync(id, number, caller, t), caller))).WithName("SetCurrentDocumentVersion");
        group.MapPost("/versions/{number:int}/archive",
            (string id, int number, bool? undo, HttpContext c, DocumentVersionService s, ICurrentUserAccessor u, ICallerAccessProvider a, CancellationToken t) =>
                PlatformAccess.RunAsync(c, u, a, t, async caller => Answer(await s.SetArchivedAsync(id, number, undo != true, caller, t), caller))).WithName("ArchiveDocumentVersion");
        group.MapDelete("/versions/{number:int}",
            (string id, int number, HttpContext c, DocumentVersionService s, ICurrentUserAccessor u, ICallerAccessProvider a, CancellationToken t) =>
                PlatformAccess.RunAsync(c, u, a, t, async caller => Results.Ok(DocumentSummary.From(await s.DeleteAsync(id, number, caller, t), caller, DateTime.UtcNow.Date))))
            .WithName("DeleteDocumentVersion");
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
            var (document, version) = await service.AddAsync(id, new AddVersionCommand(content, form.File.FileName, form.Comment, form.KeepCheckedOut == true, form.VersionType),
                caller, cancellationToken);
            return Results.Ok(new { Document = DocumentSummary.From(document, caller, DateTime.UtcNow.Date), Version = version });
        });

    /// <summary>"latest v2.0 → new v2.1": the label a new version of each type would get.</summary>
    private static Task<IResult> NextAsync(
        string id, HttpContext context, DocumentRecords records, DocumentVersionRepository versions, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var (document, _) = await records.GetAsync(id, caller, DocumentAccessLevels.View, cancellationToken);
            var latest = await versions.LatestAsync(document.Id, cancellationToken);
            var label = DocumentVersionService.LabelOf(await versions.LatestAsync(document.Id, cancellationToken, deletedToo: true), document.CurrentVersion);
            var minor = DocumentVersionService.Next(label, DocumentVersionTypes.Minor);
            var major = DocumentVersionService.Next(label, DocumentVersionTypes.Major);
            return Results.Ok(new
            {
                document.FileName,
                Latest = latest?.DisplayLabel ?? $"v{label.Major}.{label.Minor}",
                Current = document.CurrentVersionLabel ?? $"v{document.CurrentVersion}.0",
                Minor = $"v{minor.Major}.{minor.Minor}",
                Major = $"v{major.Major}.{major.Minor}",
                Statuses = new[] { DocumentApprovalStatus.Draft, DocumentApprovalStatus.Pending, DocumentApprovalStatus.Approved }
            });
        });

    private static Task<IResult> VersionAsync(
        string id, int number, HttpContext context, DocumentRecords records, DocumentVersionRepository versions, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var (document, _) = await records.GetAsync(id, caller, DocumentAccessLevels.View, cancellationToken);
            return await versions.GetAsync(document.Id, number, cancellationToken) is { } version
                ? Results.Ok(new { Version = version, IsCurrent = version.Number == document.CurrentVersion })
                : Results.NotFound();
        });

    /// <summary>"Create New Version": multipart (optional File plus the fields) or JSON without a file.</summary>
    private static Task<IResult> CreateAsync(
        string id, HttpContext context, DocumentVersionService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (context.Request.HasFormContentType)
            {
                var form = await context.Request.ReadFormAsync(cancellationToken);
                string? Field(string name) => DocumentText.Clean(form[name].ToString(), 20_000);
                var file = form.Files.FirstOrDefault(f => f.Length > 0);
                await using var content = file?.OpenReadStream();
                return Answer(await service.CreateAsync(id, new CreateVersionCommand(content, file?.FileName, Field("VersionType"), Field("ChangeSummary"),
                    form["Added"].Select(v => v ?? ""), form["Removed"].Select(v => v ?? ""), form["Modified"].Select(v => v ?? ""), Field("Status"),
                    bool.TryParse(Field("SetAsCurrent"), out var current) && current), caller, cancellationToken), caller);
            }

            var request = await context.Request.ReadFromJsonAsync<CreateVersionRequest>(cancellationToken)
                          ?? throw PlatformException.Invalid("Send the version details");
            return Answer(await service.CreateAsync(id, new CreateVersionCommand(null, null, request.VersionType, request.ChangeSummary, request.Added, request.Removed,
                request.Modified, request.Status, request.SetAsCurrent == true), caller, cancellationToken), caller);
        });

    private static IResult Answer((PlatformDocument Document, DocumentVersion Version) result, PlatformCaller caller) =>
        Results.Ok(new { Document = DocumentSummary.From(result.Document, caller, DateTime.UtcNow.Date), result.Version, IsCurrent = result.Version.Number == result.Document.CurrentVersion });

    /// <summary>Version Control cards and the approval queue.</summary>
    public static void MapVersionControlSummaryEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/document-engine/version-control").WithTags("Document Engine · Version Control");
        group.MapGet("/summary", async (HttpContext c, PlatformDocumentRepository documents, DocumentVersionRepository versions, ICurrentUserAccessor u,
            ICallerAccessProvider a, CancellationToken t) =>
            await PlatformAccess.RunAsync(c, u, a, t, async caller =>
            {
                var figures = await documents.FiguresAsync(caller.ClientId, DateTime.UtcNow.Date, t);
                var deleted = await documents.DeletedIdsAsync(caller.ClientId, t);
                var (total, withVersions, pending) = await versions.FiguresAsync(caller.ClientId, t, deleted);
                return Results.Ok(new
                {
                    TotalDocuments = figures.Total, DocumentsWithVersions = withVersions, TotalVersions = total, PendingApproval = pending,
                    LatestUpdate = (await versions.NewestAsync(caller.ClientId, deleted, t))?.UploadedAt,
                    // Documents whose current version is approved.
                    CompliancePercent = figures.Total == 0 ? (double?)null : Math.Round(await documents.ApprovedAsync(caller.ClientId, t) * 100d / figures.Total, 1)
                });
            }, A360Actions.View)).WithName("GetVersionControlSummary");
        group.MapGet("/pending", async (int? limit, HttpContext c, DocumentRecords records, DocumentVersionRepository versions, ICurrentUserAccessor u,
            ICallerAccessProvider a, CancellationToken t) =>
            await PlatformAccess.RunAsync(c, u, a, t, async caller =>
            {
                var pending = await versions.PendingAsync(caller.ClientId, limit ?? 200, t);
                var ids = pending.Select(v => v.DocumentId).Distinct().ToList();
                var visible = ids.Count == 0 ? [] : (await records.Documents.SearchAsync(await records.QueryAsync(caller, t) with { Ids = ids, Limit = 1000 }, t)).ToDictionary(d => d.Id);
                return Results.Ok(pending.Where(v => visible.ContainsKey(v.DocumentId)).Select(v => new
                {
                    DocumentId = v.DocumentId, visible[v.DocumentId].Code, visible[v.DocumentId].Title, Version = v
                }));
            })).WithName("GetPendingDocumentVersions");
    }
}
