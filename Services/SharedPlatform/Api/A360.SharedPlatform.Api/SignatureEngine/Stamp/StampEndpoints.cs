using System.Text.RegularExpressions;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;

namespace A360.SharedPlatform.Api.SignatureEngine.Stamp;

public sealed record SaveStampRequest(
    string? Code, string? Name, string? Type, string? Status, string? Text, string? SubText, string? RingText, string? Shape, string? Color,
    bool? DoubleBorder, int? Rotation, List<string>? AllowedUsers, List<string>? AllowedRoles);

public sealed record ApplyStampRequest(
    string? StampId, string? StampCode, string? DocumentId, string? Module, string? RecordType, string? RecordId, string? Reference, string? Title,
    string? Content, string? ContentHash, int? Page, double? X, double? Y, string? Comment);

/// <summary>Stamp: stamp designs and previews (Shared Platform Services permissions), applying stamps, and impressions (SVG, check, revoke).</summary>
public static class StampEndpoints
{
    private const string Entity = "Stamp";
    private const string ImpressionEntity = "StampImpression";

    public static void MapStampEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/signature-engine/stamps").WithTags("Signature Engine · Stamp");
        group.MapGet("", SearchAsync).WithName("GetStamps");
        group.MapGet("/options", () => Results.Ok(new { Types = StampTypes.All, Shapes = StampShapes.All, Statuses = StampDesignStatus.All, StampService.Tokens }))
            .WithName("GetStampOptions");
        group.MapPost("/preview", PreviewDraftAsync).WithName("PreviewStampDesign");
        group.MapGet("/{id}", GetAsync).WithName("GetStamp");
        group.MapGet("/{id}/preview", PreviewAsync).WithName("PreviewStamp");
        group.MapPost("", CreateAsync).WithName("CreateStamp");
        group.MapPut("/{id}", UpdateAsync).WithName("UpdateStamp");
        group.MapDelete("/{id}", DeleteAsync).WithName("DeleteStamp");
        group.MapPost("/apply", ApplyAsync).WithName("ApplyStamp");

