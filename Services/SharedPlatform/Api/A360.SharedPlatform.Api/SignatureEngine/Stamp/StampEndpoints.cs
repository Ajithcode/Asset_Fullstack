using System.Text.RegularExpressions;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;

namespace A360.SharedPlatform.Api.SignatureEngine.Stamp;

/// <summary>
/// A stamp design. New Stamp form: Name, Category, StampType (Text or Image; ImageData = PNG base64 / data URL), Text,
/// TextColor (same as Color), BorderColor, BorderStyle, Font, FontSize, IncludeSignerName, IncludeDateTime.
/// </summary>
public sealed record SaveStampRequest(
    string? Code, string? Name, string? Type, string? Status, string? Text, string? SubText, string? RingText, string? Shape, string? Color,
    bool? DoubleBorder, int? Rotation, List<string>? AllowedUsers, List<string>? AllowedRoles,
    string? Category = null, string? StampType = null, string? ImageData = null, string? TextColor = null, string? BorderColor = null, string? BorderStyle = null,
    string? Font = null, int? FontSize = null, bool? IncludeSignerName = null, bool? IncludeDateTime = null);

/// <summary>Library row checkboxes: Activate, Deactivate or Delete the chosen stamps.</summary>
public sealed record BulkStampRequest(List<string>? Ids, string? Action);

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
        group.MapGet("/options", () => Results.Ok(new
            {
                Types = StampTypes.All, Categories = StampCategories.All, StampTypes = StampKinds.All, Shapes = StampShapes.All, BorderStyles = StampBorderStyles.All,
                Fonts = StampFonts.All, FontSizes = new[] { 12, 14, 16, 18, 20, 22, 24, 26, 28, 32, 36, 40, 48, 56, 64, 72 }, Statuses = StampDesignStatus.All, StampService.Tokens
            }))
            .WithName("GetStampOptions");
        group.MapGet("/summary", SummaryAsync).WithName("GetStampSummary");
        group.MapGet("/export", ExportAsync).WithName("ExportStamps");
        group.MapPost("/bulk", BulkAsync).WithName("BulkUpdateStamps");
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

    /// <summary>The Stamp Library; with page / pageSize a page ({Items, Total, …}), otherwise every match. Each with its use count and last use.</summary>
    private static Task<IResult> SearchAsync(
        string? type, string? category, string? status, string? search, int? page, int? pageSize, HttpContext context, StampDesignRepository stamps,
        StampImpressionRepository impressions, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var all = category is not null && category.StartsWith("All", StringComparison.OrdinalIgnoreCase) ? null : category;
            var found = await stamps.SearchAsync(caller.ClientId, type, status, search, cancellationToken, all);
            var usage = await impressions.UsageAsync(caller.ClientId, cancellationToken);
            var rows = found.Select(s => new
            {
                Stamp = s, CanApply = StampService.CanApply(s, caller), Shared = s.ClientId is null,
                Used = usage.TryGetValue(s.Id, out var u) ? u.Count : 0, LastUsedAt = usage.TryGetValue(s.Id, out var l) ? l.LastUsedAt : (DateTime?)null,
                PreviewUrl = $"/api/signature-engine/stamps/{s.Id}/preview",
                CanChange = s.ClientId == caller.ClientId || caller.Actor.FullAccess
            }).ToList();
            if (page is null && pageSize is null) return Results.Ok(rows);
            var (p, size, skip) = SignaturePaging.Of(page, pageSize);
            return Results.Ok(SignaturePaging.Page(rows.Skip(skip).Take(size), rows.Count, p, size));
        });

    /// <summary>The cards: Total Stamps, Active Stamps, Used (This Month), Documents Stamped, Last Used.</summary>
    private static Task<IResult> SummaryAsync(
        HttpContext context, StampDesignRepository stamps, StampImpressionRepository impressions, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var all = await stamps.SearchAsync(caller.ClientId, null, null, null, cancellationToken);
            var now = DateTime.UtcNow;
            var (used, stamped, last) = await impressions.FiguresAsync(caller.ClientId, new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc), cancellationToken);
            return Results.Ok(new
            {
                TotalStamps = all.Count,
                ActiveStamps = all.Count(s => s.Status == StampDesignStatus.Active),
                UsedThisMonth = used,
                DocumentsStamped = stamped,
                LastUsedAt = last
            });
        }, A360Actions.View);

    private static Task<IResult> ExportAsync(
        string? category, string? status, string? search, HttpContext context, StampDesignRepository stamps, StampImpressionRepository impressions,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var all = category is not null && category.StartsWith("All", StringComparison.OrdinalIgnoreCase) ? null : category;
            var found = await stamps.SearchAsync(caller.ClientId, null, status, search, cancellationToken, all);
            var usage = await impressions.UsageAsync(caller.ClientId, cancellationToken);
            return SignatureCsv.File("stamps", ["Code", "Stamp Name", "Text", "Category", "Stamp Type", "Status", "Shared", "Used", "Last Used", "Updated By", "Updated At"],
                found.Select(s => new object?[]
                {
                    s.Code, s.Name, s.Text, s.Category ?? s.Type, s.StampKind ?? StampKinds.Text, s.Status, s.ClientId is null ? "Yes" : "No",
                    usage.TryGetValue(s.Id, out var u) ? u.Count : 0, usage.TryGetValue(s.Id, out var l) ? l.LastUsedAt : null, s.UpdatedBy, s.UpdatedAt
                }));
        }, A360Actions.View);

    private static Task<IResult> BulkAsync(
        BulkStampRequest request, HttpContext context, StampService service, StampDesignRepository stamps, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var action = SignatureText.Clean(request.Action)?.ToLowerInvariant();
            if (action is not ("activate" or "deactivate" or "delete")) throw PlatformException.Invalid("Action is Activate, Deactivate or Delete");
            if (!caller.Allows(action == "delete" ? A360Actions.Delete : A360Actions.Edit)) throw PlatformException.Forbidden($"Your role doesn't allow you to {action} stamps");
            var ids = (request.Ids ?? []).Select(i => SignatureText.Clean(i, 100)).OfType<string>().Distinct().ToList();
            if (ids.Count is 0 or > 200) throw PlatformException.Invalid("Choose 1 to 200 stamps");
            var done = new List<string>();
            var failed = new List<object>();
            foreach (var id in ids)
            {
                try
                {
                    var stamp = await Own(service, id, caller, cancellationToken);
                    stamp.Status = action == "activate" ? StampDesignStatus.Active : StampDesignStatus.Inactive;
                    stamp.IsDeleted = action == "delete";
                    stamp.UpdatedAt = DateTime.UtcNow;
                    stamp.UpdatedBy = caller.Actor.Name;
                    await stamps.UpdateAsync(stamp.Id, stamp, cancellationToken);
                    await eventLogger.LogAsync(Entity, stamp.Id, $"{stamp.Code} {action}d", action == "delete" ? EventAction.Deleted : EventAction.Updated, cancellationToken);
                    done.Add(stamp.Id);
                }
                catch (PlatformException refusal)
                {
                    failed.Add(new { Id = id, Error = refusal.Message });
                }
            }

            return Results.Ok(new { Done = done, Failed = failed });
        });

    /// <summary>Draws a design that isn't saved yet.</summary>
    /// <summary>The Preview box: draws a design that isn't saved yet, with the caller's name and now for the signer / date lines.</summary>
    private static Task<IResult> PreviewDraftAsync(
        SaveStampRequest r, HttpContext context, ICurrentUserAccessor currentUser, ICallerAccessProvider access, SignatureEngineSettings settings,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, caller =>
        {
            var shape = StampShapes.All.FirstOrDefault(s => s.Equals(r.Shape, StringComparison.OrdinalIgnoreCase)) ?? StampShapes.Rectangle;
            bool Hex(string? value) => Regex.IsMatch(value ?? "", "^#[0-9A-Fa-f]{6}$");
            var color = Hex(r.TextColor ?? r.Color) ? (r.TextColor ?? r.Color)! : "#1E7B34";
            string? Short(string? text, int max) => SignatureText.Clean(text, max);
            var now = DateTime.UtcNow;
            var sub = (Short(r.SubText, 130) ?? StampService.AutoSubText(r.IncludeSignerName == true, r.IncludeDateTime == true))?
                .Replace("{USER}", caller.Actor.Name, StringComparison.OrdinalIgnoreCase)
                .Replace("{DATE}", now.ToString("dd MMM yyyy", System.Globalization.CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase)
                .Replace("{TIME}", now.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase);
            var image = (r.StampType ?? "").StartsWith("Image", StringComparison.OrdinalIgnoreCase) ? SignatureText.Png(r.ImageData, settings.MaxImageKb, "The stamp picture") : null;
            var look = new StampLook(Hex(r.BorderColor) ? r.BorderColor : null, StampBorderStyles.All.FirstOrDefault(b => b.Equals(r.BorderStyle, StringComparison.OrdinalIgnoreCase)),
                r.Font, r.FontSize is { } size ? Math.Clamp(size, 12, 72) : null, image);
            var svg = StampRenderer.Svg(Short(r.Text, 30) ?? (image is null ? "STAMP" : Short(r.Name, 30) ?? "STAMP"), sub,
                shape == StampShapes.Circle ? Short(r.RingText, 40) : null, shape, color, r.DoubleBorder == true, Math.Clamp(r.Rotation ?? 0, -30, 30), look);
            return Task.FromResult(SignatureHttp.Svg(context, svg));
        });

    private static Task<IResult> GetAsync(
        string id, HttpContext context, StampService service, StampImpressionRepository impressions, StampImageRepository images, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var stamp = await service.FindAsync(id, null, caller, cancellationToken);
            var recent = caller.Allows(A360Actions.View) ? await impressions.ForStampAsync(stamp.Id, 20, cancellationToken) : [];
            return Results.Ok(new { Stamp = stamp, CanApply = StampService.CanApply(stamp, caller), Recent = recent,
                // The picture of an image stamp, for the editor and for duplicating.
                ImageData = stamp.StampKind == StampKinds.Image && await images.GetAsync(stamp.ImageSha256, cancellationToken) is { } png ? "data:image/png;base64," + Convert.ToBase64String(png) : null
            });
        });

    /// <param name="sample">true: fill the signer / date lines with the caller and now (else [USER], [DATE] …).</param>
    private static Task<IResult> PreviewAsync(
        string id, bool? sample, HttpContext context, StampService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            SignatureHttp.Svg(context, await service.SvgAsync(await service.FindAsync(id, null, caller, cancellationToken), sample == true ? caller.Actor.Name : null, cancellationToken)));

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
        ApplyStampRequest r, HttpContext context, StampService service, SignedCopyService copies, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var subject = new SubjectInput(r.DocumentId, r.Module, r.RecordType, r.RecordId, r.Reference, r.Title, r.Content, r.ContentHash);
            if (r.DocumentId is { Length: > 0 } documentId && r.Page is <= 10000 and > 1) await copies.CheckPageAsync(documentId, r.Page.Value, caller, cancellationToken);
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
            SignatureHttp.Svg(context, await service.SvgAsync(await service.GetImpressionAsync(id, caller, cancellationToken), cancellationToken)));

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
        new(r.Code, r.Name, r.Type, r.Status, r.Text, r.SubText, r.RingText, r.Shape, r.TextColor ?? r.Color, r.DoubleBorder, r.Rotation, r.AllowedUsers, r.AllowedRoles,
            r.Category, r.StampType, r.ImageData, r.BorderColor, r.BorderStyle, r.Font, r.FontSize, r.IncludeSignerName, r.IncludeDateTime);
}
