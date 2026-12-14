using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;

namespace A360.SharedPlatform.Api.SignatureEngine.Approval;

public sealed record CreateSignatureRequestRequest(
    string? Title, string? Message, string? DocumentId, string? Module, string? RecordType, string? RecordId, string? Reference, string? RecordTitle,
    string? Content, string? ContentHash, List<SignerInput>? Signers, DateTime? DueAt, string? CompletionStampCode, string? Link);

public sealed record SignatureRequestAction(string? Reason);

/// <summary>Approval: signature requests (sign-off in order), signing / declining them, cancelling and reminding.</summary>
public static class ApprovalEndpoints
{
    private const string Entity = "SignatureRequest";

    public static void MapApprovalEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/signature-engine/approvals").WithTags("Signature Engine · Approval");
        group.MapGet("/options", () => Results.Ok(new
        {
            Statuses = SignatureRequestStatus.All, SignerTypes = SignerTypes.All, Meanings = SignatureMeanings.All, Views = new[] { "mine", "sent", "involved", "all" }
        })).WithName("GetSignatureRequestOptions");
        group.MapGet("", SearchAsync).WithName("GetSignatureRequests");
        group.MapGet("/{id}", GetAsync).WithName("GetSignatureRequest");
        group.MapPost("", CreateAsync).WithName("CreateSignatureRequest");
        group.MapGet("/{id}/document", DocumentAsync).WithName("GetSignatureRequestDocument");
        group.MapPost("/{id}/sign", (string id, SignatureRequestAction? r, HttpContext c, SignatureRequestService s, ICurrentUserAccessor u, ICallerAccessProvider a,
            IEventLogger log, CancellationToken t) => Act(c, u, a, log, t, "signed", caller => s.SignAsync(id, r?.Reason, SignatureHttp.Where(c), caller, t)))
            .WithName("SignSignatureRequest");
        group.MapPost("/{id}/decline", (string id, SignatureRequestAction r, HttpContext c, SignatureRequestService s, ICurrentUserAccessor u, ICallerAccessProvider a,
            IEventLogger log, CancellationToken t) => Act(c, u, a, log, t, "declined", caller => s.DeclineAsync(id, r.Reason, caller, t)))
            .WithName("DeclineSignatureRequest");
        group.MapPost("/{id}/cancel", (string id, SignatureRequestAction? r, HttpContext c, SignatureRequestService s, ICurrentUserAccessor u, ICallerAccessProvider a,
            IEventLogger log, CancellationToken t) => Act(c, u, a, log, t, "cancelled", caller => s.CancelAsync(id, r?.Reason, caller, t)))
            .WithName("CancelSignatureRequest");
        group.MapPost("/{id}/remind", (string id, HttpContext c, SignatureRequestService s, ICurrentUserAccessor u, ICallerAccessProvider a, IEventLogger log,
            CancellationToken t) => Act(c, u, a, log, t, "reminded", caller => s.RemindAsync(id, caller, t)))
            .WithName("RemindSignatureRequest");
    }

    /// <summary>view: mine (waiting for me), sent, involved (default), all (view permission).</summary>
    private static Task<IResult> SearchAsync(
        string? view, string? status, bool? open, string? documentId, string? module, string? recordType, string? recordId, string? search, int? limit,
        HttpContext context, SignatureRequestService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var subject = new SubjectQuery(documentId, null, module, recordType, recordId);
            return Results.Ok(await service.SearchAsync(view, status, open == true, subject.IsEmpty ? null : subject, search, limit ?? 200, caller, cancellationToken));
        });

    private static Task<IResult> GetAsync(
        string id, HttpContext context, SignatureRequestService service, ElectronicSignatureRepository signatures, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var request = await service.GetAsync(id, caller, cancellationToken);
            var ids = request.Signers.Select(x => x.SignatureId).OfType<string>().ToHashSet();
            var signed = ids.Count == 0
                ? []
                : (await signatures.ForSubjectAsync(request.ClientId, SignatureSubjects.Query(request.Subject), cancellationToken)).Where(x => ids.Contains(x.Id)).ToList();
            var keys = caller.Actor.AssigneeKeys;
            return Results.Ok(new
            {
                Request = request,
                MyTurn = request.Signers.Any(x => x.Status == RequestSignerStatus.Pending && x.Keys.Intersect(keys, StringComparer.OrdinalIgnoreCase).Any()),
                Overdue = request.DueAt < DateTime.UtcNow && SignatureRequestStatus.Open.Contains(request.Status),
                Signatures = signed
            });
        });

    /// <summary>The document version to sign (inline for PDFs and pictures with ?inline=true).</summary>
    private static Task<IResult> DocumentAsync(
        string id, bool? inline, HttpContext context, SignatureRequestService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var download = await service.OpenDocumentAsync(id, caller, cancellationToken);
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

    private static Task<IResult> CreateAsync(
        CreateSignatureRequestRequest r, HttpContext context, SignatureRequestService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var subject = new SubjectInput(r.DocumentId, r.Module, r.RecordType, r.RecordId, r.Reference, r.RecordTitle, r.Content, r.ContentHash);
            var created = await service.CreateAsync(
                new CreateSignatureRequestCommand(r.Title, r.Message, subject, r.Signers, r.DueAt, r.CompletionStampCode, r.Link), caller, cancellationToken);
            await eventLogger.LogAsync(Entity, created.Request.Id, $"{created.Request.Number} {created.Request.Title}", EventAction.Created, cancellationToken);
            return Results.Created($"/api/signature-engine/approvals/{created.Request.Id}", created);
        });

    private static Task<IResult> Act(
        HttpContext context, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken,
        string what, Func<PlatformCaller, Task<SignatureRequest>> action) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var request = await action(caller);
            await eventLogger.LogAsync(Entity, request.Id, $"{request.Number} {what} ({request.Status})", EventAction.Updated, cancellationToken);
            return Results.Ok(request);
        });
}
