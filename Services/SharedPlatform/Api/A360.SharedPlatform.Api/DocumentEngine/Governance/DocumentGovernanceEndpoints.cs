using A360.Security;

namespace A360.SharedPlatform.Api.DocumentEngine.Governance;

/// <summary>A metadata field; on PUT what is left out (null) keeps its value, and the name and type stay.</summary>
public sealed record SaveMetadataFieldRequest(string? Name, string? Type, bool? Required, bool? Indexed, string? UsedIn);

/// <summary>A retention policy; on PUT what is left out (null) keeps its value.</summary>
public sealed record SaveRetentionRequest(string? Name, string? DocumentType, int? Years, string? After, bool? LegalHold, string? Status);

/// <summary>DefaultRetentionYears 0: documents without a policy are kept.</summary>
public sealed record SaveDocumentSettingsRequest(int? MaxFileSizeMb, List<string>? FileTypes, bool? KeepHistory, bool? ApprovalRequired, int? DefaultRetentionYears);

public sealed record AuditRow(string Id, DateTime At, string By, string Action, string Subject, string? DocumentCode, int? Version, string? Detail);

/// <summary>
/// Document Engine › Metadata &amp; Indexing, Retention &amp; Archival, Audit Trail and Settings. Shared Platform Services
/// permissions: View to look, Create / Edit / Delete to change; running the archival needs Delete.
/// </summary>
public static class DocumentGovernanceEndpoints
{
    public const int AuditLimit = 1000;

    public static void MapDocumentGovernanceEndpoints(this IEndpointRouteBuilder routes)
    {
        var metadata = routes.MapGroup("/api/document-engine/metadata").WithTags("Document Engine · Metadata & Indexing");
        metadata.MapGet("/fields", FieldsAsync).WithName("GetDocumentMetadataFields");
        metadata.MapPost("/fields", CreateFieldAsync).WithName("CreateDocumentMetadataField");
        metadata.MapPut("/fields/{id}", UpdateFieldAsync).WithName("UpdateDocumentMetadataField");
        metadata.MapDelete("/fields/{id}", DeleteFieldAsync).WithName("DeleteDocumentMetadataField");
        metadata.MapGet("/index", IndexAsync).WithName("GetDocumentIndex");
        metadata.MapPost("/index", ReindexAsync).WithName("ReindexDocuments");

        var retention = routes.MapGroup("/api/document-engine/retention").WithTags("Document Engine · Retention & Archival");
        retention.MapGet("", PoliciesAsync).WithName("GetDocumentRetentionPolicies");
        retention.MapPost("", CreatePolicyAsync).WithName("CreateDocumentRetentionPolicy");
        retention.MapPut("/{id}", UpdatePolicyAsync).WithName("UpdateDocumentRetentionPolicy");
        retention.MapDelete("/{id}", DeletePolicyAsync).WithName("DeleteDocumentRetentionPolicy");
        retention.MapGet("/summary", RetentionSummaryAsync).WithName("GetDocumentRetentionSummary");
        retention.MapPost("/run", RunAsync).WithName("RunDocumentRetention");

        routes.MapGet("/api/document-engine/audit", AuditAsync).WithTags("Document Engine · Audit Trail").WithName("GetDocumentAuditTrail");

        var settings = routes.MapGroup("/api/document-engine/settings").WithTags("Document Engine · Settings");
        settings.MapGet("", SettingsAsync).WithName("GetDocumentEngineSettings");
        settings.MapPut("", SaveSettingsAsync).WithName("SaveDocumentEngineSettings");
    }

    // ---------- metadata & index ----------

    internal static Task<IResult> FieldsAsync(
        HttpContext context, DocumentMetadataFieldRepository fields, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(await fields.ListAsync(caller.ClientId, cancellationToken)), A360Actions.View);

