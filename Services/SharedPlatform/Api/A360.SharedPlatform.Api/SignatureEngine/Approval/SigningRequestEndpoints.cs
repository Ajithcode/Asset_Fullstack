using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;

namespace A360.SharedPlatform.Api.SignatureEngine.Approval;

/// <summary>
/// The New Signing Request form. Document: its name, or DocumentId for a Document Engine document. RelatedRecord: the
/// text ("AST-0002 (Asset)") or Record with its fields. Signers: Name + Email in signing order. Send false = Save as Draft.
/// </summary>
public sealed record SaveSigningRequest(
    string? Title, string? Module, string? Workflow, string? DocumentId, string? Document, string? RelatedRecord, RelatedRecordInput? Record,
    List<SignerEntry>? Signers, string? Message, DateTime? DueAt, string? CompletionStampCode, bool? Send);

/// <summary>The New Approval Request form: Title / Document, Module, Workflow, Approver (user id, user name or email; or a role with ApproverType Role) and Due Date.</summary>
public sealed record SaveApprovalRequest(
    string? Title, string? Module, string? Workflow, string? Approver, string? ApproverType, DateTime? DueDate, string? DocumentId, string? RelatedRecord,
    RelatedRecordInput? Record, string? Message, string? CompletionStampCode);

public sealed record RequestDecision(string? Comment, string? Reason);

/// <summary>
/// Signature Engine › Digital Signature (signing requests, "envelopes", DSR-) and › Approval (approval requests, APR-):
/// cards, paged lists with search and status, CSV export, the details panel (signers, signatures, stamp, document
/// preview link), the forms, and the actions. Everyone with Shared Platform Services view sees all requests; others see
/// those they asked for or are asked to sign.
/// </summary>
public static class SigningRequestEndpoints
{
    private const string Entity = "SignatureRequest";

