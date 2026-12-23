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
    public string? FolderId { get; set; }
    /// <summary>Same as Category.</summary>
    public string? DocumentType { get; set; }
    public string? Department { get; set; }
    public int? Pages { get; set; }
    public DateTime? EffectiveDate { get; set; }
    public DateTime? NextReviewDate { get; set; }
    /// <summary>Active (default), Draft or Archived.</summary>
    public string? Status { get; set; }
    public string? LinkedFrom { get; set; }
}

/// <summary>Changes details; FolderId moves the document; DocumentType is the same as Category. Null keeps a value.</summary>
public sealed record UpdateDocumentRequest(
    string? Title, string? Description, string? Category, List<string>? Tags, DateTime? ExpiresOn, bool? ClearExpiry, string? FolderId = null,
    string? DocumentType = null, string? Department = null, int? Pages = null, DateTime? EffectiveDate = null, DateTime? NextReviewDate = null,
    Dictionary<string, string?>? Metadata = null);

public sealed record MoveDocumentRequest(string? FolderId);

public sealed record ZipDocumentsRequest(List<string>? Ids);

/// <summary>
/// Document Storage: upload (with details, and optionally straight onto a record), search, details, download (only for
/// people allowed to see the document; every download is noted), archive and delete.
/// </summary>
public static class DocumentStorageEndpoints
{
    private const string Entity = "Document";

    public const int MaxZipDocuments = 100;
    private const long MaxZipBytes = 1024L * 1024 * 1024;

    public static void MapDocumentStorageEndpoints(this IEndpointRouteBuilder routes, long maxRequestBytes)
    {
        var group = routes.MapGroup("/api/document-engine/documents").WithTags("Document Engine · Document Storage");
        group.MapGet("", SearchAsync).WithName("GetDocuments");
        group.MapGet("/summary", SummaryAsync).WithName("GetDocumentStorageSummary");
        group.MapGet("/options", OptionsAsync).WithName("GetDocumentOptions");
        group.MapPost("/upload", UploadManyAsync).WithName("UploadDocuments").DisableAntiforgery()
            .WithMetadata(new RequestSizeLimitAttribute(routes.ServiceProvider.GetRequiredService<DocumentEngineSettings>().UploadRequestBytes));
        group.MapPost("/zip", ZipAsync).WithName("DownloadDocumentsAsZip");
        group.MapPost("/{id}/move", MoveAsync).WithName("MoveDocument");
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
    /// <param name="folderId">Documents of a folder, and of the folders below it unless includeSubfolders=false.</param>
    /// <param name="fileType">PDF, DOCX …</param>
    /// <param name="documentType">Same as category.</param>
    private static Task<IResult> SearchAsync(
        string? search, string? category, string? documentType, string? tag, string? status, int? expiringWithinDays, bool? mine, int? limit, string? folderId,
        bool? includeSubfolders, string? fileType, HttpContext context, DocumentRecords records, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var today = DateTime.UtcNow.Date;
            var folder = DocumentText.Clean(folderId, 100);
            var query = await records.QueryAsync(caller, cancellationToken) with
            {
                Search = search, Category = category ?? documentType, Tag = tag,
                Status = status is null ? PlatformDocumentStatus.Active : status.Equals("All", StringComparison.OrdinalIgnoreCase) ? null : status,
                ExpiresBefore = expiringWithinDays is { } days ? today.AddDays(Math.Clamp(days, 0, 3650) + 1) : null,
                OwnerKeys = mine == true ? DocumentAccessPolicy.UserKeys(caller.Actor.Keys) : null,
                Limit = limit ?? 200,
                FolderIds = folder is null ? null : [folder],
                Extension = fileType
            };
            var found = await records.Documents.SearchAsync(query, cancellationToken);
            var level = await records.LevelsAsync(caller, cancellationToken);
            return Results.Ok(found.Where(d => folder is null || includeSubfolders != false || d.FolderId == folder)
                .Select(d => DocumentSummary.From(d, caller, today, level(d))));
        });

