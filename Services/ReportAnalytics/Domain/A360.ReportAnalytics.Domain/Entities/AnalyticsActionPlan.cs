using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.ReportAnalytics.Domain.Entities;

/// <summary>An action plan raised from an insight on a Reports &amp; Analytics page. Shared by the tenant.</summary>
[BsonIgnoreExtraElements]
public class AnalyticsActionPlan : BaseEntity
{
    /// <summary>AP-2026-00001.</summary>
    [BsonElement("plan_id")]
    public string PlanId { get; set; } = string.Empty;

    /// <summary>The page it was raised on, e.g. inventory-analytics.</summary>
    [BsonElement("page")]
    public string Page { get; set; } = string.Empty;

    [BsonElement("title")]
    public string Title { get; set; } = string.Empty;

    [BsonElement("owner")]
    public string Owner { get; set; } = string.Empty;

    [BsonElement("due_date")]
    public DateTime DueDate { get; set; }

    [BsonElement("priority")]
    public string Priority { get; set; } = string.Empty;

    [BsonElement("notes")]
    [BsonIgnoreIfNull]
    public string? Notes { get; set; }

    /// <summary>The insight's text when the plan was raised.</summary>
    [BsonElement("context")]
    [BsonIgnoreIfNull]
    public string? Context { get; set; }
}