    public static void MapSigningRequestEndpoints(this IEndpointRouteBuilder routes)
    {
        var signing = routes.MapGroup("/api/signature-engine/signing-requests").WithTags("Signature Engine · Digital Signature");
        signing.MapGet("/options", (HttpContext c, SigningWorkflowRepository w, DocumentEngineSettings d, ICurrentUserAccessor u, ICallerAccessProvider a, CancellationToken t) =>
            OptionsAsync(SignatureRequestKinds.Signing, c, w, d, u, a, t)).WithName("GetSigningRequestOptions");
        signing.MapGet("/summary", (string? module, HttpContext c, SignatureRequestRepository r, ICurrentUserAccessor u, ICallerAccessProvider a, CancellationToken t) =>
            SummaryAsync(SignatureRequestKinds.Signing, module, c, r, u, a, t)).WithName("GetSigningRequestSummary");
        signing.MapGet("", (string? status, string? module, string? search, string? view, int? page, int? pageSize, HttpContext c, SignatureRequestRepository r,
                ICurrentUserAccessor u, ICallerAccessProvider a, CancellationToken t) =>
            ListAsync(SignatureRequestKinds.Signing, status, module, search, view, page, pageSize, c, r, u, a, t)).WithName("GetSigningRequests");
        signing.MapGet("/export", (string? status, string? module, string? search, HttpContext c, SignatureRequestRepository r, ICurrentUserAccessor u,
                ICallerAccessProvider a, CancellationToken t) =>
            ExportAsync(SignatureRequestKinds.Signing, status, module, search, c, r, u, a, t)).WithName("ExportSigningRequests");
        signing.MapGet("/{id}", (string id, HttpContext c, ScreenRequestService s, SignatureRequestService core, ElectronicSignatureRepository sig,
                StampImpressionRepository imp, StampDesignRepository st, DocumentVersionRepository v, ICurrentUserAccessor u, ICallerAccessProvider a, CancellationToken t) =>
            DetailsAsync(SignatureRequestKinds.Signing, id, c, s, core, sig, imp, st, v, u, a, t)).WithName("GetSigningRequest");
        signing.MapPost("", CreateSigningAsync).WithName("CreateSigningRequest");
        signing.MapPut("/{id}", UpdateSigningAsync).WithName("UpdateSigningRequest");
        signing.MapPost("/{id}/send", (string id, HttpContext c, ScreenRequestService s, ICurrentUserAccessor u, ICallerAccessProvider a, IEventLogger log, CancellationToken t) =>
            PlatformAccess.RunAsync(c, u, a, t, async caller =>
            {
                var sent = await s.SendAsync(id, caller, t);
                await log.LogAsync(Entity, sent.Request.Id, $"{sent.Request.Number} sent for signature", EventAction.Updated, t);
                return Results.Ok(sent);
            })).WithName("SendSigningRequest");
        signing.MapDelete("/{id}", (string id, HttpContext c, ScreenRequestService s, ICurrentUserAccessor u, ICallerAccessProvider a, IEventLogger log, CancellationToken t) =>
            PlatformAccess.RunAsync(c, u, a, t, async caller =>
            {
                await s.DeleteDraftAsync(id, caller, t);
                await log.LogAsync(Entity, id, "draft deleted", EventAction.Deleted, t);
                return Results.NoContent();
            })).WithName("DeleteSigningRequestDraft");
        MapActions(signing, SignatureRequestKinds.Signing, "sign", "decline", "void");

        var approval = routes.MapGroup("/api/signature-engine/approval-requests").WithTags("Signature Engine · Approval");
        approval.MapGet("/options", (HttpContext c, SigningWorkflowRepository w, DocumentEngineSettings d, ICurrentUserAccessor u, ICallerAccessProvider a, CancellationToken t) =>
            OptionsAsync(SignatureRequestKinds.Approval, c, w, d, u, a, t)).WithName("GetSignatureApprovalRequestOptions");
        approval.MapGet("/summary", (string? module, HttpContext c, SignatureRequestRepository r, ICurrentUserAccessor u, ICallerAccessProvider a, CancellationToken t) =>
            SummaryAsync(SignatureRequestKinds.Approval, module, c, r, u, a, t)).WithName("GetSignatureApprovalRequestSummary");
        approval.MapGet("", (string? status, string? module, string? search, string? view, int? page, int? pageSize, HttpContext c, SignatureRequestRepository r,
                ICurrentUserAccessor u, ICallerAccessProvider a, CancellationToken t) =>
            ListAsync(SignatureRequestKinds.Approval, status, module, search, view, page, pageSize, c, r, u, a, t)).WithName("GetSignatureApprovalRequests");
        approval.MapGet("/export", (string? status, string? module, string? search, HttpContext c, SignatureRequestRepository r, ICurrentUserAccessor u,
                ICallerAccessProvider a, CancellationToken t) =>
            ExportAsync(SignatureRequestKinds.Approval, status, module, search, c, r, u, a, t)).WithName("ExportSignatureApprovalRequests");
        approval.MapGet("/{id}", (string id, HttpContext c, ScreenRequestService s, SignatureRequestService core, ElectronicSignatureRepository sig,
                StampImpressionRepository imp, StampDesignRepository st, DocumentVersionRepository v, ICurrentUserAccessor u, ICallerAccessProvider a, CancellationToken t) =>
            DetailsAsync(SignatureRequestKinds.Approval, id, c, s, core, sig, imp, st, v, u, a, t)).WithName("GetSignatureApprovalRequest");
        approval.MapPost("", CreateApprovalAsync).WithName("CreateSignatureApprovalRequest");
        MapActions(approval, SignatureRequestKinds.Approval, "approve", "reject", "cancel");
        MapAction(approval, SignatureRequestKinds.Approval, "send-back", (core, id, r, caller, t) => core.SendBackAsync(id, r?.Comment ?? r?.Reason, caller, t));
        MapAction(approval, SignatureRequestKinds.Approval, "resubmit", (core, id, r, caller, t) => core.ResubmitAsync(id, r?.Comment, caller, t));
        foreach (var (group, kind) in new[] { (signing, SignatureRequestKinds.Signing), (approval, SignatureRequestKinds.Approval) })
        {
            group.MapGet("/{id}/signed-copy", (string id, HttpContext c, ScreenRequestService s, SignatureRequestService core, SignedCopyService copies, ICurrentUserAccessor u,
                    ICallerAccessProvider a, CancellationToken t) =>
                PlatformAccess.RunAsync(c, u, a, t, async caller =>
                {
                    var copy = await copies.SignedAsync(await s.GetAsync(id, kind, core, caller, t), core, caller, t);
                    c.Response.Headers["X-Content-Type-Options"] = "nosniff";
                    c.Response.Headers["Cache-Control"] = "private, no-store";
                    return Results.File(copy.Content, "application/pdf", copy.FileName);
                })).WithName("Get" + kind + "RequestSignedCopy");
        }
    }