    internal static Task<IResult> CreateFieldAsync(
        SaveMetadataFieldRequest request, HttpContext context, DocumentMetadataFieldRepository fields, DocumentRecords records, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var name = DocumentText.Clean(request.Name, 200) is { Length: <= 60 } n ? n : throw PlatformException.Invalid("A field name is required (at most 60 characters)");
            var type = DocumentMetadataTypes.All.FirstOrDefault(t => t.Equals(DocumentText.Clean(request.Type) ?? DocumentMetadataTypes.Text, StringComparison.OrdinalIgnoreCase))
                       ?? throw PlatformException.Invalid($"The data type is {string.Join(", ", DocumentMetadataTypes.All)}");
            var all = await fields.ListAsync(caller.ClientId, cancellationToken);
            if (all.Any(f => f.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) throw PlatformException.Conflict($"There is already a field {name}");
            if (all.Count >= 50) throw PlatformException.Invalid("At most 50 metadata fields");
            var now = DateTime.UtcNow;
            var field = await fields.CreateAsync(new DocumentMetadataField
            {
                Name = name, Type = type, Required = request.Required == true, Indexed = request.Indexed ?? true, UsedIn = DocumentText.Clean(request.UsedIn, 200) ?? DocumentMetadataTypes.Everywhere,
                ClientId = caller.ClientId, TenantId = caller.TenantId, CreatedAt = now, CreatedBy = caller.Actor.Name, UpdatedAt = now, UpdatedBy = caller.Actor.Name
            }, cancellationToken);
            await records.LogEngineAsync(DocumentActions.FieldAdded, field.Name, $"{field.Type} · {(field.Indexed ? "indexed" : "not indexed")}", caller, cancellationToken);
            return Results.Created($"/api/document-engine/metadata/fields/{field.Id}", field);
        }, A360Actions.Create);

