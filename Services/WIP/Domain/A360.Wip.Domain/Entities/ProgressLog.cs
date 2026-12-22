using MongoDB.Bson.Serialization.Attributes;
using A360.Domain.Entities;

namespace A360.Wip.Domain.Entities;

/// <summary>
/// One progress update on a Job Order (e.g. PLG-000123: JO-000784 at Installation, 72%, On Track). The Progress Log
/// screen shows each job order with its latest update. Updates do not change the job order itself.
/// </summary>
[BsonIgnoreExtraElements]
public class ProgressLog : BaseEntity
{
    /// <summary>PLG-NNNNNN.</summary>
    [BsonElement("log_id")]
    public string LogId { get; set; } = null!;

    /// <summary>The Job Order's id.</summary>
    [BsonElement("job_id")]
    public string? JobId { get; set; }

    [BsonElement("job_order_no")]
    public string? JobOrderNo { get; set; }

    [BsonElement("job_name")]
    public string? JobName { get; set; }

    /// <summary>The job's process, e.g. Production, Maintenance, Inspection.</summary>
    [BsonElement("process")]
    public string? Process { get; set; }

    /// <summary>Stage / Routing, e.g. Preparation, Installation, Commissioning.</summary>
    [BsonElement("stage")]
    public string? Stage { get; set; }

    [BsonElement("task_id")]
    public string? TaskId { get; set; }

    [BsonElement("task_name")]
    public string? TaskName { get; set; }

    [BsonElement("timestamp")]
    public DateTime? Timestamp { get; set; }

    [BsonElement("progress_percentage")]
    public double? ProgressPercentage { get; set; }

    /// <summary>In Progress, On Track, At Risk, Delayed, On Hold or Completed, as reported.</summary>
    [BsonElement("update_status")]
    public string? UpdateStatus { get; set; }

    /// <summary>Manual, Device or System.</summary>
    [BsonElement("update_source")]
    public string? UpdateSource { get; set; }

    [BsonElement("remarks")]
    public string? Remarks { get; set; }

    [BsonElement("sensor_data")]
    public string? SensorData { get; set; }

    [BsonElement("asset_id")]
    public string? AssetId { get; set; }

    [BsonElement("asset_name")]
    public string? AssetName { get; set; }

    [BsonElement("deleted_at")]
    public DateTime? DeletedAt { get; set; }

    /// <summary>Completion of the stage itself (100 when the stage was marked complete); null when not reported.</summary>
    [BsonElement("stage_percent")]
    public double? StagePercent { get; set; }
}

/// <summary>Evidence on a job's progress (photo, video or document). The file itself lives in the Media service.</summary>
[BsonIgnoreExtraElements]
public class ProgressAttachment : BaseEntity
{
    [BsonElement("job_id")]
    public string JobId { get; set; } = null!;

    [BsonElement("job_order_no")]
    public string? JobOrderNo { get; set; }

    /// <summary>The progress update it belongs to, if any.</summary>
    [BsonElement("log_id")]
    public string? LogId { get; set; }

    [BsonElement("file_name")]
    public string FileName { get; set; } = null!;

    [BsonElement("url")]
    public string? Url { get; set; }

    /// <summary>photo, video or document.</summary>
    [BsonElement("kind")]
    public string Kind { get; set; } = "document";

    [BsonElement("label")]
    public string? Label { get; set; }

    [BsonElement("size")]
    public long? Size { get; set; }

    [BsonElement("uploaded_by")]
    public string? UploadedBy { get; set; }

    [BsonElement("uploaded_at")]
    public DateTime UploadedAt { get; set; }
}

public static class ProgressStatuses
{
    public const string NotStarted = "Not Started";
    public const string InProgress = "In Progress";
    public const string OnTrack = "On Track";
    public const string AtRisk = "At Risk";
    public const string Delayed = "Delayed";
    public const string OnHold = "On Hold";
    public const string Completed = "Completed";

    /// <summary>What an update may report.</summary>
    public static readonly string[] Reportable = [InProgress, OnTrack, AtRisk, Delayed, OnHold, Completed];

    /// <summary>What a job row may show.</summary>
    public static readonly string[] All = [NotStarted, InProgress, OnTrack, AtRisk, Delayed, OnHold, Completed];

    public static string? Normalize(string? value)
    {
        var text = value?.Trim().Replace("_", " ").Replace("-", " ");
        return All.FirstOrDefault(s => string.Equals(s, text, StringComparison.OrdinalIgnoreCase)
            || string.Equals(s.Replace(" ", string.Empty), text, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>A job more than this many points behind its planned progress is At Risk.</summary>
    public const double AtRiskLag = 20;
}

public static class ProgressDefaults
{
    public const string Prefix = "PLG-";

    public static readonly string[] Stages =
        ["Preparation", "Installation", "Commissioning", "Testing", "Inspection", "Dismantling", "Closure"];

    public const string DefaultStage = "Preparation";

    /// <summary>The Progress Log screen's stage strip, in order.</summary>
    public static readonly string[] ScreenStages = ["Preparation", "Dismantling", "Installation", "Testing", "Commissioning"];

    public static readonly string[] AttachmentKinds = ["photo", "video", "document"];
}
