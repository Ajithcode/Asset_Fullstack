using MongoDB.Bson.Serialization.Attributes;
using A360.Domain.Entities;
using A360.Domain.Policies;

namespace A360.Administration.Domain.Entities;

/// <summary>
/// A Movement &amp; Custody policy (movement, custody, check-out, reservation or location freshness) for one scope:
/// the whole company, a site, an asset category or one asset. Status (Active, Inactive) is in BaseEntity.Status.
/// Movement &amp; Custody reads these; the shared <see cref="MovementCustodyPolicyResolver"/> merges them.
/// </summary>
[BsonIgnoreExtraElements]
public sealed class MovementCustodyPolicy : BaseEntity
{
    // Business identifier exposed to clients; kept separate from the Mongo _id.
    [BsonElement("policy_id")]
    public string PolicyId { get; set; } = string.Empty;

    [BsonElement("policy_name")]
    public string PolicyName { get; set; } = string.Empty;

    // One of MovementCustodyPolicyTypes.All.
    [BsonElement("policy_type")]
    public string PolicyType { get; set; } = string.Empty;

    // Company, Site, Category or Asset.
    [BsonElement("scope_level")]
    public string ScopeLevel { get; set; } = PolicyScopeLevels.Company;

    // Site id (master_sites), category id or name (master_asset_categories), asset id; null for Company.
    [BsonElement("scope_id")]
    public string? ScopeId { get; set; }

    // Display name of the scope at the time it was chosen, e.g. "Plant A" or "Power Tools".
    [BsonElement("scope_name")]
    public string? ScopeName { get; set; }

    [BsonElement("rules")]
    public MovementCustodyPolicyRules Rules { get; set; } = new();

    [BsonElement("effective_from")]
    public DateTime? EffectiveFrom { get; set; }

    [BsonElement("effective_to")]
    public DateTime? EffectiveTo { get; set; }

    [BsonElement("description")]
    public string? Description { get; set; }
}
