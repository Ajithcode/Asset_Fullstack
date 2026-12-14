using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.IntegrationEngine.Apis;

/// <summary>
/// A key an outside system uses to push records in (/api/integration-engine/inbound) without a sign-in. Only the key's
/// SHA-256 hash is kept; the key is shown once. It may push only to the sync jobs it lists, optionally only from given IP
/// addresses, until it expires or is revoked. Status (BaseEntity): Active or Revoked (<see cref="IntegrationApiKeyStatus"/>).
/// </summary>
public sealed class IntegrationApiKey : BaseEntity
{
    [BsonElement("name")]
    public string Name { get; set; } = null!;

    /// <summary>The system the key was given to (optional).</summary>
    [BsonElement("system_id")]
    public string? SystemId { get; set; }

    [BsonElement("system_code")]
    public string? SystemCode { get; set; }

    [BsonElement("key_hash")]
    public string KeyHash { get; set; } = null!;

    [BsonElement("key_prefix")]
    public string KeyPrefix { get; set; } = null!;

    [BsonElement("issued_at")]
    public DateTime IssuedAt { get; set; }

    [BsonElement("expires_at")]
    public DateTime? ExpiresAt { get; set; }

    /// <summary>Inbound sync jobs (codes) the key may push to.</summary>
    [BsonElement("job_codes")]
    public List<string> JobCodes { get; set; } = [];

    /// <summary>Addresses or CIDR ranges calls must come from; empty: anywhere.</summary>
    [BsonElement("allowed_ips")]
    public List<string> AllowedIps { get; set; } = [];

    [BsonElement("last_used_at")]
    public DateTime? LastUsedAt { get; set; }

    [BsonElement("last_used_ip")]
    public string? LastUsedIp { get; set; }

    [BsonElement("uses")]
    public long Uses { get; set; }

    [BsonElement("revoked_at")]
    public DateTime? RevokedAt { get; set; }

    [BsonElement("revoked_by")]
    public string? RevokedBy { get; set; }

    [BsonElement("revoke_reason")]
    public string? RevokeReason { get; set; }
}

public static class IntegrationApiKeyStatus
{
    public const string Active = "Active";
    public const string Revoked = "Revoked";

    public static readonly string[] All = [Active, Revoked];
}
