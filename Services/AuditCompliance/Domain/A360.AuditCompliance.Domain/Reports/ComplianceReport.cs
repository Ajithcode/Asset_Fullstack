using A360.AuditCompliance.Domain.ComplianceManagement;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.AuditCompliance.Domain.Reports;

/// <summary>A report of the library: what it covers, the figures of its last run and when it is due again. Status is Generated or Scheduled.</summary>
[BsonIgnoreExtraElements]
public sealed class ComplianceReport : ComplianceRecord
{
    [BsonElement("name")] public string Name { get; set; } = string.Empty;

    /// <summary>The key of its category, e.g. "capa".</summary>
    [BsonElement("group")] public string Group { get; set; } = string.Empty;
    [BsonElement("type")] public string Type { get; set; } = string.Empty;
    [BsonElement("from")] public DateTime From { get; set; }
    [BsonElement("to")] public DateTime To { get; set; }

    /// <summary>Set when it was made by somebody who only sees some sites or categories: nobody else may make it again, and other limited people don't see it.</summary>
    [BsonElement("limited_to")] public string? LimitedTo { get; set; }

    [BsonElement("generated_at")] public DateTime GeneratedAt { get; set; }

    /// <summary>The local day of <see cref="GeneratedAt"/>.</summary>
    [BsonElement("last_generated")] public DateTime LastGenerated { get; set; }
    [BsonElement("compliant")] public int Compliant { get; set; }
    [BsonElement("in_progress")] public int InProgress { get; set; }
    [BsonElement("non_compliant")] public int NonCompliant { get; set; }
    [BsonElement("not_applicable")] public int NotApplicable { get; set; }
    [BsonElement("trend")] public List<ReportMonth> Trend { get; set; } = [];

    /// <summary>The <see cref="ReportContent"/> of the last run.</summary>
    [BsonElement("content_id")] public string ContentId { get; set; } = string.Empty;

    [BsonElement("schedule")] public string? Schedule { get; set; }
    [BsonElement("next_due")] public DateTime? NextDue { get; set; }

    /// <summary>The first run asked for: later ones are counted from it, so that the 31st comes back after a shorter month.</summary>
    [BsonElement("first_due")] public DateTime? FirstDue { get; set; }
    [BsonElement("recipients")] public List<string> Recipients { get; set; } = [];

    [BsonIgnore] public override string Title => Name;
}

[BsonIgnoreExtraElements]
public sealed class ReportMonth
{
    /// <summary>yyyy-MM.</summary>
    [BsonElement("month")] public string Month { get; set; } = string.Empty;

    /// <summary>Null when nothing of that month can be judged.</summary>
    [BsonElement("percent")] public double? Percent { get; set; }
}

/// <summary>The table of a run, as it was then. Kept apart from the report because it can be large.</summary>
[BsonIgnoreExtraElements]
public sealed class ReportContent
{
    [BsonId] public string Id { get; set; } = string.Empty;

    /// <summary>The table as compressed JSON.</summary>
    [BsonElement("data")] public byte[] Data { get; set; } = [];
}
