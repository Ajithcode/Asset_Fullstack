using MongoDB.Bson.Serialization.Attributes;

namespace A360.AuditCompliance.Domain.ComplianceManagement;

/// <summary>A certificate the company holds. Its status follows from its dates unless it was set by hand.</summary>
[BsonIgnoreExtraElements]
public sealed class Certification : ComplianceRecord
{
    [BsonElement("cert_no")] public string CertNo { get; set; } = string.Empty;
    [BsonElement("name")] public string Name { get; set; } = string.Empty;
    [BsonElement("subtitle")] public string? Subtitle { get; set; }
    [BsonElement("type")] public string Type { get; set; } = string.Empty;
    [BsonElement("issuer")] public string Issuer { get; set; } = string.Empty;
    [BsonElement("scope")] public string Scope { get; set; } = string.Empty;
    [BsonElement("owner")] public string Owner { get; set; } = string.Empty;
    [BsonElement("issue_date")] public DateTime IssueDate { get; set; }
    [BsonElement("valid_until")] public DateTime ValidUntil { get; set; }
    [BsonElement("under_renewal")] public bool UnderRenewal { get; set; }

    /// <summary>A status set by hand; dropped when the dates change.</summary>
    [BsonElement("status_set")] public string? StatusSet { get; set; }

    /// <summary>Not Started, In Progress, Submitted or Completed.</summary>
    [BsonElement("renewal")] public string Renewal { get; set; } = "Not Started";

    /// <summary>When the service itself asked for the renewal.</summary>
    [BsonElement("renewal_task_on")] public DateTime? RenewalTaskOn { get; set; }

    public override string Title => Name;
}