    /// <summary>Sign / approve, decline / reject, void / cancel, remind — on requests of this kind.</summary>
    private static void MapActions(RouteGroupBuilder group, string kind, string sign, string decline, string cancel)
    {
        group.MapPost($"/{{id}}/{sign}", (string id, RequestDecision? r, HttpContext c, ScreenRequestService s, SignatureRequestService core, ICurrentUserAccessor u,
                ICallerAccessProvider a, IEventLogger log, CancellationToken t) =>
            ActAsync(kind, id, c, s, core, u, a, log, t, sign, caller => core.SignAsync(id, r?.Comment ?? r?.Reason, SignatureHttp.Where(c), caller, t)))
            .WithName("Signature" + kind + "Request" + Pascal(sign));
        group.MapPost($"/{{id}}/{decline}", (string id, RequestDecision? r, HttpContext c, ScreenRequestService s, SignatureRequestService core, ICurrentUserAccessor u,
                ICallerAccessProvider a, IEventLogger log, CancellationToken t) =>
            ActAsync(kind, id, c, s, core, u, a, log, t, decline, caller => core.DeclineAsync(id, r?.Reason ?? r?.Comment, caller, t)))
            .WithName("Signature" + kind + "Request" + Pascal(decline));
        group.MapPost($"/{{id}}/{cancel}", (string id, RequestDecision? r, HttpContext c, ScreenRequestService s, SignatureRequestService core, ICurrentUserAccessor u,
                ICallerAccessProvider a, IEventLogger log, CancellationToken t) =>
            ActAsync(kind, id, c, s, core, u, a, log, t, cancel, caller => core.CancelAsync(id, r?.Reason ?? r?.Comment, caller, t)))
            .WithName("Signature" + kind + "Request" + Pascal(cancel));
        group.MapPost("/{id}/remind", (string id, HttpContext c, ScreenRequestService s, SignatureRequestService core, ICurrentUserAccessor u, ICallerAccessProvider a,
                IEventLogger log, CancellationToken t) =>
            ActAsync(kind, id, c, s, core, u, a, log, t, "remind", caller => core.RemindAsync(id, caller, t)))
            .WithName("Signature" + kind + "RequestRemind");
    }

    private static void MapAction(
        RouteGroupBuilder group, string kind, string what, Func<SignatureRequestService, string, RequestDecision?, PlatformCaller, CancellationToken, Task<SignatureRequest>> action) =>
        group.MapPost($"/{{id}}/{what}", (string id, RequestDecision? r, HttpContext c, ScreenRequestService s, SignatureRequestService core, ICurrentUserAccessor u,
                ICallerAccessProvider a, IEventLogger log, CancellationToken t) =>
            ActAsync(kind, id, c, s, core, u, a, log, t, what, caller => action(core, id, r, caller, t)))
            .WithName("Signature" + kind + "Request" + Pascal(what).Replace("-", ""));

    private static string Pascal(string word) => char.ToUpperInvariant(word[0]) + word[1..];

