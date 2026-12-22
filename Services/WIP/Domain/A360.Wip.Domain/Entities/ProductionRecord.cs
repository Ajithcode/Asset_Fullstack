using MongoDB.Bson.Serialization.Attributes;
using A360.Domain.Entities;

namespace A360.Wip.Domain.Entities;

/// <summary>
/// A production run (e.g. PRO-2026-0148: JO-000784, Conveyor Assembly, Fabrication on Line A, 3,000 planned).
/// Output (actual and rejected quantity, downtime) is recorded on it; yield, reject rate and OEE are worked out from
/// those. Status: Planned → In Progress ⇄ On Hold → Completed, or Cancelled.
/// </summary>
[BsonIgnoreExtraElements]
public class ProductionRecord : BaseEntity
{
    /// <summary>PRO-YYYY-NNNN.</summary>
    [BsonElement("production_no")]
    public string ProductionNo { get; set; } = null!;

    [BsonElement("job_id")]
    public string? JobId { get; set; }

    [BsonElement("job_order_no")]
    public string? JobOrderNo { get; set; }

    [BsonElement("job_name")]
    public string? JobName { get; set; }

    [BsonElement("product")]
    public string Product { get; set; } = null!;

    [BsonElement("batch_no")]
    public string? BatchNo { get; set; }

    /// <summary>Fabrication, Assembly, Machining, Casting, …</summary>
    [BsonElement("process")]
    public string? Process { get; set; }

    /// <summary>Line / Work Center, e.g. Line A, CNC Line.</summary>
    [BsonElement("line")]
    public string? Line { get; set; }

    [BsonElement("planned_qty")]
    public double PlannedQty { get; set; }

    /// <summary>Everything produced, good and rejected.</summary>
    [BsonElement("actual_qty")]
    public double ActualQty { get; set; }

    [BsonElement("reject_qty")]
    public double RejectQty { get; set; }

    [BsonElement("unit")]
    public string Unit { get; set; } = ProductionDefaults.Unit;

    [BsonElement("planned_start")]
    public DateTime? PlannedStart { get; set; }

    [BsonElement("planned_end")]
    public DateTime? PlannedEnd { get; set; }

    [BsonElement("started_at")]
    public DateTime? StartedAt { get; set; }

    [BsonElement("ended_at")]
    public DateTime? EndedAt { get; set; }

    /// <summary>Stoppages during the run, in minutes (for OEE availability).</summary>
    [BsonElement("downtime_minutes")]
    public double DowntimeMinutes { get; set; }

    [BsonElement("asset_id")]
    public string? AssetId { get; set; }

    [BsonElement("remarks")]
    public string? Remarks { get; set; }

    [BsonElement("deleted_at")]
    public DateTime? DeletedAt { get; set; }

    /// <summary>Who owns the run (defaults to the job order's assignee).</summary>
    [BsonElement("owner")]
    public string? Owner { get; set; }

    /// <summary>Flagged At Risk from the status menu (At Risk is otherwise derived from yield); any other status clears it.</summary>
    [BsonElement("at_risk_flag")]
    public bool AtRiskFlag { get; set; }

    [BsonElement("reject_log")]
    public List<ProductionRejectEntry> RejectLog { get; set; } = [];

    [BsonElement("attachments")]
    public List<ProductionAttachment> Attachments { get; set; } = [];

    [BsonElement("history")]
    public List<ProductionHistoryEntry> History { get; set; } = [];
}

[BsonIgnoreExtraElements]
public class ProductionRejectEntry
{
    [BsonElement("at")]
    public DateTime At { get; set; }

    [BsonElement("reason")]
    public string Reason { get; set; } = null!;

    [BsonElement("qty")]
    public double Qty { get; set; }

    [BsonElement("by")]
    public string? By { get; set; }

    /// <summary>True when good units were re-classified as rejects (actual unchanged); false when new rejected units were produced.</summary>
    [BsonElement("from_good")]
    public bool FromGood { get; set; }
}

/// <summary>A file on a run (stored by the Media service; only the metadata is kept here).</summary>
[BsonIgnoreExtraElements]
public class ProductionAttachment
{
    [BsonElement("id")]
    public string Id { get; set; } = null!;

    [BsonElement("file_name")]
    public string FileName { get; set; } = null!;

    [BsonElement("url")]
    public string? Url { get; set; }

    [BsonElement("size")]
    public long? Size { get; set; }

    [BsonElement("kind")]
    public string? Kind { get; set; }

    [BsonElement("uploaded_by")]
    public string? UploadedBy { get; set; }

    [BsonElement("uploaded_at")]
    public DateTime UploadedAt { get; set; }
}

[BsonIgnoreExtraElements]
public class ProductionHistoryEntry
{
    [BsonElement("at")]
    public DateTime At { get; set; }

    [BsonElement("by")]
    public string? By { get; set; }

    [BsonElement("text")]
    public string Text { get; set; } = null!;
}

public static class ProductionStatuses
{
    public const string Planned = "Planned";
    public const string InProgress = "In Progress";
    public const string OnHold = "On Hold";
    public const string Completed = "Completed";
    public const string Cancelled = "Cancelled";

    /// <summary>Shown, never stored: running or completed with yield under <see cref="ProductionDefaults.AtRiskYield"/>.</summary>
    public const string AtRisk = "At Risk";

    public static readonly string[] Stored = [Planned, InProgress, OnHold, Completed, Cancelled];

    public static readonly string[] All = [Planned, InProgress, OnHold, AtRisk, Completed, Cancelled];

    public static string? Normalize(string? value)
    {
        var text = value?.Trim().Replace("_", " ").Replace("-", " ");
        return All.FirstOrDefault(s => string.Equals(s, text, StringComparison.OrdinalIgnoreCase)
            || string.Equals(s.Replace(" ", string.Empty), text, StringComparison.OrdinalIgnoreCase));
    }

    public static bool CanMove(string from, string to) => from switch
    {
        Planned => to is InProgress or Cancelled,
        InProgress => to is OnHold or Completed or Cancelled,
        OnHold => to is InProgress or Cancelled,
        Completed => to is InProgress,
        _ => false
    };
}

public static class ProductionDefaults
{
    public const string Prefix = "PRO-";
    public const string Unit = "Units";

    /// <summary>Yield (%) under which a running or completed run shows At Risk.</summary>
    public const double AtRiskYield = 90;

    public static readonly string[] Processes = ["Fabrication", "Assembly", "Machining", "Casting", "Welding", "Painting", "Packaging"];

    public static readonly string[] Lines = ["Line A", "Line B", "Line C", "CNC Line"];

    public const string DefaultProcess = "Fabrication";
    public const string DefaultLine = "Line A";
}
