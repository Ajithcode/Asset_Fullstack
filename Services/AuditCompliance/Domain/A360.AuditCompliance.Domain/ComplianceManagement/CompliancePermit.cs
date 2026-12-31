using MongoDB.Bson.Serialization.Attributes;

namespace A360.AuditCompliance.Domain.ComplianceManagement;

/// <summary>
/// A permit to work. Status is stored as Pending Approval, Active, On Hold or Closed; Expiring and Expired follow from its end.
/// </summary>
[BsonIgnoreExtraElements]
public sealed class CompliancePermit : ComplianceRecord
{
    [BsonElement("name")] public string Name { get; set; } = string.Empty;
    [BsonElement("type")] public string Type { get; set; } = string.Empty;
    [BsonElement("asset")] public string Asset { get; set; } = string.Empty;
    [BsonElement("location")] public string Location { get; set; } = string.Empty;

    /// <summary>The time on the clock at the site, as typed (stored without a zone).</summary>
    [BsonElement("valid_from")] public DateTime From { get; set; }
    [BsonElement("valid_to")] public DateTime To { get; set; }

    /// <summary>How long it was asked for; a renewal adds this many days.</summary>
    [BsonElement("days")] public int Days { get; set; } = 1;
    [BsonElement("contractor")] public string Contractor { get; set; } = string.Empty;
    [BsonElement("issued_by")] public string? IssuedBy { get; set; }
    [BsonElement("description")] public string? Description { get; set; }
    [BsonElement("risk")] public string Risk { get; set; } = string.Empty;
    [BsonElement("safety")] public string? Safety { get; set; }
    [BsonElement("work_order")] public string? WorkOrder { get; set; }

    /// <summary>The Compliance &amp; Validations checklist, in the screen's order.</summary>
    [BsonElement("checks")] public List<bool> Checks { get; set; } = [];
    [BsonElement("approvals")] public List<PermitApproval> Approvals { get; set; } = [];
    [BsonElement("conditions")] public List<PermitCondition> Conditions { get; set; } = [];

    public override string Title => Name;
}

[BsonIgnoreExtraElements]
public sealed class PermitApproval
{
    [BsonElement("role")] public string Role { get; set; } = string.Empty;
    [BsonElement("name")] public string? Name { get; set; }

    /// <summary>Approved, Pending or Rejected.</summary>
    [BsonElement("state")] public string State { get; set; } = "Pending";
    [BsonElement("date")] public DateTime? Date { get; set; }
}

[BsonIgnoreExtraElements]
public sealed class PermitCondition
{
    [BsonElement("text")] public string Text { get; set; } = string.Empty;
    [BsonElement("done")] public bool Done { get; set; }
}
