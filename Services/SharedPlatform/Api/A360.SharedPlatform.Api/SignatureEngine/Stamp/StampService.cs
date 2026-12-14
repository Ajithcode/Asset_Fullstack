using System.Globalization;
using System.Text.RegularExpressions;
using A360.Security;

namespace A360.SharedPlatform.Api.SignatureEngine.Stamp;

public sealed record SaveStampCommand(
    string? Code, string? Name, string? Type, string? Status, string? Text, string? SubText, string? RingText, string? Shape, string? Color,
    bool? DoubleBorder, int? Rotation, List<string>? AllowedUsers, List<string>? AllowedRoles);

public sealed record ApplyStampCommand(string? StampId, string? StampCode, SubjectInput Subject, int? Page, double? X, double? Y, string? Comment);

/// <summary>
/// Stamp: stamp designs (Shared Platform Services create / edit / delete), who may use each, putting a stamp on a
/// document or record (sealed like a signature), drawing it as SVG, checking and revoking impressions.
/// </summary>
public sealed partial class StampService(
    StampDesignRepository stamps,
    StampImpressionRepository impressions,
    SignatureSubjects subjects,
    SignatureSeal seal,
    SignatureNumbers numbers,
    PlatformUsers users)
{
    public const string Tokens = "{DATE} {TIME} {USER} {REFERENCE} {NUMBER}";

    [GeneratedRegex("^#[0-9A-Fa-f]{6}$")]
    private static partial Regex HexColor();

    [GeneratedRegex(@"\{(DATE|TIME|USER|REFERENCE|NUMBER)\}", RegexOptions.IgnoreCase)]
    private static partial Regex Token();

    public async Task<StampDesign> SaveAsync(StampDesign stamp, SaveStampCommand command, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var errors = new List<string>();
        var code = SignatureText.Clean(command.Code, 100)?.ToUpperInvariant();
        if (code is not null && !Regex.IsMatch(code, "^[A-Z0-9_-]{1,40}$")) errors.Add("Code: letters, digits, - and _ (at most 40)");
        var name = SignatureText.Clean(command.Name, 200);
        if (name is null || name.Length > 100) errors.Add("A name is required (at most 100 characters)");
        var text = SignatureText.Clean(command.Text, 200);
        if (text is null || text.Length > 30) errors.Add("The stamp text is required (at most 30 characters), e.g. APPROVED");
        var sub = SignatureText.Clean(command.SubText, 200);
        if (sub is { Length: > 60 }) errors.Add($"The line under it is at most 60 characters (tokens {Tokens})");
        var ring = SignatureText.Clean(command.RingText, 200);
        if (ring is { Length: > 40 }) errors.Add("The ring text is at most 40 characters");
        var type = StampTypes.All.FirstOrDefault(t => t.Equals(SignatureText.Clean(command.Type) ?? stamp.Type, StringComparison.OrdinalIgnoreCase));
        if (type is null) errors.Add($"Type is one of {string.Join(", ", StampTypes.All)}");
        var shape = StampShapes.All.FirstOrDefault(s => s.Equals(SignatureText.Clean(command.Shape) ?? (type == StampTypes.CompanySeal ? StampShapes.Circle : stamp.Shape), StringComparison.OrdinalIgnoreCase));
        if (shape is null) errors.Add($"Shape is one of {string.Join(", ", StampShapes.All)}");
        if (ring is not null && shape != StampShapes.Circle) errors.Add("Ring text is for circle stamps");
        var color = SignatureText.Clean(command.Color) ?? stamp.Color;
        if (!HexColor().IsMatch(color)) errors.Add("Colour is #RRGGBB");
        var rotation = command.Rotation ?? stamp.Rotation;
        if (rotation is < -30 or > 30) errors.Add("Tilt is -30 to 30 degrees");
        var status = StampDesignStatus.All.FirstOrDefault(s => s.Equals(SignatureText.Clean(command.Status) ?? stamp.Status ?? StampDesignStatus.Active, StringComparison.OrdinalIgnoreCase));
        if (status is null) errors.Add("Status is Active or Inactive");
        if ((command.AllowedUsers?.Count ?? 0) + (command.AllowedRoles?.Count ?? 0) > 50) errors.Add("At most 50 users and roles; use roles");
        if (errors.Count > 0) throw PlatformException.Invalid(string.Join("; ", errors));

        var allowedUsers = new List<string>();
        var keys = new List<string>();
        foreach (var user in (command.AllowedUsers ?? []).Select(u => SignatureText.Clean(u, 200)).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var found = await users.FindAsync(user, cancellationToken) ?? throw PlatformException.Invalid($"No active user {user}");
            allowedUsers.Add(user);
            keys.AddRange(DocumentAccessPolicy.UserKeys([found.Key, found.UserId, found.UserName, found.Email]));
        }

        var roles = (command.AllowedRoles ?? []).Select(r => SignatureText.Clean(r, 120)).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        keys.AddRange(roles.Select(r => "role:" + r.ToLowerInvariant()));

        if (code is not null && await stamps.CodeTakenAsync(code, stamp.ClientId, stamp.Id, cancellationToken))
        {
            throw PlatformException.Conflict($"Stamp code {code} is already used");
        }

        var now = DateTime.UtcNow;
        stamp.Code = code ?? stamp.Code ?? await numbers.StampAsync(stamp.ClientId, cancellationToken);
        stamp.Name = name!;
        stamp.Type = type!;
        stamp.Text = text!;
        stamp.SubText = sub;
        stamp.RingText = ring;
        stamp.Shape = shape!;
        stamp.Color = color.ToUpperInvariant();
        stamp.DoubleBorder = command.DoubleBorder ?? stamp.DoubleBorder;
        stamp.Rotation = rotation;
        stamp.Status = status;
        stamp.AllowedUsers = allowedUsers;
        stamp.AllowedRoles = roles;
        stamp.AllowedKeys = keys.Distinct().ToList();
        stamp.UpdatedAt = now;
        stamp.UpdatedBy = caller.Actor.Name;
        if (stamp.Id is null)
        {
            stamp.CreatedAt = now;
            stamp.CreatedBy = caller.Actor.Name;
            return await stamps.CreateAsync(stamp, cancellationToken);
        }

        await stamps.UpdateAsync(stamp.Id, stamp, cancellationToken);
        return stamp;
    }

    /// <summary>Active, and the caller is allowed (listed, or with edit permission when nobody is listed; full access always).</summary>
    public static bool CanApply(StampDesign stamp, PlatformCaller caller) =>
        stamp.Status == StampDesignStatus.Active
        && (caller.Actor.FullAccess
            || (stamp.AllowedKeys.Count == 0 ? caller.Allows(A360Actions.Edit) : stamp.AllowedKeys.Intersect(caller.Actor.AssigneeKeys, StringComparer.OrdinalIgnoreCase).Any()));

    public async Task<StampDesign> FindAsync(string? id, string? code, PlatformCaller caller, CancellationToken cancellationToken) =>
        (SignatureText.Clean(id, 100) is { } i ? await stamps.GetVisibleAsync(i, caller.ClientId, cancellationToken)
            : SignatureText.Clean(code, 100) is { } c ? await stamps.GetByCodeAsync(c, caller.ClientId, cancellationToken)
            : null) ?? throw PlatformException.NotFound("Stamp not found");

    public async Task<StampImpression> ApplyAsync(ApplyStampCommand command, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var stamp = await FindAsync(command.StampId, command.StampCode, caller, cancellationToken);
        if (!CanApply(stamp, caller))
        {
            throw stamp.Status != StampDesignStatus.Active
                ? PlatformException.Conflict($"Stamp {stamp.Code} is inactive")
                : PlatformException.Forbidden($"You aren't allowed to use stamp {stamp.Code}");
        }

        if (command.Page is < 1 or > 10000 || command.X is < 0 or > 1 || command.Y is < 0 or > 1)
        {
            throw PlatformException.Invalid("Page is 1 or more; x and y are 0 to 1 (share of the page width / height)");
        }

        var subject = await subjects.ResolveAsync(command.Subject, caller, cancellationToken);
        return await ImprintAsync(stamp, subject, command.Page, command.X, command.Y, SignatureText.Clean(command.Comment, 300),
            caller.Actor.Name, DocumentAccessPolicy.UserKeys(caller.Actor.Keys), null, caller.ClientId ?? stamp.ClientId, caller.TenantId, cancellationToken);
    }

    /// <summary>Puts the stamp on the subject; joins the running transaction.</summary>
    public async Task<StampImpression> ImprintAsync(
        StampDesign stamp, SignatureSubject subject, int? page, double? x, double? y, string? comment, string by, List<string> byKeys, string? requestId,
        string? clientId, string? tenantId, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var at = new DateTime(now.Ticks - now.Ticks % TimeSpan.TicksPerMillisecond, DateTimeKind.Utc);
        var number = await numbers.ImpressionAsync(clientId, cancellationToken);
        string Fill(string? template) => template is null ? "" : Token().Replace(template, m => m.Groups[1].Value.ToUpperInvariant() switch
        {
            "DATE" => at.ToString("dd MMM yyyy", CultureInfo.InvariantCulture),
            "TIME" => at.ToString("HH:mm", CultureInfo.InvariantCulture) + " UTC",
            "USER" => by,
            "REFERENCE" => subject.Reference ?? subject.RecordId ?? "",
            _ => number
        });

        var impression = new StampImpression
        {
            Id = MongoDB.Bson.ObjectId.GenerateNewId().ToString(), Number = number, StampId = stamp.Id, StampCode = stamp.Code, StampName = stamp.Name,
            Subject = subject, Text = stamp.Text, SubText = stamp.SubText is null ? null : Fill(stamp.SubText), RingText = stamp.RingText is null ? null : Fill(stamp.RingText),
            Shape = stamp.Shape, Color = stamp.Color, DoubleBorder = stamp.DoubleBorder, Rotation = stamp.Rotation,
            Page = page, X = x is null ? null : Math.Round(x.Value, 4), Y = y is null ? null : Math.Round(y.Value, 4), Comment = comment,
            AppliedBy = by, AppliedByKeys = byKeys, AppliedAt = at, RequestId = requestId, Status = SignatureStatus.Valid,
            ClientId = clientId, TenantId = tenantId, CreatedAt = at, CreatedBy = by
        };
        (impression.SealKeyId, impression.Seal) = await seal.SealAsync(SignatureSeal.Content(impression), cancellationToken);
        return await impressions.CreateAsync(impression, cancellationToken);
    }

    public async Task<StampImpression> GetImpressionAsync(string id, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var impression = await impressions.GetVisibleAsync(id, caller.ClientId, cancellationToken) ?? throw PlatformException.NotFound("Stamp impression not found");
        if (!impression.AppliedByKeys.Intersect(caller.Actor.AssigneeKeys, StringComparer.OrdinalIgnoreCase).Any()
            && !await subjects.CanSeeAsync(impression.Subject, caller, cancellationToken))
        {
            throw PlatformException.NotFound("Stamp impression not found");
        }

        return impression;
    }

    public async Task<SealVerification> VerifyAsync(string id, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var impression = await GetImpressionAsync(id, caller, cancellationToken);
        var check = await seal.CheckAsync(impression.SealKeyId, SignatureSeal.Content(impression), impression.Seal, cancellationToken);
        return SignatureService.Verification(impression.Id, impression.Number, impression.Status ?? SignatureStatus.Valid, check,
            await subjects.CheckAsync(impression.Subject, cancellationToken), true,
            impression.RevokedAt is { } at ? $"Revoked by {impression.RevokedBy} on {at:yyyy-MM-dd HH:mm} UTC: {impression.RevokeReason}" : null);
    }

    /// <summary>The person who applied it, or someone with Shared Platform Services delete permission.</summary>
    public async Task<StampImpression> RevokeAsync(string id, string? reason, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var impression = await GetImpressionAsync(id, caller, cancellationToken);
        if (!impression.AppliedByKeys.Intersect(caller.Actor.AssigneeKeys, StringComparer.OrdinalIgnoreCase).Any() && !caller.Allows(A360Actions.Delete))
        {
            throw PlatformException.Forbidden("Only who applied the stamp (or someone with delete permission) can revoke it");
        }

        if (impression.Status == SignatureStatus.Revoked) return impression;
        if (SignatureText.Clean(reason, 1000) is not { Length: <= 500 } why) throw PlatformException.Invalid("Give the reason (at most 500 characters)");
        impression.Status = SignatureStatus.Revoked;
        impression.RevokedAt = DateTime.UtcNow;
        impression.RevokedBy = caller.Actor.Name;
        impression.RevokeReason = why;
        impression.UpdatedAt = impression.RevokedAt;
        impression.UpdatedBy = caller.Actor.Name;
        await impressions.UpdateAsync(impression.Id, impression, cancellationToken);
        return impression;
    }

    public async Task<IReadOnlyList<StampImpression>> ForSubjectAsync(SubjectInput input, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var subject = await subjects.ResolveAsync(input, caller, cancellationToken);
        var found = await impressions.ForSubjectAsync(caller.ClientId, SignatureSubjects.Query(subject), cancellationToken);
        return await subjects.CanSeeAsync(subject, caller, cancellationToken)
            ? found
            : found.Where(i => i.AppliedByKeys.Intersect(caller.Actor.AssigneeKeys, StringComparer.OrdinalIgnoreCase).Any()).ToList();
    }

    public static string Svg(StampDesign stamp) =>
        StampRenderer.Svg(stamp.Text, stamp.SubText is null ? null : Token().Replace(stamp.SubText, m => $"[{m.Groups[1].Value.ToUpperInvariant()}]"),
            stamp.RingText, stamp.Shape, stamp.Color, stamp.DoubleBorder, stamp.Rotation);

    public static string Svg(StampImpression i) => StampRenderer.Svg(i.Text, i.SubText, i.RingText, i.Shape, i.Color, i.DoubleBorder, i.Rotation);
}