        var impressions = routes.MapGroup("/api/signature-engine/stamp-impressions").WithTags("Signature Engine · Stamp");
        impressions.MapGet("", ImpressionsAsync).WithName("GetStampImpressions");
        impressions.MapGet("/{id}", ImpressionAsync).WithName("GetStampImpression");
        impressions.MapGet("/{id}/svg", ImpressionSvgAsync).WithName("GetStampImpressionSvg");
        impressions.MapGet("/{id}/verify", VerifyAsync).WithName("VerifyStampImpression");
        impressions.MapPost("/{id}/revoke", RevokeAsync).WithName("RevokeStampImpression");
    }

    private static Task<IResult> SearchAsync(
        string? type, string? status, string? search, HttpContext context, StampDesignRepository stamps, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var found = await stamps.SearchAsync(caller.ClientId, type, status, search, cancellationToken);
            return Results.Ok(found.Select(s => new { Stamp = s, CanApply = StampService.CanApply(s, caller) }));
        });

    /// <summary>Draws a design that isn't saved yet.</summary>
    private static Task<IResult> PreviewDraftAsync(
        SaveStampRequest r, HttpContext context, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, _ =>
        {
            var shape = StampShapes.All.FirstOrDefault(s => s.Equals(r.Shape, StringComparison.OrdinalIgnoreCase)) ?? StampShapes.Rectangle;
            var color = Regex.IsMatch(r.Color ?? "", "^#[0-9A-Fa-f]{6}$") ? r.Color! : "#1E7B34";
            string? Short(string? text, int max) => SignatureText.Clean(text, max);
            var svg = StampRenderer.Svg(Short(r.Text, 30) ?? "STAMP", Short(r.SubText, 60), shape == StampShapes.Circle ? Short(r.RingText, 40) : null, shape, color,
                r.DoubleBorder == true, Math.Clamp(r.Rotation ?? 0, -30, 30));
            return Task.FromResult(SignatureHttp.Svg(context, svg));
        });

    private static Task<IResult> GetAsync(
        string id, HttpContext context, StampService service, StampImpressionRepository impressions, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var stamp = await service.FindAsync(id, null, caller, cancellationToken);
            var recent = caller.Allows(A360Actions.View) ? await impressions.ForStampAsync(stamp.Id, 20, cancellationToken) : [];
            return Results.Ok(new { Stamp = stamp, CanApply = StampService.CanApply(stamp, caller), Recent = recent });
        });

    private static Task<IResult> PreviewAsync(
        string id, HttpContext context, StampService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            SignatureHttp.Svg(context, StampService.Svg(await service.FindAsync(id, null, caller, cancellationToken))));

    private static Task<IResult> CreateAsync(
        SaveStampRequest r, HttpContext context, StampService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var draft = new StampDesign { ClientId = caller.ClientId, TenantId = caller.TenantId, Status = StampDesignStatus.Active };
            var stamp = await service.SaveAsync(draft, Command(r), caller, cancellationToken);
            await eventLogger.LogAsync(Entity, stamp.Id, $"{stamp.Code} {stamp.Name}", EventAction.Created, cancellationToken);
            return Results.Created($"/api/signature-engine/stamps/{stamp.Id}", stamp);
        }, A360Actions.Create);

    private static Task<IResult> UpdateAsync(
        string id, SaveStampRequest r, HttpContext context, StampService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var stamp = await Own(service, id, caller, cancellationToken);
            stamp = await service.SaveAsync(stamp, Command(r), caller, cancellationToken);
            await eventLogger.LogAsync(Entity, stamp.Id, $"{stamp.Code} {stamp.Name}", EventAction.Updated, cancellationToken);
            return Results.Ok(stamp);
        }, A360Actions.Edit);

    /// <summary>Soft delete: impressions keep their copy of the design and stay checkable.</summary>
    private static Task<IResult> DeleteAsync(
        string id, HttpContext context, StampService service, StampDesignRepository stamps, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var stamp = await Own(service, id, caller, cancellationToken);
            stamp.IsDeleted = true;
            stamp.Status = StampDesignStatus.Inactive;
            stamp.UpdatedAt = DateTime.UtcNow;
            stamp.UpdatedBy = caller.Actor.Name;
            await stamps.UpdateAsync(stamp.Id, stamp, cancellationToken);
            await eventLogger.LogAsync(Entity, stamp.Id, $"{stamp.Code} {stamp.Name}", EventAction.Deleted, cancellationToken);
            return Results.NoContent();
        }, A360Actions.Delete);

    private static Task<IResult> ApplyAsync(
        ApplyStampRequest r, HttpContext context, StampService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var subject = new SubjectInput(r.DocumentId, r.Module, r.RecordType, r.RecordId, r.Reference, r.Title, r.Content, r.ContentHash);
            var impression = await service.ApplyAsync(new ApplyStampCommand(r.StampId, r.StampCode, subject, r.Page, r.X, r.Y, r.Comment), caller, cancellationToken);
            await eventLogger.LogAsync(ImpressionEntity, impression.Id,
                $"{impression.Number} {impression.StampCode} on {impression.Subject.Reference ?? impression.Subject.RecordId}", EventAction.Created, cancellationToken);
            return Results.Ok(impression);
        });

    private static Task<IResult> ImpressionsAsync(
        string? documentId, string? module, string? recordType, string? recordId, HttpContext context, StampService service, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(await service.ForSubjectAsync(SignatureHttp.Subject(documentId, module, recordType, recordId), caller, cancellationToken)));

    private static Task<IResult> ImpressionAsync(
        string id, HttpContext context, StampService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller => Results.Ok(await service.GetImpressionAsync(id, caller, cancellationToken)));

    private static Task<IResult> ImpressionSvgAsync(
        string id, HttpContext context, StampService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            SignatureHttp.Svg(context, StampService.Svg(await service.GetImpressionAsync(id, caller, cancellationToken))));

    private static Task<IResult> VerifyAsync(
        string id, HttpContext context, StampService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller => Results.Ok(await service.VerifyAsync(id, caller, cancellationToken)));

    private static Task<IResult> RevokeAsync(
        string id, RevokeRequest r, HttpContext context, StampService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var impression = await service.RevokeAsync(id, r.Reason, caller, cancellationToken);
            await eventLogger.LogAsync(ImpressionEntity, impression.Id, $"{impression.Number} revoked: {impression.RevokeReason}", EventAction.Updated, cancellationToken);
            return Results.Ok(impression);
        });

    private static async Task<StampDesign> Own(StampService service, string id, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var stamp = await service.FindAsync(id, null, caller, cancellationToken);
        return stamp.ClientId == caller.ClientId || caller.Actor.FullAccess
            ? stamp
            : throw PlatformException.Forbidden("Shared stamps are changed by an administrator");
    }

    private static SaveStampCommand Command(SaveStampRequest r) =>
        new(r.Code, r.Name, r.Type, r.Status, r.Text, r.SubText, r.RingText, r.Shape, r.Color, r.DoubleBorder, r.Rotation, r.AllowedUsers, r.AllowedRoles);
}
