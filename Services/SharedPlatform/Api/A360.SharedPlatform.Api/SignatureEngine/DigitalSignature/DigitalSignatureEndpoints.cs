using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;

namespace A360.SharedPlatform.Api.SignatureEngine.DigitalSignature;

public sealed record SignRequest(
    string? DocumentId, string? Module, string? RecordType, string? RecordId, string? Reference, string? Title, string? Content, string? ContentHash,
    string? Meaning, string? Reason);

public sealed record RevokeRequest(string? Reason);

public sealed record SaveProfileRequest(string? DisplayName, string? Initials, string? Designation, string? SignatureImage, string? InitialsImage, bool? ClearImages);

/// <summary>
/// Digital Signature: sign a document or record, list and check signatures, revoke one's own, one's signature profile
/// (name, initials, designation, signature picture), and everything on one subject. Signing needs only sign-in (and
/// View access to a document).
/// </summary>
public static class DigitalSignatureEndpoints
{
    private const string Entity = "Signature";

    public static void MapDigitalSignatureEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/signature-engine/signatures").WithTags("Signature Engine · Digital Signature");
        group.MapGet("/options", () => Results.Ok(new { Meanings = SignatureMeanings.All, SubjectKinds = SignatureSubjectKinds.All })).WithName("GetSignatureOptions");
        group.MapGet("", ListAsync).WithName("GetSignatures");
        group.MapGet("/mine", MineAsync).WithName("GetMySignatures");
        group.MapPost("", SignAsync).WithName("Sign");
        group.MapGet("/{id}", GetAsync).WithName("GetSignature");
        group.MapGet("/{id}/verify", VerifyAsync).WithName("VerifySignature");
        group.MapGet("/{id}/image", ImageAsync).WithName("GetSignatureImage");
        group.MapPost("/{id}/revoke", RevokeAsync).WithName("RevokeSignature");

        routes.MapGet("/api/signature-engine/subjects", SubjectAsync).WithTags("Signature Engine · Digital Signature").WithName("GetSubjectSignatures");

        var profile = routes.MapGroup("/api/signature-engine/profile").WithTags("Signature Engine · Digital Signature");
        profile.MapGet("", ProfileAsync).WithName("GetSignatureProfile");
        profile.MapPut("", SaveProfileAsync).WithName("SaveSignatureProfile");
        profile.MapGet("/image", ProfileImageAsync).WithName("GetSignatureProfileImage");
    }

    private static Task<IResult> ListAsync(
        string? documentId, string? module, string? recordType, string? recordId, HttpContext context, SignatureService service,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(await service.ForSubjectAsync(SignatureHttp.Subject(documentId, module, recordType, recordId), caller, cancellationToken)));

    private static Task<IResult> MineAsync(
        int? limit, HttpContext context, SignatureService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller => Results.Ok(await service.MineAsync(caller, limit ?? 100, cancellationToken)));

    private static Task<IResult> SignAsync(
        SignRequest request, HttpContext context, SignatureService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var subject = new SubjectInput(request.DocumentId, request.Module, request.RecordType, request.RecordId, request.Reference, request.Title,
                request.Content, request.ContentHash);
            var signature = await service.SignAsync(subject, request.Meaning, request.Reason, SignatureHttp.Where(context), caller, cancellationToken);
            await eventLogger.LogAsync(Entity, signature.Id, $"{signature.Number} {signature.Meaning} {signature.Subject.Reference ?? signature.Subject.RecordId}",
                EventAction.Created, cancellationToken);
            return Results.Ok(signature);
        });

    private static Task<IResult> GetAsync(
        string id, HttpContext context, SignatureService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller => Results.Ok(await service.GetAsync(id, caller, cancellationToken)));

    private static Task<IResult> VerifyAsync(
        string id, HttpContext context, SignatureService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller => Results.Ok(await service.VerifyAsync(id, caller, cancellationToken)));

    private static Task<IResult> ImageAsync(
        string id, HttpContext context, SignatureService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            SignatureHttp.Png(context, (await service.GetAsync(id, caller, cancellationToken)).Image));

    private static Task<IResult> RevokeAsync(
        string id, RevokeRequest request, HttpContext context, SignatureService service, SignatureRequestRepository requests, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var signature = await service.RevokeAsync(id, request.Reason, caller, requests, cancellationToken);
            await eventLogger.LogAsync(Entity, signature.Id, $"{signature.Number} revoked: {signature.RevokeReason}", EventAction.Updated, cancellationToken);
            return Results.Ok(signature);
        });

    /// <summary>Everything signed, stamped and asked on one subject (the "signatures" panel of a document or record).</summary>
    private static Task<IResult> SubjectAsync(
        string? documentId, string? module, string? recordType, string? recordId, HttpContext context, SignatureService service, StampService stamps,
        SignatureRequestService approvals, SignatureSubjects subjects, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var input = SignatureHttp.Subject(documentId, module, recordType, recordId);
            var subject = await subjects.ResolveAsync(input, caller, cancellationToken);
            var view = caller.Allows(A360Actions.View) ? "all" : "involved";
            return Results.Ok(new
            {
                Subject = subject,
                Signatures = await service.ForSubjectAsync(input, caller, cancellationToken),
                Stamps = await stamps.ForSubjectAsync(input, caller, cancellationToken),
                Requests = await approvals.SearchAsync(view, null, false, SignatureSubjects.Query(subject), null, 100, caller, cancellationToken)
            });
        });

    private static Task<IResult> ProfileAsync(
        HttpContext context, SignatureService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller => Results.Ok(Profile(await service.ProfileAsync(caller, cancellationToken))));

    private static Task<IResult> SaveProfileAsync(
        SaveProfileRequest request, HttpContext context, SignatureService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var command = new SaveProfileCommand(request.DisplayName, request.Initials, request.Designation, request.SignatureImage, request.InitialsImage,
                request.ClearImages == true);
            return Results.Ok(Profile(await service.SaveProfileAsync(command, caller, cancellationToken)));
        });

    private static Task<IResult> ProfileImageAsync(
        string? kind, HttpContext context, SignatureService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var mine = await service.ProfileAsync(caller, cancellationToken);
            return SignatureHttp.Png(context, string.Equals(kind, "initials", StringComparison.OrdinalIgnoreCase) ? mine.InitialsImage : mine.SignatureImage);
        });

    private static object Profile(SignatureProfile p) => new
    {
        p.DisplayName, p.Initials, p.Designation, HasSignatureImage = p.SignatureImage is not null, HasInitialsImage = p.InitialsImage is not null, p.UpdatedAt
    };
}
