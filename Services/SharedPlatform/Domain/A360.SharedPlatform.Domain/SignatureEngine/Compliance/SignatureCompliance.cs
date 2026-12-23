using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.SignatureEngine.Compliance;

/// <summary>
/// Signer Management: someone who signs, with the organisation and role they sign for and whether a colleague has
/// checked who they are. Found by email; signing itself needs an Asset360 user with that email.
/// </summary>
public sealed class SignerContact : BaseEntity
{
    [BsonElement("name")]
    public string Name { get; set; } = null!;

    /// <summary>Lower case.</summary>
    [BsonElement("email")]
    public string Email { get; set; } = null!;

    [BsonElement("organisation")]
    public string? Organisation { get; set; }

    [BsonElement("role")]
    public string? Role { get; set; }

    [BsonElement("verified_at")]
    public DateTime? VerifiedAt { get; set; }

    [BsonElement("verified_by")]
    public string? VerifiedBy { get; set; }
}

/// <summary>Compliance &amp; Settings of a client. Reminders and expiry run only for clients that saved their settings.</summary>
public sealed class SignatureOptions : BaseEntity
{
    /// <summary>How long signed records have to be kept; this service never deletes them.</summary>
    [BsonElement("retention_years")]
    public int RetentionYears { get; set; } = 10;

    /// <summary>Requests still open this long after they were sent (and past their due date) are closed.</summary>
    [BsonElement("expiry_days")]
    public int ExpiryDays { get; set; } = 14;

    /// <summary>Signers are asked again this often; 0: never.</summary>
    [BsonElement("reminder_days")]
    public int ReminderDays { get; set; } = 2;

    /// <summary>Add the signature record (signers, times, seals) to the signed copy.</summary>
    [BsonElement("audit_certificate")]
    public bool AuditCertificate { get; set; } = true;
}
