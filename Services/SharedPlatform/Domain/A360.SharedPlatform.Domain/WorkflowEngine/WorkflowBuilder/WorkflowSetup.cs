using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.WorkflowEngine.WorkflowBuilder;

/// <summary>Workflow Builder › Settings: one per client. Until it is first saved the values below apply.</summary>
public sealed class WorkflowSetup : BaseEntity
{
    /// <summary>Due time of tasks whose step and SLA rules give none, in hours; none = no due time.</summary>
    [BsonElement("default_sla_hours")]
    public double? DefaultSlaHours { get; set; }

    /// <summary>The same as picked on the screen, e.g. "2 Business Days".</summary>
    [BsonElement("default_sla")]
    public string? DefaultSla { get; set; }

    /// <summary>Working calendar business days are counted in; none = every hour.</summary>
    [BsonElement("calendar_code")]
    public string? CalendarCode { get; set; }

    /// <summary>Prefix of new task numbers, unless a numbering rule is set up for them.</summary>
    [BsonElement("number_prefix")]
    public string NumberPrefix { get; set; } = "WI-";

    /// <summary>With <see cref="AutoArchive"/>: how long finished work stays in the lists.</summary>
    [BsonElement("retain_days")]
    public int RetainDays { get; set; } = 365;

    /// <summary>Older published versions may still be started by their number.</summary>
    [BsonElement("allow_parallel_versions")]
    public bool AllowParallelVersions { get; set; }

    /// <summary>Leave work finished more than <see cref="RetainDays"/> ago out of the lists (nothing is deleted).</summary>
    [BsonElement("auto_archive")]
    public bool AutoArchive { get; set; }

    [BsonElement("notify_on_start")]
    public bool NotifyOnStart { get; set; }

    [BsonElement("notify_on_complete")]
    public bool NotifyOnComplete { get; set; } = true;

    /// <summary>Also note the automatic steps in a run's history; decisions are always kept.</summary>
    [BsonElement("audit_trail")]
    public bool AuditTrail { get; set; } = true;

    /// <summary>Finished before this: left out of the lists; null = nothing is.</summary>
    public DateTime? ArchivedBefore(DateTime now) => AutoArchive ? now.AddDays(-RetainDays) : null;
}
