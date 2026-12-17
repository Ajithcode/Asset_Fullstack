using A360.Security;
using A360.Domain.Entities;
using A360.Repository.Activity;

namespace A360.SharedPlatform.Api.DocumentEngine.LinkToRecords;

/// <summary>Module may be a screen label ("Asset360 – Assets"); RecordType then defaults from it. Info: the record header (Name, Category, Site …).</summary>
public sealed record LinkDocumentRequest(
    string? DocumentId, string? Module, string? RecordType, string? RecordId, string? Reference, string? Title, string? Purpose, string? LinkedFrom = null,
    Dictionary<string, string>? Info = null);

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

                var (module, recordType) = Resolve(c, request.Module, request.RecordType);
                var link = await s.LinkAsync(request.DocumentId, new RecordRef(module, recordType, request.RecordId, request.Reference, request.Title, request.Purpose,
                    request.LinkedFrom, request.Info), caller, t);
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

        group.MapGet("/summary", SummaryAsync).WithName("GetDocumentLinkSummary");
        group.MapGet("/modules", (HttpContext c, DocumentEngineSettings settings, ICurrentUserAccessor u, ICallerAccessProvider a, CancellationToken t) =>
            PlatformAccess.RunAsync(c, u, a, t, _ => Task.FromResult(Results.Ok(settings.LinkModules)))).WithName("GetDocumentLinkModules");
        group.MapGet("/records", RecordsAsync).WithName("GetLinkedRecords");
        group.MapGet("/history", (string? module, string? recordType, string? recordId, int? limit, HttpContext c, DocumentLinkService s, ICurrentUserAccessor u,
                ICallerAccessProvider a, CancellationToken t) =>
            PlatformAccess.RunAsync(c, u, a, t, async caller =>
            {
                var (m, r) = Resolve(c, module, recordType);
                return Results.Ok(await s.HistoryAsync(m, r, recordId, limit, caller, t));
            })).WithName("GetRecordDocumentHistory");
        group.MapGet("/related", (string? module, string? recordType, string? recordId, HttpContext c, DocumentLinkService s, ICurrentUserAccessor u,
                ICallerAccessProvider a, CancellationToken t) =>
            PlatformAccess.RunAsync(c, u, a, t, async caller =>
            {
                var (m, r) = Resolve(c, module, recordType);
                return Results.Ok(await s.RelatedAsync(m, r, recordId, caller, t));
            })).WithName("GetRelatedRecords");
        group.MapPost("/upload", UploadAsync).WithName("UploadAndLinkDocuments").DisableAntiforgery()
            .WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(routes.ServiceProvider.GetRequiredService<DocumentEngineSettings>().UploadRequestBytes));
    }

    /// <summary>A screen label ("Asset360 – Assets") or a module name, and the record type (defaults from the label's mapping).</summary>
    public static (string? Module, string? RecordType) Resolve(HttpContext context, string? module, string? recordType)
    {
        var settings = context.RequestServices.GetRequiredService<DocumentEngineSettings>();
        var m = DocumentText.Clean(module, 200);
        var known = settings.LinkModules.FirstOrDefault(l => string.Equals(l.Label, m, StringComparison.OrdinalIgnoreCase))
                    ?? (DocumentText.Clean(recordType, 200) is null
                        ? settings.LinkModules.FirstOrDefault(l => string.Equals(l.Module, m, StringComparison.OrdinalIgnoreCase))
                        : null);
        return known is null ? (m, DocumentText.Clean(recordType, 200)) : (known.Module, DocumentText.Clean(recordType, 200) ?? known.RecordType);
    }

    /// <summary>The cards: Total Linked Documents, Business Records Linked, Modules Covered, Link Compliance (links to active, unexpired documents).</summary>
    private static Task<IResult> SummaryAsync(
        string? module, HttpContext context, DocumentLinkRepository links, PlatformDocumentRepository documents, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var (m, _) = Resolve(context, module, null);
            var all = await links.AllAsync(caller.ClientId, m, null, 100_000, cancellationToken);
            var ids = all.Select(l => l.DocumentId).Distinct().ToList();
            var today = DateTime.UtcNow.Date;
            var good = new HashSet<string>();
            foreach (var chunk in ids.Chunk(1000))
            {
                var found = await documents.SearchAsync(new DocumentQuery(caller.ClientId, null, true, Ids: chunk, Limit: 1000), cancellationToken);
                good.UnionWith(found.Where(d => d.Status == PlatformDocumentStatus.Active && !(d.ExpiresOn < today)).Select(d => d.Id));
            }

            return Results.Ok(new
            {
                TotalLinkedDocuments = ids.Count,
                BusinessRecordsLinked = all.Select(l => (l.Module.ToLowerInvariant(), l.RecordType.ToLowerInvariant(), l.RecordId)).Distinct().Count(),
                ModulesCovered = all.Select(l => l.Module.ToLowerInvariant()).Distinct().Count(),
                Links = all.Count,
                CompliantLinks = all.Count(l => good.Contains(l.DocumentId)),
                LinkCompliancePercent = all.Count == 0 ? 100 : Math.Round(all.Count(l => good.Contains(l.DocumentId)) * 100d / all.Count, 1),
                ByModule = all.GroupBy(l => l.Module, StringComparer.OrdinalIgnoreCase)
                    .Select(g => new { Module = g.Key, Documents = g.Select(l => l.DocumentId).Distinct().Count(), Records = g.Select(l => (l.RecordType, l.RecordId)).Distinct().Count() })
            });
        }, A360.Security.A360Actions.View);

    /// <summary>"Select Record": records that have documents (modules own their records; others come from them).</summary>
    private static Task<IResult> RecordsAsync(
        string? module, string? recordType, string? search, int? limit, HttpContext context, DocumentLinkRepository links, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var (m, r) = Resolve(context, module, recordType);
            var all = await links.AllAsync(caller.ClientId, m, DocumentText.Clean(search, 100), 20_000, cancellationToken);
            return Results.Ok(all.Where(l => r is null || string.Equals(l.RecordType, r, StringComparison.OrdinalIgnoreCase))
                .GroupBy(l => (l.Module.ToLowerInvariant(), l.RecordType.ToLowerInvariant(), l.RecordId))
                .Select(g => new
                {
                    g.First().Module, g.First().RecordType, g.First().RecordId,
                    Reference = g.Select(l => l.Reference).FirstOrDefault(x => x is not null),
                    Title = g.Select(l => l.Title).FirstOrDefault(x => x is not null),
                    Display = $"{g.Select(l => l.Reference).FirstOrDefault(x => x is not null) ?? g.First().RecordId}{(g.Select(l => l.Title).FirstOrDefault(x => x is not null) is { } title ? " – " + title : "")}",
                    Documents = g.Select(l => l.DocumentId).Distinct().Count(),
                    LastLinkedAt = g.Max(l => l.LinkedAt)
                })
                .OrderByDescending(x => x.LastLinkedAt).Take(Math.Clamp(limit ?? 100, 1, 1000)));
        }, A360.Security.A360Actions.View);

    /// <summary>
    /// The "Link Documents" form: Module, the record (RecordId, Reference, Title, and Info.* fields for the header), new
    /// files (Files) and/or existing documents (DocumentIds), Document Type, Tags, FolderId. Result: what was linked and what failed.
    /// </summary>
    private static Task<IResult> UploadAsync(
        HttpContext context, DocumentStorageService storage, DocumentLinkService service, DocumentEngineSettings settings, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger log, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (!context.Request.HasFormContentType)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["Files"] = ["Send the form as multipart/form-data"] });
            }

            var form = await context.Request.ReadFormAsync(cancellationToken);
            string? Field(string name) => DocumentText.Clean(form[name].ToString(), 2000);
            var files = form.Files.Where(f => f.Length > 0).ToList();
            var existing = form["DocumentIds"].SelectMany(v => (v ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).Distinct().ToList();
            var errors = new Dictionary<string, string[]>();
            if (files.Count == 0 && existing.Count == 0) errors["Files"] = ["Choose files to upload or documents to link"];
            if (files.Count > settings.MaxFilesPerUpload) errors["Files"] = [$"At most {settings.MaxFilesPerUpload} files at a time"];
            if (Field("Module") is null) errors["Module"] = ["Choose the module"];
            if (Field("RecordId") is null) errors["RecordId"] = ["Choose the record"];
            if (errors.Count > 0)
            {
                return Results.ValidationProblem(errors);
            }

            var (module, recordType) = Resolve(context, Field("Module"), Field("RecordType"));
            var info = form.Keys.Where(k => k.StartsWith("Info.", StringComparison.OrdinalIgnoreCase) || k.StartsWith("Info[", StringComparison.OrdinalIgnoreCase))
                .ToDictionary(k => k[5..].Trim('[', ']', '.'), k => form[k].ToString());
            var record = new RecordRef(module, recordType, Field("RecordId"), Field("Reference"), Field("Title"), Field("Purpose"), Field("LinkedFrom") ?? Field("Module"), info);
            var linked = new List<object>();
            var failed = new List<object>();
            foreach (var file in files)
            {
                try
                {
                    await using var content = file.OpenReadStream();
                    var uploaded = await storage.UploadAsync(new UploadDocumentCommand(content, file.FileName, null, Field("Description"), Field("DocumentType"),
                        Field("Tags") is { } tags ? [tags] : null, null, Field("Visibility"), record, Field("ClientId"), new DocumentExtras(Field("FolderId"))), caller, cancellationToken);
                    linked.Add(new { uploaded.Document.Id, uploaded.Document.Code, uploaded.Document.Title, uploaded.Link });
                }
                catch (PlatformException refusal) when (refusal.StatusCode is StatusCodes.Status400BadRequest or StatusCodes.Status409Conflict)
                {
                    failed.Add(new { file.FileName, Error = refusal.Message });
                }
            }

            foreach (var documentId in existing)
            {
                try
                {
                    var link = await service.LinkAsync(documentId, record, caller, cancellationToken);
                    await log.LogAsync(Entity, link.Id, $"{link.DocumentCode} → {link.Module} · {link.RecordType} {link.Reference ?? link.RecordId}", EventAction.Created, cancellationToken);
                    linked.Add(new { Id = link.DocumentId, Code = link.DocumentCode, Title = (string?)null, Link = link });
                }
                catch (PlatformException refusal) when (refusal.StatusCode is StatusCodes.Status400BadRequest or StatusCodes.Status404NotFound or StatusCodes.Status409Conflict)
                {
                    failed.Add(new { DocumentId = documentId, Error = refusal.Message });
                }
            }

            var body = new { Linked = linked, Failed = failed };
            return linked.Count > 0 ? Results.Json(body, statusCode: StatusCodes.Status201Created) : Results.BadRequest(body);
        });
}