    /// <summary>The cards: Total Documents, Storage Used (of the quota), File Types, and more.</summary>
    private static Task<IResult> SummaryAsync(
        HttpContext context, PlatformDocumentRepository documents, DocumentVersionRepository versions, DocumentRetentionRepository retention, DocumentFileStore files,
        DocumentFolderRepository folders, DocumentEngineSettings settings, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var figures = await documents.FiguresAsync(caller.ClientId, DateTime.UtcNow.Date, cancellationToken);
            var used = await files.UsedBytesAsync(caller.ClientId, cancellationToken);
            var quota = Math.Max(1, settings.StorageQuotaGb) * 1024L * 1024L * 1024L;
            return Results.Ok(new
            {
                TotalDocuments = figures.Total,
                ActiveDocuments = figures.Active,
                ArchivedDocuments = figures.Archived,
                DraftDocuments = figures.Draft,
                TotalVersions = (await versions.FiguresAsync(caller.ClientId, cancellationToken, await documents.DeletedIdsAsync(caller.ClientId, cancellationToken))).Versions,
                ActivePolicies = (await retention.ListAsync(caller.ClientId, cancellationToken)).Count(p => p.Status == DocumentRetentionStatus.Active),
                StorageUsedBytes = used,
                StorageQuotaBytes = quota,
                StorageUsed = DocumentText.Size(used),
                StorageQuota = DocumentText.Size(quota),
                StorageUsedPercent = Math.Round(used * 100d / quota, 1),
                FileTypes = figures.FileTypes,
                ExpiringIn30Days = figures.ExpiringSoon,
                AddedThisMonth = figures.AddedThisMonth,
                Folders = (await folders.ListAsync(caller.ClientId, cancellationToken)).Count
            });
        }, A360Actions.View);

    private static Task<IResult> OptionsAsync(
        HttpContext context, PlatformDocumentRepository documents, DocumentEngineSettings settings, DocumentGovernanceService governance, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller => Results.Ok(new
        {
            Categories = (await documents.CategoriesAsync(caller.ClientId, cancellationToken)).Union(settings.DocumentTypes, StringComparer.OrdinalIgnoreCase),
            DocumentTypes = settings.DocumentTypes.Union(await documents.CategoriesAsync(caller.ClientId, cancellationToken), StringComparer.OrdinalIgnoreCase),
            settings.MaxFilesPerUpload,
            VersionTypes = DocumentVersionTypes.All,
            ApprovalStatuses = DocumentApprovalStatus.All,
            Statuses = PlatformDocumentStatus.All,
            Visibilities = DocumentVisibility.All,
            Levels = DocumentAccessLevels.Grantable,
            GrantTypes = DocumentGrantTypes.All,
            AllowedExtensions = (await governance.SettingsAsync(caller.ClientId, cancellationToken)).Extensions,
            (await governance.SettingsAsync(caller.ClientId, cancellationToken)).MaxFileSizeMb,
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
                Summary = DocumentSummary.From(document, caller, DateTime.UtcNow.Date, level),
                // "Document Details" of Version Control.
                Details = new
                {
                    DocumentId = document.Code,
                    document.Title,
                    document.FileName,
                    FileType = DocumentText.FileType(document.Extension),
                    Size = DocumentText.Size(document.Size),
                    document.Pages,
                    document.FolderPath,
                    DocumentType = document.Category,
                    Owner = document.Department ?? document.Owner,
                    ManagedBy = document.Owner,
                    CurrentVersion = document.CurrentVersionLabel ?? $"v{document.CurrentVersion}.0",
                    IsLatest = Math.Max(document.LatestVersion, document.CurrentVersion) == document.CurrentVersion,
                    LatestVersion = document.LatestVersionLabel ?? document.CurrentVersionLabel ?? $"v{document.CurrentVersion}.0",
                    document.EffectiveDate,
                    document.NextReviewDate,
                    ApprovalStatus = document.ApprovalStatus ?? DocumentApprovalStatus.Approved,
                    Status = document.Status ?? PlatformDocumentStatus.Active
                },
                document.Description,
                document.Metadata,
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
            var download = await storage.OpenAsync(id, version, caller, cancellationToken, inline == true);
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
            if (link is not null) link = link with { LinkedFrom = form.LinkedFrom };
            await using var content = form.File.OpenReadStream();
            var uploaded = await storage.UploadAsync(new UploadDocumentCommand(content, form.File.FileName, form.Title, form.Description, form.Category ?? form.DocumentType,
                form.Tags is null ? null : [form.Tags], form.ExpiresOn, form.Visibility, link, form.ClientId,
                new DocumentExtras(form.FolderId, form.Department, form.Pages, form.EffectiveDate, form.NextReviewDate, form.Status)), caller, cancellationToken);
            await eventLogger.LogAsync(Entity, uploaded.Document.Id, $"{uploaded.Document.Code} {uploaded.Document.Title}", EventAction.Created, cancellationToken);
            return Results.Created($"/api/document-engine/documents/{uploaded.Document.Id}",
                new { Document = DocumentSummary.From(uploaded.Document, caller, DateTime.UtcNow.Date), uploaded.Version, uploaded.Link });
        });

    private static Task<IResult> UpdateAsync(
        string id, UpdateDocumentRequest request, HttpContext context, DocumentStorageService storage, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var document = await storage.UpdateAsync(id, new UpdateDocumentCommand(request.Title, request.Description, request.Category ?? request.DocumentType, request.Tags,
                request.ExpiresOn, request.ClearExpiry == true, request.FolderId, request.Department, request.Pages, request.EffectiveDate, request.NextReviewDate, request.Metadata),
                caller, cancellationToken);
            await eventLogger.LogAsync(Entity, document.Id, $"{document.Code} {document.Title}", EventAction.Updated, cancellationToken);
            return Results.Ok(DocumentSummary.From(document, caller, DateTime.UtcNow.Date));
        });

    /// <summary>
    /// The "Upload Document" form: several files (Files, or File) into a folder (required), with tags, status and the same
    /// details for all of them. Each file becomes its own document; files that fail are listed with the reason.
    /// </summary>
    private static Task<IResult> UploadManyAsync(
        HttpContext context, DocumentStorageService storage, DocumentEngineSettings settings, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (!context.Request.HasFormContentType)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["Files"] = ["Send the files as multipart/form-data"] });
            }

            var form = await context.Request.ReadFormAsync(cancellationToken);
            string? Field(string name) => DocumentText.Clean(form[name].ToString(), 2000);
            var files = form.Files.Where(f => f.Length > 0).ToList();
            var errors = new Dictionary<string, string[]>();
            if (files.Count == 0) errors["Files"] = ["Choose at least one file"];
            else if (files.Count > settings.MaxFilesPerUpload) errors["Files"] = [$"At most {settings.MaxFilesPerUpload} files at a time"];
            if (Field("FolderId") is null) errors["FolderId"] = ["Choose the folder"];
            if (errors.Count > 0)
            {
                return Results.ValidationProblem(errors);
            }

            var extras = new DocumentExtras(Field("FolderId"), Field("Department"), int.TryParse(Field("Pages"), out var pages) ? pages : null,
                DateTime.TryParse(Field("EffectiveDate"), out var effective) ? effective : null, DateTime.TryParse(Field("NextReviewDate"), out var review) ? review : null,
                Field("Status"), form.Keys.Where(k => k.StartsWith("Metadata.", StringComparison.OrdinalIgnoreCase)).ToDictionary(k => k[9..], k => (string?)form[k].ToString()));
            var uploaded = new List<DocumentSummary>();
            var failed = new List<object>();
            foreach (var file in files)
            {
                try
                {
                    await using var content = file.OpenReadStream();
                    var result = await storage.UploadAsync(new UploadDocumentCommand(content, file.FileName, files.Count == 1 ? Field("Title") : null, Field("Description"),
                        Field("DocumentType") ?? Field("Category"), Field("Tags") is { } tags ? [tags] : null,
                        DateTime.TryParse(Field("ExpiresOn"), out var expires) ? expires : null, Field("Visibility"), null, Field("ClientId"), extras), caller, cancellationToken);
                    await eventLogger.LogAsync(Entity, result.Document.Id, $"{result.Document.Code} {result.Document.Title}", EventAction.Created, cancellationToken);
                    uploaded.Add(DocumentSummary.From(result.Document, caller, DateTime.UtcNow.Date));
                }
                catch (PlatformException refusal) when (refusal.StatusCode is StatusCodes.Status400BadRequest or StatusCodes.Status409Conflict)
                {
                    failed.Add(new { file.FileName, Error = refusal.Message });
                }
            }

            var body = new { Uploaded = uploaded, Failed = failed };
            return uploaded.Count > 0 ? Results.Json(body, statusCode: StatusCodes.Status201Created) : Results.BadRequest(body);
        });

    /// <summary>Several documents (their current versions) in one ZIP; every one counts as downloaded.</summary>
    internal static Task<IResult> ZipAsync(
        ZipDocumentsRequest request, HttpContext context, DocumentStorageService storage, DocumentRecords records, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var ids = (request.Ids ?? []).Where(i => !string.IsNullOrWhiteSpace(i)).Distinct().ToList();
            if (ids.Count is 0 or > MaxZipDocuments) throw PlatformException.Invalid($"Choose 1 to {MaxZipDocuments} documents");
            long bytes = 0;
            foreach (var id in ids) bytes += (await records.GetAsync(id, caller, DocumentAccessLevels.View, cancellationToken)).Document.Size;
            if (bytes > MaxZipBytes) throw PlatformException.Invalid($"The documents are {DocumentText.Size(bytes)} together; at most {DocumentText.Size(MaxZipBytes)} go into one ZIP");

            // Built in a temporary file that is removed when the answer was sent.
            var file = new FileStream(Path.Combine(Path.GetTempPath(), $"a360-{Guid.NewGuid():N}.zip"), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920,
                FileOptions.DeleteOnClose | FileOptions.Asynchronous);
            try
            {
                using (var zip = new System.IO.Compression.ZipArchive(file, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
                {
                    var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var id in ids)
                    {
                        var download = await storage.OpenAsync(id, null, caller, cancellationToken);
                        await using var content = download.Content;
                        var name = download.Version.FileName;
                        for (var n = 2; !names.Add(name); n++) name = $"{Path.GetFileNameWithoutExtension(download.Version.FileName)} ({n}){Path.GetExtension(download.Version.FileName)}";
                        await using var entry = zip.CreateEntry(name, System.IO.Compression.CompressionLevel.Fastest).Open();
                        await content.CopyToAsync(entry, cancellationToken);
                    }
                }

                file.Position = 0;
                context.Response.Headers.CacheControl = "private, no-store";
                return Results.File(file, "application/zip", $"documents-{DateTime.UtcNow:yyyy-MM-dd}.zip");
            }
            catch
            {
                await file.DisposeAsync();
                throw;
            }
        });

    private static Task<IResult> MoveAsync(
        string id, MoveDocumentRequest request, HttpContext context, DocumentStorageService storage, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (DocumentText.Clean(request.FolderId, 100) is null)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["FolderId"] = ["Choose the folder"] });
            }

            var document = await storage.UpdateAsync(id, new UpdateDocumentCommand(null, null, null, null, null, false, request.FolderId), caller, cancellationToken);
            await eventLogger.LogAsync(Entity, document.Id, $"{document.Code} → {document.FolderPath}", EventAction.Updated, cancellationToken);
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
