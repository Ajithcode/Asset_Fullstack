using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.SignatureEngine.DigitalSignature;

/// <summary>
/// A person's electronic signature on a subject: who (name and keys), when, what it means (Approved, Reviewed …), why,
/// where from, with their signature image at the time, sealed by the server (HMAC-SHA256 over all of it with the
/// engine's seal key) so any later change shows when it is verified. Signatures are never edited; they can be revoked
/// with a reason. Status (BaseEntity) Valid / Revoked.
/// </summary>
public sealed class ElectronicSignature : BaseEntity
{
    [BsonElement("number")]
    public string Number { get; set; } = null!;

    [BsonElement("subject")]
    public SignatureSubject Subject { get; set; } = null!;

    [BsonElement("signer")]
    public string Signer { get; set; } = null!;

    /// <summary>The signer's "user:{key}" keys, lower case.</summary>
    [BsonElement("signer_keys")]
    public List<string> SignerKeys { get; set; } = [];

    [BsonElement("signer_roles")]
    public List<string> SignerRoles { get; set; } = [];

    /// <summary>What the signature means: Approved, Reviewed, Authored, Verified, Witnessed, Acknowledged.</summary>
    [BsonElement("meaning")]
    public string Meaning { get; set; } = null!;

    [BsonElement("reason")]
    public string? Reason { get; set; }

    [BsonElement("signed_at")]
    public DateTime SignedAt { get; set; }

    [BsonElement("ip_address")]
    public string? IpAddress { get; set; }

    [BsonElement("user_agent")]
    public string? UserAgent { get; set; }

    /// <summary>The signature picture used (PNG), copied so later profile changes don't alter it.</summary>
    [BsonElement("image")]
    public byte[]? Image { get; set; }

    [BsonElement("image_sha256")]
    public string? ImageSha256 { get; set; }

    /// <summary>The approval request it was given for, if any.</summary>
    [BsonElement("request_id")]
    public string? RequestId { get; set; }

    [BsonElement("request_number")]
    public string? RequestNumber { get; set; }

    [BsonElement("seal")]
    public string Seal { get; set; } = null!;

    [BsonElement("seal_key_id")]
    public string SealKeyId { get; set; } = null!;

    [BsonElement("revoked_at")]
    public DateTime? RevokedAt { get; set; }

    [BsonElement("revoked_by")]
    public string? RevokedBy { get; set; }

    [BsonElement("revoke_reason")]
    public string? RevokeReason { get; set; }
}

public static class SignatureMeanings
{
    public const string Approved = "Approved";
    public const string Reviewed = "Reviewed";
    public const string Authored = "Authored";
    public const string Verified = "Verified";
    public const string Witnessed = "Witnessed";
    public const string Acknowledged = "Acknowledged";

    public static readonly string[] All = [Approved, Reviewed, Authored, Verified, Witnessed, Acknowledged];
}

public static class SignatureStatus
{
    public const string Valid = "Valid";
    public const string Revoked = "Revoked";
}

/// <summary>A person's saved signature (and initials) picture and how their name is printed under it.</summary>
public sealed class SignatureProfile : BaseEntity
{
    [BsonElement("user_keys")]
    public List<string> UserKeys { get; set; } = [];

    [BsonElement("display_name")]
    public string DisplayName { get; set; } = null!;

    [BsonElement("initials")]
    public string? Initials { get; set; }

    /// <summary>Job title printed under the signature, e.g. QA Manager.</summary>
    [BsonElement("designation")]
    public string? Designation { get; set; }

    [BsonElement("signature_image")]
    public byte[]? SignatureImage { get; set; }

    [BsonElement("initials_image")]
    public byte[]? InitialsImage { get; set; }
}
