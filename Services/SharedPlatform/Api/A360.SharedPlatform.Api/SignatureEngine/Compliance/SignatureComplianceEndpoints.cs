using System.Text.RegularExpressions;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;

namespace A360.SharedPlatform.Api.SignatureEngine.Compliance;

public sealed record SaveSignatureSettingsRequest(int? RetentionYears, int? ExpiryDays, int? ReminderDays, bool? AuditCertificate);

public sealed record SaveSignerRequest(string? Name, string? Email, string? Organisation, string? Role);

/// <summary>
/// Compliance &amp; Settings, Certificates &amp; Providers (what this service really signs with), the people to choose as
/// signers, the signer directory with identity checks, and the stamped copy of a document.
/// </summary>
public static class SignatureComplianceEndpoints
{
    public static void MapSignatureComplianceEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/signature-engine").WithTags("Signature Engine · Compliance & Settings");
        group.MapGet("/settings", (HttpContext c, SignatureOptionsRepository o, ICurrentUserAccessor u, ICallerAccessProvider a, CancellationToken t) =>
            PlatformAccess.RunAsync(c, u, a, t, async caller => Results.Ok(View(await o.GetAsync(caller.ClientId, t), caller)))).WithName("GetSignatureSettings");
        group.MapPut("/settings", SaveSettingsAsync).WithName("SaveSignatureSettings");
        group.MapGet("/providers", ProvidersAsync).WithName("GetSignatureProviders");
        group.MapGet("/people", (HttpContext c, PlatformUsers users, ICurrentUserAccessor u, ICallerAccessProvider a, CancellationToken t) =>
            PlatformAccess.RunAsync(c, u, a, t, async _ =>
            {
                var people = await users.ActiveAsync(t);
                return Results.Ok(new
                {
                    Users = people.Select(p => new { p.Key, Name = p.Name ?? p.UserName ?? p.Key, p.Email, p.Role }),
                    Roles = people.Select(p => p.Role).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)
                });
            })).WithName("GetSignaturePeople");
        group.MapPost("/signers", AddSignerAsync).WithName("AddSigner");
        group.MapPost("/signers/verify", VerifySignerAsync).WithName("VerifySigner");
        group.MapDelete("/signers/{id}", RemoveSignerAsync).WithName("RemoveSigner");
        group.MapGet("/stamps/stamped-copy", (string? documentId, HttpContext c, SignedCopyService copies, ICurrentUserAccessor u, ICallerAccessProvider a, CancellationToken t) =>
            PlatformAccess.RunAsync(c, u, a, t, async caller =>
            {
                var copy = await copies.StampedAsync(SignatureText.Clean(documentId, 100) ?? throw PlatformException.Invalid("Choose the document"), caller, t);
                c.Response.Headers["X-Content-Type-Options"] = "nosniff";
                c.Response.Headers["Cache-Control"] = "private, no-store";
                return Results.File(copy.Content, "application/pdf", copy.FileName);
            })).WithName("GetStampedCopy");
    }

    private static object View(SignatureOptions? saved, PlatformCaller caller)
    {
        var o = saved ?? new SignatureOptions();
        return new
        {
            o.RetentionYears, o.ExpiryDays, o.ReminderDays, o.AuditCertificate,
            // Reminders and expiry start once somebody saves the settings.
            Saved = saved is not null, SavedBy = saved?.UpdatedBy, SavedAt = saved?.UpdatedAt, CanEdit = caller.Allows(A360Actions.Edit),
            SignatureType = "Electronic signature", HashAlgorithm = "SHA-256", TrustedTimestampAvailable = false, OtpAvailable = false
        };
    }

    private static Task<IResult> SaveSettingsAsync(
        SaveSignatureSettingsRequest r, HttpContext context, SignatureOptionsRepository options, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (r.RetentionYears is < 1 or > 100) throw PlatformException.Invalid("Retention is 1 to 100 years");
            if (r.ExpiryDays is < 1 or > 365) throw PlatformException.Invalid("Request expiry is 1 to 365 days");
            if (r.ReminderDays is < 0 or > 90) throw PlatformException.Invalid("Reminders are every 1 to 90 days (0: none)");
            var now = DateTime.UtcNow;
            var o = await options.GetAsync(caller.ClientId, cancellationToken)
                    ?? new SignatureOptions { ClientId = caller.ClientId, TenantId = caller.TenantId, CreatedAt = now, CreatedBy = caller.Actor.Name };
            o.RetentionYears = r.RetentionYears ?? o.RetentionYears;
            o.ExpiryDays = r.ExpiryDays ?? o.ExpiryDays;
            o.ReminderDays = r.ReminderDays ?? o.ReminderDays;
            o.AuditCertificate = r.AuditCertificate ?? o.AuditCertificate;
            (o.UpdatedAt, o.UpdatedBy) = (now, caller.Actor.Name);
            if (o.Id is null) o = await options.CreateAsync(o, cancellationToken);
            else await options.UpdateAsync(o.Id, o, cancellationToken);
            await eventLogger.LogAsync("SignatureSettings", o.Id, $"expiry {o.ExpiryDays} days, reminders {o.ReminderDays} days, retention {o.RetentionYears} years", EventAction.Updated, cancellationToken);
            return Results.Ok(View(o, caller));
        }, A360Actions.Edit);

    private static Task<IResult> ProvidersAsync(
        HttpContext context, ElectronicSignatureRepository signatures, SignatureSeal seal, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller => Results.Ok(new
        {
            Providers = new[]
            {
                new
                {
                    Name = "Asset360 seal", Type = "Electronic signature, HMAC-SHA256", Status = "Connected", Signatures = await signatures.CountAsync(caller.ClientId, cancellationToken),
                    Key = seal.ConfiguredKeyId is null ? "Key kept in the database" : "Key set by the administrator"
                }
            },
            // No certificate authority is connected, so there are no certificates to show.
            Certificates = Array.Empty<object>(),
            Details = new
            {
                Type = "Electronic signature", Provider = "Asset360 seal (HMAC-SHA256)", Method = "Signed in to Asset360", Timestamp = "Server time (UTC)",
                Compliance = "Sealed and checkable; not certificate-based (PKI)"
            }
        }), A360Actions.View);

    private static Task<IResult> AddSignerAsync(
        SaveSignerRequest r, HttpContext context, SignerContactRepository contacts, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var contact = New(r, caller);
            if (await contacts.ByEmailAsync(caller.ClientId, contact.Email, cancellationToken) is not null) throw PlatformException.Conflict($"{contact.Email} is already a signer");
            contact = await contacts.CreateAsync(contact, cancellationToken);
            await eventLogger.LogAsync("Signer", contact.Id, $"{contact.Name} <{contact.Email}>", EventAction.Created, cancellationToken);
            return Results.Created($"/api/signature-engine/signers/{contact.Id}", contact);
        }, A360Actions.Create);

    /// <summary>The caller has checked who this signer is. Nobody vouches for themselves.</summary>
    private static Task<IResult> VerifySignerAsync(
        SaveSignerRequest r, HttpContext context, SignerContactRepository contacts, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var contact = await contacts.ByEmailAsync(caller.ClientId, r.Email ?? "", cancellationToken) ?? New(r, caller);
            if (caller.Actor.Keys.Contains(contact.Email, StringComparer.OrdinalIgnoreCase)) throw PlatformException.Forbidden("Somebody else has to check your identity");
            if (contact.VerifiedAt is null)
            {
                (contact.VerifiedAt, contact.VerifiedBy) = (DateTime.UtcNow, caller.Actor.Name);
                (contact.UpdatedAt, contact.UpdatedBy) = (contact.VerifiedAt, contact.VerifiedBy);
                if (contact.Id is null) contact = await contacts.CreateAsync(contact, cancellationToken);
                else await contacts.UpdateAsync(contact.Id, contact, cancellationToken);
                await eventLogger.LogAsync("Signer", contact.Id, $"{contact.Name} <{contact.Email}> verified", EventAction.Updated, cancellationToken);
            }

            return Results.Ok(contact);
        }, A360Actions.Edit);

    private static Task<IResult> RemoveSignerAsync(
        string id, HttpContext context, SignerContactRepository contacts, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var contact = await contacts.GetVisibleAsync(id, caller.ClientId, cancellationToken) ?? throw PlatformException.NotFound("Signer not found");
            contact.IsDeleted = true;
            (contact.UpdatedAt, contact.UpdatedBy) = (DateTime.UtcNow, caller.Actor.Name);
            await contacts.UpdateAsync(contact.Id, contact, cancellationToken);
            await eventLogger.LogAsync("Signer", contact.Id, $"{contact.Name} <{contact.Email}>", EventAction.Deleted, cancellationToken);
            return Results.NoContent();
        }, A360Actions.Delete);

    private static SignerContact New(SaveSignerRequest r, PlatformCaller caller)
    {
        var name = SignatureText.Clean(r.Name, 120) ?? throw PlatformException.Invalid("The name is required");
        var email = SignatureText.Clean(r.Email, 200)?.ToLowerInvariant();
        if (email is null || !Regex.IsMatch(email, @"^[^@\s]+@[^@\s]+\.[^@\s]+$")) throw PlatformException.Invalid("Give a valid email");
        var now = DateTime.UtcNow;
        return new SignerContact
        {
            Name = name, Email = email, Organisation = SignatureText.Clean(r.Organisation, 120), Role = SignatureText.Clean(r.Role, 80), ClientId = caller.ClientId,
            TenantId = caller.TenantId, CreatedAt = now, CreatedBy = caller.Actor.Name, UpdatedAt = now, UpdatedBy = caller.Actor.Name, Status = "Active"
        };
    }
}