    private static Task<IResult> ActAsync(
        string kind, string id, HttpContext context, ScreenRequestService screens, SignatureRequestService core, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken, string what, Func<PlatformCaller, Task<SignatureRequest>> action) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            _ = await screens.GetAsync(id, kind, core, caller, cancellationToken);
            var request = await action(caller);
            await eventLogger.LogAsync(Entity, request.Id, $"{request.Number} {what} ({Display(request)})", EventAction.Updated, cancellationToken);
            return Results.Ok(Row(request));
        });

    private static Task<IResult> CreateSigningAsync(
        SaveSigningRequest r, HttpContext context, ScreenRequestService screens, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var created = await screens.CreateAsync(SignatureRequestKinds.Signing, Command(r, r.Send ?? true), caller, cancellationToken);
            await eventLogger.LogAsync(Entity, created.Request.Id, $"{created.Request.Number} {created.Request.Title} ({Display(created.Request)})", EventAction.Created, cancellationToken);
            return Results.Created($"/api/signature-engine/signing-requests/{created.Request.Id}", new { created.Request, Summary = Row(created.Request), created.Warnings });
        });

    private static Task<IResult> UpdateSigningAsync(
        string id, SaveSigningRequest r, HttpContext context, ScreenRequestService screens, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var updated = await screens.UpdateDraftAsync(id, Command(r, r.Send == true), caller, cancellationToken);
            await eventLogger.LogAsync(Entity, updated.Request.Id, $"{updated.Request.Number} {updated.Request.Title} ({Display(updated.Request)})", EventAction.Updated, cancellationToken);
            return Results.Ok(new { updated.Request, Summary = Row(updated.Request), updated.Warnings });
        });

    private static Task<IResult> CreateApprovalAsync(
        SaveApprovalRequest r, HttpContext context, ScreenRequestService screens, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var approver = SignatureText.Clean(r.Approver, 200);
            var role = string.Equals(SignatureText.Clean(r.ApproverType), SignerTypes.Role, StringComparison.OrdinalIgnoreCase);
            List<SignerEntry> signers = approver is null ? [] : [role ? new SignerEntry(Type: SignerTypes.Role, Principal: approver) : approver.Contains('@')
                ? new SignerEntry(Email: approver) : new SignerEntry(Principal: approver)];
            var command = new ScreenRequestCommand(r.Title, r.Module, r.Workflow, r.DocumentId, null, Related(r.RelatedRecord, r.Record), signers, r.Message, r.DueDate,
                r.CompletionStampCode);
            var created = await screens.CreateAsync(SignatureRequestKinds.Approval, command, caller, cancellationToken);
            await eventLogger.LogAsync(Entity, created.Request.Id, $"{created.Request.Number} {created.Request.Title} submitted for approval", EventAction.Created, cancellationToken);
            return Results.Created($"/api/signature-engine/approval-requests/{created.Request.Id}", new { created.Request, Summary = Row(created.Request), created.Warnings });
        });

    public static ScreenRequestCommand Command(SaveSigningRequest r, bool send) =>
        new(r.Title, r.Module, r.Workflow, r.DocumentId, r.Document, Related(r), r.Signers, r.Message, r.DueAt, r.CompletionStampCode, send);

    public static RelatedRecordInput? Related(SaveSigningRequest r) => Related(r.RelatedRecord, r.Record);

    private static RelatedRecordInput? Related(string? text, RelatedRecordInput? record) =>
        record ?? (SignatureText.Clean(text, 200) is { } display ? new RelatedRecordInput(Display: display) : null);

    private static Task<IResult> OptionsAsync(
        string kind, HttpContext context, SigningWorkflowRepository workflows, DocumentEngineSettings documents, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller => Results.Ok(new
        {
            Modules = Modules(context, documents),
            Workflows = (await workflows.SearchAsync(caller.ClientId, kind, null, SigningWorkflowStatus.Active, null, cancellationToken))
                .Select(w => new { w.Id, w.Code, w.Name, w.Modules, Steps = w.Steps.Select(s => new { s.Order, s.Label, FilledBy = s.Principal is null ? "form" : s.Principal }), w.DueDays, w.CompletionStampCode, Mode = w.Mode ?? SigningModes.Sequential }),
            Statuses = kind == SignatureRequestKinds.Approval ? new[] { "Pending", "Approved", "Rejected", "Sent Back", "Cancelled" } : new[] { "Draft", "In Progress", "Completed", "Declined", "Voided" },
            Meanings = SignatureMeanings.All,
            SignerTypes = SignerTypes.All
        }));

    /// <summary>Modules to choose from: the configured list (SignatureEngine:Modules), else the Document Engine's record modules.</summary>
    private static IEnumerable<string> Modules(HttpContext context, DocumentEngineSettings documents)
    {
        var configured = context.RequestServices.GetRequiredService<IConfiguration>().GetSection("SignatureEngine:Modules").Get<string[]>();
        return configured is { Length: > 0 } ? configured : documents.LinkModules.Select(m => m.Module).Distinct(StringComparer.OrdinalIgnoreCase);
    }

    private static Task<IResult> SummaryAsync(
        string kind, string? module, HttpContext context, SignatureRequestRepository requests, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var counts = await requests.StatusCountsAsync(caller.ClientId, kind, SignatureText.Clean(module, 80), cancellationToken);
            long Of(params string[] statuses) => statuses.Sum(s => counts.GetValueOrDefault(s));
            var overdue = await requests.OverdueAsync(caller.ClientId, kind, cancellationToken);
            var hours = await requests.AverageHoursAsync(caller.ClientId, kind, SignatureText.Clean(module, 80), cancellationToken);
            return kind == SignatureRequestKinds.Approval
                ? Results.Ok(new
                {
                    TotalApprovalRequests = counts.Values.Sum() - Of(SignatureRequestStatus.Draft),
                    Approved = Of(SignatureRequestStatus.Completed),
                    Rejected = Of(SignatureRequestStatus.Declined),
                    Pending = Of(SignatureRequestStatus.Pending, SignatureRequestStatus.InProgress),
                    SentBack = Of(SignatureRequestStatus.SentBack),
                    Cancelled = Of(SignatureRequestStatus.Cancelled),
                    Overdue = overdue,
                    AverageHours = hours
                })
                : Results.Ok(new
                {
                    TotalEnvelopes = counts.Values.Sum(),
                    Completed = Of(SignatureRequestStatus.Completed),
                    InProgress = Of(SignatureRequestStatus.Pending, SignatureRequestStatus.InProgress),
                    Declined = Of(SignatureRequestStatus.Declined),
                    Voided = Of(SignatureRequestStatus.Cancelled),
                    Drafts = Of(SignatureRequestStatus.Draft),
                    Overdue = overdue,
                    AverageHours = hours
                });
        }, A360Actions.View);

    /// <param name="view">all (default with view permission), mine (waiting for me), sent (asked by me), involved.</param>
    private static Task<IResult> ListAsync(
        string kind, string? status, string? module, string? search, string? view, int? page, int? pageSize, HttpContext context, SignatureRequestRepository requests,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var query = Query(kind, status, module, search, view, caller);
            var (p, size, skip) = SignaturePaging.Of(page, pageSize);
            var total = await requests.CountAsync(query, cancellationToken);
            var found = await requests.SearchAsync(query with { Skip = skip, Limit = size }, cancellationToken);
            return Results.Ok(SignaturePaging.Page(found.Select(Row), total, p, size));
        });

    private static Task<IResult> ExportAsync(
        string kind, string? status, string? module, string? search, HttpContext context, SignatureRequestRepository requests, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var found = await requests.SearchAsync(Query(kind, status, module, search, "all", caller) with { Limit = 1000 }, cancellationToken);
            return kind == SignatureRequestKinds.Approval
                ? SignatureCsv.File("approval-requests", ["Request ID", "Title / Document", "Module", "Workflow", "Approver", "Due", "Status", "Requested By", "Requested On", "Decided On"],
                    found.Select(r => new object?[] { r.Number, r.Title, r.Module, r.WorkflowName, Approver(r), r.DueAt, Display(r), r.RequestedBy, r.CreatedAt, r.ClosedAt }))
                : SignatureCsv.File("signing-requests", ["Request ID", "Title", "Module", "Document", "Related Record", "Workflow", "Signers", "Signed", "Status", "Created By", "Created On", "Completed On"],
                    found.Select(r => new object?[]
                    {
                        r.Number, r.Title, r.Module, r.DocumentName ?? r.Subject.Title, r.RelatedRecord?.Display, r.WorkflowName, string.Join("; ", r.Signers.OrderBy(s => s.Order).Select(s => s.Name)),
                        $"{r.Signers.Count(s => s.Status == RequestSignerStatus.Signed)}/{r.Signers.Count}", Display(r), r.CreatedBy, r.CreatedAt,
                        r.Status == SignatureRequestStatus.Completed ? r.ClosedAt : null
                    }));
        }, A360Actions.View);

    /// <summary>The details panel: request, signers in order, signatures (the "Signed by" blocks), the stamp, the document preview link and history.</summary>
    private static Task<IResult> DetailsAsync(
        string kind, string id, HttpContext context, ScreenRequestService screens, SignatureRequestService core, ElectronicSignatureRepository signatures,
        StampImpressionRepository impressions, StampDesignRepository stamps, DocumentVersionRepository versions, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var request = await screens.GetAsync(id, kind, core, caller, cancellationToken);
            var ids = request.Signers.Select(s => s.SignatureId).OfType<string>().ToHashSet();
            var signed = ids.Count == 0 ? [] : (await signatures.ForSubjectAsync(request.ClientId, SignatureSubjects.Query(request.Subject), cancellationToken)).Where(s => ids.Contains(s.Id)).ToList();
            var impression = request.CompletionImpressionId is { } impressionId ? await impressions.GetVisibleAsync(impressionId, request.ClientId, cancellationToken) : null;
            var stamp = request.CompletionStampCode is { } code ? await stamps.GetByCodeAsync(code, request.ClientId, cancellationToken) : null;
            var file = request.Subject is { Kind: SignatureSubjectKinds.Document, DocumentId: { } documentId }
                ? await versions.GetAsync(documentId, request.Subject.DocumentVersion ?? 0, cancellationToken) : null;
            var keys = caller.Actor.AssigneeKeys;
            var mine = SignatureRequestService.IsRequester(request, caller);
            var open = SignatureRequestStatus.Open.Contains(request.Status);
            return Results.Ok(new
            {
                Details = Row(request),
                Request = request,
                Signers = request.Signers.OrderBy(s => s.Order).Select(s => new
                {
                    s.Order, s.Name, s.Email, s.Type, s.RoleLabel, s.Meaning, s.Status, s.ActedBy, s.ActedAt, s.Reason, s.FromWorkflow,
                    MyTurn = open && s.Status == RequestSignerStatus.Pending && s.Keys.Intersect(keys, StringComparer.OrdinalIgnoreCase).Any(),
                    Signature = signed.FirstOrDefault(x => x.Id == s.SignatureId) is { } sig
                        ? new { sig.Id, sig.Number, sig.Signer, sig.SignedAt, sig.Meaning, ImageUrl = $"/api/signature-engine/signatures/{sig.Id}/image" }
                        : null
                }),
                MyTurn = request.Signers.Any(s => s.Status == RequestSignerStatus.Pending && s.Keys.Intersect(keys, StringComparer.OrdinalIgnoreCase).Any()),
                DocumentPreviewUrl = request.Subject.Kind == SignatureSubjectKinds.Document ? $"/api/signature-engine/approvals/{request.Id}/document?inline=true" : null,
                // The faded stamp of the preview (before completion) and the stamp put on (after).
                Stamp = stamp is null ? null : new { stamp.Id, stamp.Code, stamp.Name, stamp.Text, stamp.Color, stamp.BorderColor, stamp.BorderStyle, stamp.Font, stamp.FontSize, stamp.StampKind, PreviewUrl = $"/api/signature-engine/stamps/{stamp.Id}/preview" },
                AppliedStamp = impression is null ? null : new { impression.Id, impression.Number, impression.AppliedAt, SvgUrl = $"/api/signature-engine/stamp-impressions/{impression.Id}/svg" },
                File = file is null ? null : new { Name = file.FileName, file.Size },
                CanRemind = open && (mine || caller.Actor.FullAccess),
                CanCancel = (open || request.Status == SignatureRequestStatus.SentBack) && (mine || caller.Allows(A360Actions.Delete)),
                CanResubmit = request.Status == SignatureRequestStatus.SentBack && mine,
                CanSendDraft = request.Status == SignatureRequestStatus.Draft && caller.Allows(A360Actions.Create) && (mine || caller.Allows(A360Actions.Delete) || caller.Actor.FullAccess),
                request.History
            });
        });

    private static SignatureRequestQuery Query(string kind, string? status, string? module, string? search, string? view, PlatformCaller caller)
    {
        var query = new SignatureRequestQuery(caller.ClientId, Kind: kind, Module: SignatureText.Clean(module, 80), Search: SignatureText.Clean(search, 100),
            Statuses: Statuses(kind, status));
        var keys = caller.Actor.AssigneeKeys;
        return (SignatureText.Clean(view)?.ToLowerInvariant() ?? (caller.Allows(A360Actions.View) ? "all" : "involved")) switch
        {
            "mine" => query with { PendingFor = keys, OpenOnly = true },
            "sent" => query with { RequestedBy = keys },
            "all" when caller.Allows(A360Actions.View) => query,
            _ => query with { Involving = keys }
        };
    }

    /// <summary>Statuses as the screens name them → stored statuses.</summary>
    private static string[]? Statuses(string kind, string? status)
    {
        var s = SignatureText.Clean(status)?.Replace(" ", "").ToLowerInvariant();
        return s switch
        {
            null or "all" or "allstatus" => null,
            "draft" => [SignatureRequestStatus.Draft],
            "inprogress" or "pending" or "sent" or "open" => [SignatureRequestStatus.Pending, SignatureRequestStatus.InProgress],
            "completed" or "approved" => [SignatureRequestStatus.Completed],
            "sentback" => [SignatureRequestStatus.SentBack],
            "declined" or "rejected" => [SignatureRequestStatus.Declined],
            "voided" or "cancelled" or "canceled" => [SignatureRequestStatus.Cancelled],
            _ => throw PlatformException.Invalid($"Unknown status {status}")
        };
    }

    /// <summary>The status as the screen shows it.</summary>
    public static string Display(SignatureRequest r) => r.Kind == SignatureRequestKinds.Approval
        ? r.Status switch
        {
            SignatureRequestStatus.Completed => "Approved",
            SignatureRequestStatus.Declined => "Rejected",
            SignatureRequestStatus.Cancelled => "Cancelled",
            SignatureRequestStatus.SentBack => "Sent Back",
            SignatureRequestStatus.Draft => "Draft",
            _ => "Pending"
        }
        : r.Status switch
        {
            SignatureRequestStatus.Pending or SignatureRequestStatus.InProgress => "In Progress",
            SignatureRequestStatus.Cancelled => "Voided",
            _ => r.Status ?? "Draft"
        };

    private static string? Approver(SignatureRequest r) => r.Signers.FirstOrDefault(s => !s.FromWorkflow)?.Name ?? r.Signers.FirstOrDefault()?.Name;

    /// <summary>A row of the lists (and the top of the details panel).</summary>
    public static object Row(SignatureRequest r) => new
    {
        r.Id,
        RequestId = r.Number,
        r.Kind,
        r.Title,
        r.Module,
        Document = r.DocumentName ?? r.Subject?.Title,
        r.Subject?.DocumentId,
        RelatedRecord = r.RelatedRecord?.Display,
        Workflow = r.WorkflowName,
        Status = Display(r),
        StoredStatus = r.Status,
        Approver = r.Kind == SignatureRequestKinds.Approval ? Approver(r) : null,
        Signers = r.Signers.OrderBy(s => s.Order).Select(s => new { s.Order, s.Name, s.Email, s.RoleLabel, s.Status }),
        Signed = $"{r.Signers.Count(s => s.Status == RequestSignerStatus.Signed)}/{r.Signers.Count}",
        r.DueAt,
        Overdue = r.DueAt < DateTime.UtcNow && SignatureRequestStatus.Open.Contains(r.Status),
        CreatedBy = r.RequestedBy,
        CreatedOn = r.CreatedAt,
        r.SentAt,
        CompletedOn = r.Status == SignatureRequestStatus.Completed ? r.ClosedAt : null
    };
}
