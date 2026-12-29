using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.ReportAnalytics.Domain.Entities;

/// <summary>
/// A KPI the organization added to the KPI Dashboard, or its own target, owner and name for a built-in one. Shared by the tenant.
/// </summary>
[BsonIgnoreExtraElements]
public class KpiDefinition : BaseEntity
{
    /// <summary>The built-in id (e.g. health) or custom-0001.</summary>
    [BsonElement("kpi_id")]
    public string KpiId { get; set; } = string.Empty;

    [BsonElement("is_custom")]
    public bool IsCustom { get; set; }

    [BsonElement("name")]
    public string Name { get; set; } = string.Empty;

    [BsonElement("module")]
    public string Module { get; set; } = string.Empty;

    [BsonElement("unit")]
    public string Unit { get; set; } = string.Empty;

    /// <summary>Entered by hand for custom KPIs; built-in ones are always calculated.</summary>
    [BsonElement("value")]
    [BsonIgnoreIfNull]
    public double? Value { get; set; }

    [BsonElement("target")]
    public double Target { get; set; }

    /// <summary>higher or lower: which side of the target is good.</summary>
    [BsonElement("direction")]
    public string Direction { get; set; } = string.Empty;

    [BsonElement("owner")]
    [BsonIgnoreIfNull]
    public string? Owner { get; set; }

    /// <summary>When the owner's next review is due.</summary>
    [BsonElement("due_date")]
    [BsonIgnoreIfNull]
    public DateTime? DueDate { get; set; }
}

public class KpiBoardItem
{
    [BsonElement("id")]
    public string Id { get; set; } = string.Empty;

    [BsonElement("visible")]
    public bool Visible { get; set; } = true;
}

/// <summary>A user's arrangement of a built-in KPI view (executive, operations …), or a view of their own (custom:…).</summary>
[BsonIgnoreExtraElements]
public class KpiBoard : BaseEntity
{
    [BsonElement("board_key")]
    public string BoardKey { get; set; } = string.Empty;

    [BsonElement("owner_id")]
    public string OwnerId { get; set; } = string.Empty;

    [BsonElement("label")]
    public string Label { get; set; } = string.Empty;

    [BsonElement("items")]
    public List<KpiBoardItem> Items { get; set; } = [];
}