    internal static Task<IResult> UpdateFieldAsync(
        string id, SaveMetadataFieldRequest request, HttpContext context, DocumentMetadataFieldRepository fields, DocumentRecords records, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var field = await fields.GetVisibleAsync(id, caller.ClientId, cancellationToken) ?? throw PlatformException.NotFound("Field not found");
            var changes = new List<string>();
            if (request.Required is { } required && required != field.Required) { field.Required = required; changes.Add(required ? "required" : "optional"); }
            if (request.Indexed is { } indexed && indexed != field.Indexed) { field.Indexed = indexed; changes.Add(indexed ? "indexed" : "not indexed"); }
            if (DocumentText.Clean(request.UsedIn, 200) is { } usedIn && usedIn != field.UsedIn) { field.UsedIn = usedIn; changes.Add($"used in {usedIn}"); }
            if (changes.Count == 0) return Results.Ok(field);
            (field.UpdatedAt, field.UpdatedBy) = (DateTime.UtcNow, caller.Actor.Name);
            await fields.UpdateAsync(field.Id, field, cancellationToken);
            await records.LogEngineAsync(DocumentActions.FieldChanged, field.Name, string.Join(", ", changes), caller, cancellationToken);
            return Results.Ok(field);
        }, A360Actions.Edit);

    /// <summary>The values stay on the documents until they are saved again, but are no longer shown or searched after a re-index.</summary>
    internal static Task<IResult> DeleteFieldAsync(
        string id, HttpContext context, DocumentMetadataFieldRepository fields, DocumentRecords records, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var field = await fields.GetVisibleAsync(id, caller.ClientId, cancellationToken) ?? throw PlatformException.NotFound("Field not found");
            (field.IsDeleted, field.UpdatedAt, field.UpdatedBy) = (true, DateTime.UtcNow, caller.Actor.Name);
            await fields.UpdateAsync(field.Id, field, cancellationToken);
            await records.LogEngineAsync(DocumentActions.FieldRemoved, field.Name, null, caller, cancellationToken);
            return Results.NoContent();
        }, A360Actions.Delete);

    internal static Task<IResult> IndexAsync(
        HttpContext context, DocumentMetadataFieldRepository fields, PlatformDocumentRepository documents, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(await IndexFiguresAsync(caller, fields, documents, cancellationToken)), A360Actions.View);

    /// <summary>"Re-index Now": works out the searched values of every document again, with the fields as they are now.</summary>
    internal static Task<IResult> ReindexAsync(
        HttpContext context, DocumentGovernanceService governance, DocumentMetadataFieldRepository fields, PlatformDocumentRepository documents, DocumentRecords records,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var done = await governance.ReindexAsync(caller.ClientId, cancellationToken);
            await records.LogEngineAsync(DocumentActions.Reindexed, "All documents", $"{done} document(s)", caller, cancellationToken);
            return Results.Ok(await IndexFiguresAsync(caller, fields, documents, cancellationToken));
        }, A360Actions.Edit);

    private static async Task<object> IndexFiguresAsync(PlatformCaller caller, DocumentMetadataFieldRepository fields, PlatformDocumentRepository documents, CancellationToken cancellationToken)
    {
        var (total, indexed, last) = await documents.IndexFiguresAsync(caller.ClientId, await fields.ChangedAtAsync(caller.ClientId, cancellationToken), cancellationToken);
        return new { Total = total, Indexed = indexed, LastIndexedAt = last };
    }

    // ---------- retention ----------

    internal static Task<IResult> PoliciesAsync(
        HttpContext context, DocumentRetentionRepository retention, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(await retention.ListAsync(caller.ClientId, cancellationToken)), A360Actions.View);

    internal static Task<IResult> CreatePolicyAsync(
        SaveRetentionRequest request, HttpContext context, DocumentRetentionRepository retention, DocumentRecords records, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var now = DateTime.UtcNow;
            var policy = new DocumentRetentionPolicy { ClientId = caller.ClientId, TenantId = caller.TenantId, CreatedAt = now, CreatedBy = caller.Actor.Name, Status = DocumentRetentionStatus.Active };
            Apply(policy, request, caller, await retention.ListAsync(caller.ClientId, cancellationToken));
            policy = await retention.CreateAsync(policy, cancellationToken);
            await records.LogEngineAsync(DocumentActions.RetentionAdded, policy.Name, Describe(policy), caller, cancellationToken);
            return Results.Created($"/api/document-engine/retention/{policy.Id}", policy);
        }, A360Actions.Create);

    /// <summary>Taking a legal hold off (or the policy out of force) needs Delete: documents can be deleted after it.</summary>
    internal static Task<IResult> UpdatePolicyAsync(
        string id, SaveRetentionRequest request, HttpContext context, DocumentRetentionRepository retention, DocumentRecords records, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var policy = await retention.GetVisibleAsync(id, caller.ClientId, cancellationToken) ?? throw PlatformException.NotFound("Policy not found");
            var held = (policy.LegalHold && policy.Status == DocumentRetentionStatus.Active, policy.DocumentType);
            Apply(policy, request, caller, await retention.ListAsync(caller.ClientId, cancellationToken));
            if (held.Item1 && !(policy.LegalHold && policy.Status == DocumentRetentionStatus.Active && policy.DocumentType == held.DocumentType)) RequireRelease(caller);
            await retention.UpdateAsync(policy.Id, policy, cancellationToken);
            await records.LogEngineAsync(DocumentActions.RetentionChanged, policy.Name, Describe(policy), caller, cancellationToken);
            return Results.Ok(policy);
        }, A360Actions.Edit);

    internal static Task<IResult> DeletePolicyAsync(
        string id, HttpContext context, DocumentRetentionRepository retention, DocumentRecords records, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var policy = await retention.GetVisibleAsync(id, caller.ClientId, cancellationToken) ?? throw PlatformException.NotFound("Policy not found");
            if (policy.LegalHold) throw PlatformException.Conflict($"{policy.Name} is on legal hold; take the hold off first");
            (policy.IsDeleted, policy.UpdatedAt, policy.UpdatedBy) = (true, DateTime.UtcNow, caller.Actor.Name);
            await retention.UpdateAsync(policy.Id, policy, cancellationToken);
            await records.LogEngineAsync(DocumentActions.RetentionRemoved, policy.Name, null, caller, cancellationToken);
            return Results.NoContent();
        }, A360Actions.Delete);

    internal static Task<IResult> RetentionSummaryAsync(
        HttpContext context, DocumentGovernanceService governance, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(await governance.FiguresAsync(caller.ClientId, cancellationToken)), A360Actions.View);

    /// <summary>
    /// "Run Archival Now": archives, deletes or marks for review what is past its retention. Documents on legal hold are
    /// left alone; so are checked-out ones, and linked ones that would be deleted.
    /// </summary>
    internal static Task<IResult> RunAsync(
        HttpContext context, DocumentGovernanceService governance, DocumentStorageService storage, DocumentRecords records, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var (due, _, _) = await governance.DueAsync(caller.ClientId, DateTime.UtcNow, cancellationToken);
            int archived = 0, deleted = 0, reviews = 0, skipped = due.Count(d => d.Blocked);
            var problems = new List<string>();
            foreach (var item in due.Where(d => !d.Blocked))
            {
                try
                {
                    await storage.RetireAsync(item, caller, cancellationToken);
                    if (item.Action == DocumentRetentionActions.Archive) archived++;
                    else if (item.Action == DocumentRetentionActions.Delete) deleted++;
                    else reviews++;
                }
                catch (PlatformException refusal)
                {
                    // Changed meanwhile, or a Restricted document the caller doesn't manage.
                    skipped++;
                    if (problems.Count < 20 && refusal.StatusCode != StatusCodes.Status404NotFound) problems.Add(refusal.Message);
                }
            }

            await records.LogEngineAsync(DocumentActions.RetentionRun, "Retention & Archival",
                $"{archived} archived, {deleted} deleted, {reviews} for review, {skipped} skipped", caller, cancellationToken);
            return Results.Ok(new RetentionRun(archived, deleted, reviews, skipped, problems));
        }, A360Actions.Delete);

    private static void RequireRelease(PlatformCaller caller)
    {
        if (!caller.Allows(A360Actions.Delete)) throw PlatformException.Forbidden("Your role doesn't allow you to end a legal hold. Ask an administrator.");
    }

    private static void Apply(DocumentRetentionPolicy policy, SaveRetentionRequest request, PlatformCaller caller, IReadOnlyList<DocumentRetentionPolicy> all)
    {
        var name = request.Name is null && policy.Name is not null ? policy.Name
            : DocumentText.Clean(request.Name, 200) is { Length: <= 80 } n ? n : throw PlatformException.Invalid("A policy name is required (at most 80 characters)");
        var type = request.DocumentType is null && policy.DocumentType is not null ? policy.DocumentType
            : DocumentText.Clean(request.DocumentType, 200) is { Length: <= 60 } t ? t : throw PlatformException.Invalid("A document type is required (at most 60 characters)");
        if (type.Equals(DocumentRetentionActions.AnyType, StringComparison.OrdinalIgnoreCase)) type = DocumentRetentionActions.AnyType;
        var years = request.Years ?? policy.Years;
        if (years is < 1 or > 100) throw PlatformException.Invalid("Retention is 1 to 100 years");
        var after = request.After is null ? policy.After
            : DocumentRetentionActions.All.FirstOrDefault(a => a.Equals(request.After.Trim(), StringComparison.OrdinalIgnoreCase))
              ?? throw PlatformException.Invalid($"After expiry is {string.Join(", ", DocumentRetentionActions.All)}");
        var status = request.Status is null ? policy.Status
            : DocumentRetentionStatus.All.FirstOrDefault(s => s.Equals(request.Status.Trim(), StringComparison.OrdinalIgnoreCase))
              ?? throw PlatformException.Invalid($"Status is {string.Join(" or ", DocumentRetentionStatus.All)}");
        var others = all.Where(p => p.Id != policy.Id).ToList();
        if (others.Any(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) throw PlatformException.Conflict($"There is already a retention policy {name}");
        if (status == DocumentRetentionStatus.Active && others.FirstOrDefault(p => p.Status == status && p.DocumentType.Equals(type, StringComparison.OrdinalIgnoreCase)) is { } same)
        {
            throw PlatformException.Conflict($"{same.Name} already is the policy for {(type == DocumentRetentionActions.AnyType ? "any type" : type)}");
        }

        (policy.Name, policy.DocumentType, policy.Years, policy.After, policy.Status) = (name, type, years, after, status);
        policy.LegalHold = request.LegalHold ?? policy.LegalHold;
        (policy.UpdatedAt, policy.UpdatedBy) = (DateTime.UtcNow, caller.Actor.Name);
    }

    private static string Describe(DocumentRetentionPolicy p) =>
        $"{p.DocumentType}: {p.Years} year(s) → {p.After}{(p.LegalHold ? ", legal hold" : "")}{(p.Status == DocumentRetentionStatus.Draft ? " (draft)" : "")}";

    // ---------- audit trail ----------

    /// <summary>
    /// What was done, newest first: to the documents the caller manages, and to groups, policies, fields and settings
    /// (everyone with View). limited: there is more than the newest ones shown.
    /// </summary>
    internal static Task<IResult> AuditAsync(
        string? action, string? search, DateTimeOffset? from, DateTimeOffset? to, int? limit, HttpContext context, DocumentActivityRepository activity, DocumentRecords records,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var take = Math.Clamp(limit ?? AuditLimit, 1, AuditLimit);
            var found = await activity.TrailAsync(caller.ClientId, action, DocumentText.Clean(search, 100), from?.UtcDateTime, to?.UtcDateTime, take * 3, cancellationToken);
            var level = await records.LevelsAsync(caller, cancellationToken);
            var managed = (await records.Documents.ByIdsAsync(found.Select(a => a.DocumentId), cancellationToken)).Where(d => level(d) == DocumentAccessLevels.Manage).ToDictionary(d => d.Id);
            var rows = found.Where(a => a.DocumentId.Length == 0 || managed.ContainsKey(a.DocumentId)).ToList();
            return Results.Ok(new
            {
                Items = rows.Take(take).Select(a => new AuditRow(a.Id, a.At, a.By, a.Action,
                    a.Subject ?? (managed.TryGetValue(a.DocumentId, out var document) ? document.FileName : a.DocumentCode), a.DocumentCode is { Length: > 0 } code ? code : null, a.Version, a.Detail)),
                Limited = rows.Count > take || found.Count == take * 3
            });
        }, A360Actions.View);

    // ---------- settings ----------

    internal static Task<IResult> SettingsAsync(
        HttpContext context, DocumentGovernanceService governance, DocumentEngineSettings settings, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(View(await governance.SettingsAsync(caller.ClientId, cancellationToken), settings, caller)), A360Actions.View);

    internal static Task<IResult> SaveSettingsAsync(
        SaveDocumentSettingsRequest request, HttpContext context, DocumentGovernanceService governance, DocumentOptionsRepository options, DocumentEngineSettings settings,
        DocumentRecords records, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var own = await options.GetAsync(caller.ClientId, cancellationToken);
            var isNew = own is null;
            var now = DateTime.UtcNow;
            own ??= new DocumentEngineOptions { ClientId = caller.ClientId, TenantId = caller.TenantId, CreatedAt = now, CreatedBy = caller.Actor.Name };
            if (request.MaxFileSizeMb is { } size)
            {
                own.MaxFileSizeMb = size >= 1 && size <= settings.MaxFileSizeMb ? size : throw PlatformException.Invalid($"The largest file is 1 to {settings.MaxFileSizeMb} MB");
            }

            if (request.FileTypes is { } types)
            {
                var chosen = types.Select(t => "." + (t ?? "").Trim().TrimStart('.').ToLowerInvariant()).Distinct().ToList();
                if (chosen.Count == 0) throw PlatformException.Invalid("Allow at least one file type");
                if (chosen.FirstOrDefault(t => !settings.AllowedExtensions.Contains(t, StringComparer.OrdinalIgnoreCase)) is { } unknown)
                {
                    throw PlatformException.Invalid($"{unknown} files can't be allowed on this server");
                }

                own.Extensions = chosen;
            }

            own.KeepHistory = request.KeepHistory ?? own.KeepHistory;
            own.ApprovalRequired = request.ApprovalRequired ?? own.ApprovalRequired;
            if (request.DefaultRetentionYears is { } years)
            {
                own.DefaultRetentionYears = years is >= 0 and <= 100 ? (years == 0 ? null : years) : throw PlatformException.Invalid("The default retention is 0 (kept) to 100 years");
            }

            (own.UpdatedAt, own.UpdatedBy) = (now, caller.Actor.Name);
            if (isNew) await options.CreateAsync(own, cancellationToken);
            else await options.UpdateAsync(own.Id, own, cancellationToken);
            governance.Forget();
            var effective = await governance.SettingsAsync(caller.ClientId, cancellationToken);
            await records.LogEngineAsync(DocumentActions.SettingsChanged, "Document Engine",
                $"Max {effective.MaxFileSizeMb} MB · {effective.Extensions.Count} file types · {(effective.ApprovalRequired ? "approval required" : "no approval")} · "
                + $"{(effective.KeepHistory ? "history kept" : "history archived")} · {(effective.DefaultRetentionYears is { } y ? $"kept {y} year(s)" : "kept forever")}", caller, cancellationToken);
            return Results.Ok(View(effective, settings, caller));
        }, A360Actions.Edit);

    /// <summary>Files are only kept in the built-in store, and the service neither scans for viruses nor reads text from pictures.</summary>
    private static object View(EffectiveDocumentSettings s, DocumentEngineSettings settings, PlatformCaller caller) => new
    {
        Provider = "Built-in store (database)",
        s.MaxFileSizeMb,
        MaxFileSizeLimitMb = settings.MaxFileSizeMb,
        FileTypes = s.Extensions.Select(DocumentText.FileType),
        AvailableFileTypes = settings.AllowedExtensions.Select(DocumentText.FileType).Distinct(),
        settings.MaxFilesPerUpload,
        s.KeepHistory,
        s.ApprovalRequired,
        VirusScanAvailable = false,
        TextRecognitionAvailable = false,
        DefaultRetentionYears = s.DefaultRetentionYears ?? 0,
        CanEdit = caller.Allows(A360Actions.Edit)
    };
}
