using MongoDB.Bson.Serialization.Attributes;

namespace A360.AuditCompliance.Domain.ComplianceManagement;

/// <summary>Something of an asset that expires and has to be renewed. Its code is the asset id typed on the form.</summary>
[BsonIgnoreExtraElements]
public sealed class RenewalItem : ComplianceRecord
{
    [BsonElement("name")] public string Name { get; set; } = string.Empty;
    [BsonElement("kind")] public string Kind { get; set; } = string.Empty;
    [BsonElement("expiry_type")] public string ExpiryType { get; set; } = string.Empty;
    [BsonElement("category")] public string Category { get; set; } = string.Empty;
    [BsonElement("location")] public string Location { get; set; } = string.Empty;
    [BsonElement("authority")] public string Authority { get; set; } = string.Empty;
    [BsonElement("cert_no")] public string? CertNo { get; set; }
    [BsonElement("issue_date")] public DateTime IssueDate { get; set; }
    [BsonElement("expiry")] public DateTime Expiry { get; set; }
    [BsonElement("in_renewal")] public bool InRenewal { get; set; }

    /// <summary>-1 not started, 0 requested, 1 in progress, 2 approved.</summary>
    [BsonElement("stage")] public int Stage { get; set; } = -1;
    [BsonElement("stage_dates")] public List<DateTime> StageDates { get; set; } = [];

    /// <summary>Finished renewals, newest first. Kept here so that the new date and its record are saved together.</summary>
    [BsonElement("renewals")] public List<RenewalRecord> Renewals { get; set; } = [];

    public override string Title => Name;
}

[BsonIgnoreExtraElements]
public sealed class RenewalRecord
{
    [BsonElement("name")] public string Name { get; set; } = string.Empty;
    [BsonElement("expiry_type")] public string ExpiryType { get; set; } = string.Empty;
    [BsonElement("old_expiry")] public DateTime OldExpiry { get; set; }
    [BsonElement("new_expiry")] public DateTime NewExpiry { get; set; }
    [BsonElement("completed")] public DateTime Completed { get; set; }
    [BsonElement("completed_at")] public DateTime CompletedAt { get; set; }

    /// <summary>The responsible team of the settings at that time.</summary>
    [BsonElement("team")] public string Team { get; set; } = string.Empty;
    [BsonElement("by")] public string? By { get; set; }
    [BsonElement("cost")] public double? Cost { get; set; }
}
