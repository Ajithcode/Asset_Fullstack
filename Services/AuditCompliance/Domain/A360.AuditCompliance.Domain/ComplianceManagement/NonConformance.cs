using MongoDB.Bson.Serialization.Attributes;

namespace A360.AuditCompliance.Domain.ComplianceManagement;

/// <summary>Something that doesn't meet a requirement, and how it is put right. Stored as Open, In Progress or Closed; Overdue follows from its due date.</summary>
[BsonIgnoreExtraElements]
public sealed class NonConformance : ComplianceRecord
{
    [BsonElement("name")] public string Name { get; set; } = string.Empty;

    /// <summary>What the screen draws, e.g. "extinguisher".</summary>
    [BsonElement("kind")] public string Kind { get; set; } = "signage";
    [BsonElement("category")] public string Category { get; set; } = string.Empty;
    [BsonElement("severity")] public string Severity { get; set; } = string.Empty;

    /// <summary>The time on the clock at the site.</summary>
    [BsonElement("raised_on")] public DateTime RaisedOn { get; set; }
    [BsonElement("due")] public DateTime Due { get; set; }
    [BsonElement("closed_on")] public DateTime? ClosedOn { get; set; }
    [BsonElement("asset")] public string Asset { get; set; } = string.Empty;
    [BsonElement("location")] public string Location { get; set; } = string.Empty;
    [BsonElement("source_type")] public string SourceType { get; set; } = string.Empty;
    [BsonElement("source_ref")] public string SourceRef { get; set; } = string.Empty;
    [BsonElement("raised_by")] public string RaisedBy { get; set; } = string.Empty;
    [BsonElement("rca_method")] public string RcaMethod { get; set; } = "5 Whys";
    [BsonElement("rca_cause")] public string? RcaCause { get; set; }
    [BsonElement("rca_factors")] public List<string> RcaFactors { get; set; } = [];
    [BsonElement("action")] public string? Action { get; set; }
    [BsonElement("owner")] public string? Owner { get; set; }
    [BsonElement("progress")] public int Progress { get; set; }

    /// <summary>The closure checklist, in the screen's order; the last step closes it.</summary>
    [BsonElement("checklist")] public List<bool> Checklist { get; set; } = [];

    public override string Title => Name;
}
