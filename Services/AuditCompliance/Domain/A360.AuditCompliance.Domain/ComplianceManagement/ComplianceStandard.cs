using MongoDB.Bson.Serialization.Attributes;

namespace A360.AuditCompliance.Domain.ComplianceManagement;

/// <summary>A regulation or standard the company works to, and how well it does. Status is Compliant, Partial or Non-Compliant.</summary>
[BsonIgnoreExtraElements]
public sealed class ComplianceStandard : ComplianceRecord
{
    [BsonElement("name")] public string Name { get; set; } = string.Empty;
    [BsonElement("category")] public string Category { get; set; } = string.Empty;
    [BsonElement("standard_version")] public string Edition { get; set; } = string.Empty;

    /// <summary>Current, Obsolete or Expired.</summary>
    [BsonElement("lifecycle")] public string Lifecycle { get; set; } = "Current";
    [BsonElement("effective")] public DateTime? Effective { get; set; }
    [BsonElement("next_review")] public DateTime? NextReview { get; set; }
    [BsonElement("owner")] public string Owner { get; set; } = string.Empty;
    [BsonElement("issuer")] public string? Issuer { get; set; }
    [BsonElement("description")] public string? Description { get; set; }
    [BsonElement("applicability")] public List<string> Applicability { get; set; } = [];
    [BsonElement("requirements")] public List<StandardRequirement> Requirements { get; set; } = [];

    /// <summary>Newest first.</summary>
    [BsonElement("checks")] public List<ComplianceCheck> Checks { get; set; } = [];

    public override string Title => Name;
}

[BsonIgnoreExtraElements]
public sealed class StandardRequirement
{
    [BsonElement("id")] public string Id { get; set; } = string.Empty;
    [BsonElement("clause")] public string Clause { get; set; } = string.Empty;
    [BsonElement("title")] public string Title { get; set; } = string.Empty;

    /// <summary>Compliant, Partial, Non-Compliant or Not Applicable.</summary>
    [BsonElement("status")] public string Status { get; set; } = string.Empty;
    [BsonElement("evidence")] public string? Evidence { get; set; }
}

[BsonIgnoreExtraElements]
public sealed class ComplianceCheck
{
    [BsonElement("id")] public string Id { get; set; } = string.Empty;
    [BsonElement("date")] public DateTime Date { get; set; }
    [BsonElement("by")] public string? By { get; set; }
    [BsonElement("score")] public double Score { get; set; }
    [BsonElement("result")] public string Result { get; set; } = string.Empty;
}
