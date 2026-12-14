using A360.Security;

namespace A360.SharedPlatform.Api.SignatureEngine.DigitalSignature;

/// <summary>Where a signature was given from (kept with it).</summary>
public sealed record SigningContext(string? IpAddress, string? UserAgent);

/// <summary>The result of checking a signature or a stamp impression.</summary>
public sealed record SealVerification(
    string Id, string Number, bool Valid, string Status, bool SealIntact, bool KeyAvailable, string Content, IReadOnlyList<string> Notes);

public sealed record SaveProfileCommand(string? DisplayName, string? Initials, string? Designation, string? SignatureImage, string? InitialsImage, bool ClearImages = false);

/// <summary>
/// Digital Signature: people sign documents (their current version) and records with a meaning and a reason; each
/// signature is sealed and can be verified (seal intact, content unchanged, not revoked) and revoked by its signer.
/// Only people sign — a service token can't.
/// </summary>
public sealed class SignatureService(
    ElectronicSignatureRepository signatures,
    SignatureProfileRepository profiles,
    SignatureSubjects subjects,
    SignatureSeal seal,
    SignatureNumbers numbers,
    SignatureEngineSettings settings)
{
    /// <summary>Signs a subject the caller names (needs View access to a document).</summary>
    public async Task<ElectronicSignature> SignAsync(
        SubjectInput subject, string? meaning, string? reason, SigningContext where, PlatformCaller caller, CancellationToken cancellationToken) =>
        await SignResolvedAsync(await subjects.ResolveAsync(subject, caller, cancellationToken), meaning, reason, where, null, caller, cancellationToken);

    /// <summary>Signs a resolved subject; joins the running transaction. The same signature again returns the first one.</summary>
    public async Task<ElectronicSignature> SignResolvedAsync(
        SignatureSubject subject, string? meaning, string? reason, SigningContext where, SignatureRequest? request, PlatformCaller caller,
        CancellationToken cancellationToken)
    {
        if (caller.Actor.IsService)
        {
            throw PlatformException.Forbidden("Only a person can sign; a service can ask people to sign (approval requests)");
        }

        var what = SignatureText.Meaning(meaning) ?? throw PlatformException.Invalid($"The meaning is one of {string.Join(", ", SignatureMeanings.All)}");
        var why = SignatureText.Clean(reason, 1000);
        if (why is { Length: > 500 }) throw PlatformException.Invalid("The reason is at most 500 characters");

        var keys = DocumentAccessPolicy.UserKeys(caller.Actor.Keys);
        if (await signatures.ExistingAsync(subject.Key, subject.ContentHash, keys, what, request?.Id, cancellationToken) is { } existing)
        {
            return existing;
        }

        var profile = await profiles.ForAsync(keys, cancellationToken);
        var now = DateTime.UtcNow;
        var signature = new ElectronicSignature
        {
            Id = MongoDB.Bson.ObjectId.GenerateNewId().ToString(),
            Number = await numbers.SignatureAsync(caller.ClientId, cancellationToken),
            Subject = subject, Signer = profile?.DisplayName ?? caller.Actor.Name, SignerKeys = keys, SignerRoles = caller.Actor.Roles.ToList(), Meaning = what,
            Reason = why, SignedAt = new DateTime(now.Ticks - now.Ticks % TimeSpan.TicksPerMillisecond, DateTimeKind.Utc),
            IpAddress = SignatureText.Clean(where.IpAddress, 64), UserAgent = SignatureText.Clean(where.UserAgent, 300),
            Image = profile?.SignatureImage, ImageSha256 = profile?.SignatureImage is { } image ? SignatureText.Sha256(image) : null,
            RequestId = request?.Id, RequestNumber = request?.Number, Status = SignatureStatus.Valid,
            ClientId = caller.ClientId, TenantId = caller.TenantId, CreatedAt = now, CreatedBy = caller.Actor.Name
        };
        (signature.SealKeyId, signature.Seal) = await seal.SealAsync(SignatureSeal.Content(signature), cancellationToken);
        return await signatures.CreateAsync(signature, cancellationToken);
    }

    public async Task<ElectronicSignature> GetAsync(string id, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var signature = await signatures.GetVisibleAsync(id, caller.ClientId, cancellationToken) ?? throw PlatformException.NotFound("Signature not found");
        if (!IsSigner(signature, caller) && !await subjects.CanSeeAsync(signature.Subject, caller, cancellationToken))
        {
            throw PlatformException.NotFound("Signature not found");
        }

        return signature;
    }

    public async Task<SealVerification> VerifyAsync(string id, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var signature = await GetAsync(id, caller, cancellationToken);
        var sealCheck = await seal.CheckAsync(signature.SealKeyId, SignatureSeal.Content(signature), signature.Seal, cancellationToken);
        var content = await subjects.CheckAsync(signature.Subject, cancellationToken);
        var imageIntact = signature.Image is null || SignatureText.Sha256(signature.Image) == signature.ImageSha256;
        return Verification(signature.Id, signature.Number, signature.Status ?? SignatureStatus.Valid, sealCheck, content, imageIntact,
            signature.RevokedAt is { } at ? $"Revoked by {signature.RevokedBy} on {at:yyyy-MM-dd HH:mm} UTC: {signature.RevokeReason}" : null);
    }

    public static SealVerification Verification(string id, string number, string status, SealCheck sealCheck, SubjectCheck content, bool imageIntact, string? revoked)
    {
        var notes = new List<string>();
        if (!sealCheck.KeyAvailable) notes.Add("The key it was sealed with isn't available here, so the seal can't be checked");
        else if (!sealCheck.Matches) notes.Add("The seal doesn't match: the stored record was changed after it was sealed");
        if (!imageIntact) notes.Add("The signature picture was changed after signing");
        notes.Add(content.Note);
        if (revoked is not null) notes.Add(revoked);
        var valid = sealCheck is { KeyAvailable: true, Matches: true } && imageIntact && content.Matches && status != SignatureStatus.Revoked;
        return new SealVerification(id, number, valid, status, sealCheck.Matches, sealCheck.KeyAvailable, content.State, notes);
    }

    /// <summary>The signer (or full access) withdraws a signature; it stays on record as revoked. Not while its request is open.</summary>
    public async Task<ElectronicSignature> RevokeAsync(string id, string? reason, PlatformCaller caller, SignatureRequestRepository requests, CancellationToken cancellationToken)
    {
        var signature = await GetAsync(id, caller, cancellationToken);
        if (!IsSigner(signature, caller) && !caller.Actor.FullAccess)
        {
            throw PlatformException.Forbidden("Only the signer can revoke a signature");
        }

        if (signature.Status == SignatureStatus.Revoked) return signature;
        if (SignatureText.Clean(reason, 1000) is not { Length: <= 500 } why) throw PlatformException.Invalid("Give the reason (at most 500 characters)");
        if (signature.RequestId is { } requestId && await requests.GetVisibleAsync(requestId, caller.ClientId, cancellationToken) is { } request
            && SignatureRequestStatus.Open.Contains(request.Status))
        {
            throw PlatformException.Conflict($"The signature belongs to open request {request.Number}; decline or cancel the request instead");
        }

        // Revoking doesn't change sealed fields, so the seal still proves what was signed.
        signature.Status = SignatureStatus.Revoked;
        signature.RevokedAt = DateTime.UtcNow;
        signature.RevokedBy = caller.Actor.Name;
        signature.RevokeReason = why;
        signature.UpdatedAt = signature.RevokedAt;
        signature.UpdatedBy = caller.Actor.Name;
        await signatures.UpdateAsync(signature.Id, signature, cancellationToken);
        return signature;
    }

    /// <summary>The signatures on a subject (needs to see the subject).</summary>
    public async Task<IReadOnlyList<ElectronicSignature>> ForSubjectAsync(SubjectInput input, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var subject = await subjects.ResolveAsync(input, caller, cancellationToken);
        if (!await subjects.CanSeeAsync(subject, caller, cancellationToken))
        {
            return (await signatures.ForSubjectAsync(caller.ClientId, SignatureSubjects.Query(subject), cancellationToken)).Where(s => IsSigner(s, caller)).ToList();
        }

        return await signatures.ForSubjectAsync(caller.ClientId, SignatureSubjects.Query(subject), cancellationToken);
    }

    public Task<IReadOnlyList<ElectronicSignature>> MineAsync(PlatformCaller caller, int limit, CancellationToken cancellationToken) =>
        signatures.BySignerAsync(caller.ClientId, DocumentAccessPolicy.UserKeys(caller.Actor.Keys), limit, cancellationToken);

    public async Task<SignatureProfile> ProfileAsync(PlatformCaller caller, CancellationToken cancellationToken) =>
        await profiles.ForAsync(DocumentAccessPolicy.UserKeys(caller.Actor.Keys), cancellationToken)
        ?? new SignatureProfile { DisplayName = caller.Actor.Name, UserKeys = DocumentAccessPolicy.UserKeys(caller.Actor.Keys) };

    public async Task<SignatureProfile> SaveProfileAsync(SaveProfileCommand command, PlatformCaller caller, CancellationToken cancellationToken)
    {
        if (caller.Actor.IsService) throw PlatformException.Forbidden("Services have no signature");
        var keys = DocumentAccessPolicy.UserKeys(caller.Actor.Keys);
        var profile = await profiles.ForAsync(keys, cancellationToken);
        var now = DateTime.UtcNow;
        var name = SignatureText.Clean(command.DisplayName, 200) ?? profile?.DisplayName ?? caller.Actor.Name;
        if (name.Length > 120) throw PlatformException.Invalid("The name is at most 120 characters");
        var initials = SignatureText.Clean(command.Initials, 100);
        if (initials is { Length: > 5 }) throw PlatformException.Invalid("Initials are at most 5 characters");
        var designation = SignatureText.Clean(command.Designation, 200);
        if (designation is { Length: > 80 }) throw PlatformException.Invalid("The designation is at most 80 characters");
        var signatureImage = SignatureText.Png(command.SignatureImage, settings.MaxImageKb, "SignatureImage");
        var initialsImage = SignatureText.Png(command.InitialsImage, settings.MaxImageKb, "InitialsImage");

        profile ??= new SignatureProfile { ClientId = caller.ClientId, TenantId = caller.TenantId, CreatedAt = now, CreatedBy = caller.Actor.Name, Status = "Active" };
        profile.UserKeys = profile.UserKeys.Union(keys).ToList();
        profile.DisplayName = name;
        profile.Initials = initials ?? profile.Initials;
        profile.Designation = designation ?? profile.Designation;
        if (command.ClearImages)
        {
            profile.SignatureImage = null;
            profile.InitialsImage = null;
        }

        profile.SignatureImage = signatureImage ?? profile.SignatureImage;
        profile.InitialsImage = initialsImage ?? profile.InitialsImage;
        profile.UpdatedAt = now;
        profile.UpdatedBy = caller.Actor.Name;
        if (profile.Id is null) await profiles.CreateAsync(profile, cancellationToken);
        else await profiles.UpdateAsync(profile.Id, profile, cancellationToken);
        return profile;
    }

    public static bool IsSigner(ElectronicSignature signature, PlatformCaller caller) =>
        !caller.Actor.IsService && signature.SignerKeys.Intersect(caller.Actor.AssigneeKeys, StringComparer.OrdinalIgnoreCase).Any();
}
