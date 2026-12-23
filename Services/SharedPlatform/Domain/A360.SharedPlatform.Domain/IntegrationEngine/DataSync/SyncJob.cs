using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.IntegrationEngine.DataSync;

/// <summary>
/// Keeps a set of records (vendors, cost centres, employees, …) in step with an outside system.
/// <list type="bullet">
/// <item>Inbound: records are pulled from the system's API on a schedule (all, or only those changed since the last run),
/// or pushed in by the system with an API key; each is mapped and kept once per key in the job's synced records.</item>
/// <item>Outbound: records handed to the job are mapped and sent, one call each, to the system's API; only new or changed
/// ones are sent.</item>
/// </list>
/// Status (BaseEntity): Active or Inactive (<see cref="SyncJobStatus"/>); inactive jobs don't run or take records.
/// </summary>
public sealed class SyncJob : BaseEntity
{
    [BsonElement("code")]
    public string Code { get; set; } = null!;

    [BsonElement("name")]
    public string Name { get; set; } = null!;

    [BsonElement("description")]
    public string? Description { get; set; }

    [BsonElement("system_id")]
    public string SystemId { get; set; } = null!;

    [BsonElement("system_code")]
    public string SystemCode { get; set; } = null!;

    /// <summary>See <see cref="IntegrationDirections"/>.</summary>
    [BsonElement("direction")]
    public string Direction { get; set; } = IntegrationDirections.Inbound;

    /// <summary>What is synced, e.g. Vendors.</summary>
    [BsonElement("entity")]
    public string Entity { get; set; } = null!;

    /// <summary>Inbound and bi-directional: the operation listing records (none: push only). Outbound: the operation each record is sent to.</summary>
    [BsonElement("endpoint_code")]
    public string? EndpointCode { get; set; }

    /// <summary>Bi-directional: the operation each changed Asset360 record is sent to.</summary>
    [BsonElement("outbound_endpoint_code")]
    public string? OutboundEndpointCode { get; set; }

    /// <summary>The Asset360 module the records belong to (Asset360, People360, …).</summary>
    [BsonElement("target_module")]
    public string? TargetModule { get; set; }

    /// <summary>The kind of record (Asset, Employee, Work Order, …).</summary>
    [BsonElement("record_type")]
    public string? RecordType { get; set; }

    /// <summary>Bi-directional: which side wins when a record changed on both, see <see cref="SyncConflictRules"/>.</summary>
    [BsonElement("conflict_rule")]
    public string ConflictRule { get; set; } = SyncConflictRules.SourceSystem;

    /// <summary>Only records matching all of these are kept or sent (on the mapped record).</summary>
    [BsonElement("filters")]
    public List<SyncFilter> Filters { get; set; } = [];

    /// <summary>A failed run is tried again this many times, after the waits in <see cref="RetryDelaysMinutes"/>.</summary>
    [BsonElement("retry_attempts")]
    public int RetryAttempts { get; set; }

    [BsonElement("retry_delays_minutes")]
    public List<int> RetryDelaysMinutes { get; set; } = [];

    /// <summary>Failed runs in a row (retries count them).</summary>
    [BsonElement("failed_runs_in_a_row")]
    public int FailedRunsInARow { get; set; }

    /// <summary>Runs once a day at this time (HH:mm) instead of every <see cref="IntervalMinutes"/>.</summary>
    [BsonElement("daily_at")]
    public string? DailyAt { get; set; }

    /// <summary>With <see cref="DailyAt"/>: only on this day of the week (0 Sunday … 6 Saturday).</summary>
    [BsonElement("weekly_on")]
    public int? WeeklyOn { get; set; }

    /// <summary>With <see cref="DailyAt"/>: only on this day of the month (the last day in shorter months).</summary>
    [BsonElement("monthly_on")]
    public int? MonthlyOn { get; set; }

    /// <summary>Records handed over are sent at once, pushed ones kept at once, and the job's API is asked every minute.</summary>
    [BsonElement("real_time")]
    public bool RealTime { get; set; }

    /// <summary>Time zone of <see cref="DailyAt"/> (IANA or Windows id; none: UTC).</summary>
    [BsonElement("schedule_time_zone")]
    public string? ScheduleTimeZone { get; set; }

    /// <summary>The mapped field that identifies a record.</summary>
    [BsonElement("key_field")]
    public string KeyField { get; set; } = null!;

    [BsonElement("fields")]
    public List<IntegrationFieldMapping> Fields { get; set; } = [];

    /// <summary>See <see cref="SyncModes"/> (inbound pulls).</summary>
    [BsonElement("mode")]
    public string Mode { get; set; } = SyncModes.Full;

    /// <summary>Incremental: the mapped field holding when a record last changed (ISO date or sortable text).</summary>
    [BsonElement("watermark_field")]
    public string? WatermarkField { get; set; }

    /// <summary>Incremental: the query parameter the last watermark is sent in.</summary>
    [BsonElement("watermark_param")]
    public string? WatermarkParam { get; set; }

    /// <summary>The highest watermark seen so far.</summary>
    [BsonElement("watermark")]
    public string? Watermark { get; set; }

    /// <summary>Full inbound pull: records the system no longer lists are marked deleted.</summary>
    [BsonElement("delete_missing")]
    public bool DeleteMissing { get; set; }

    /// <summary>Runs every this many minutes; none: only by hand (or by push).</summary>
    [BsonElement("interval_minutes")]
    public int? IntervalMinutes { get; set; }

    [BsonElement("next_run_at")]
    public DateTime? NextRunAt { get; set; }

    /// <summary>While a run is going: until when it owns the job.</summary>
    [BsonElement("lease_until")]
    public DateTime? LeaseUntil { get; set; }

    [BsonElement("last_run_at")]
    public DateTime? LastRunAt { get; set; }

    [BsonElement("last_run_number")]
    public string? LastRunNumber { get; set; }

    [BsonElement("last_run_status")]
    public string? LastRunStatus { get; set; }

    [BsonElement("max_records_per_run")]
    public int MaxRecordsPerRun { get; set; } = 10000;
}

public static class SyncJobStatus
{
    public const string Active = "Active";
    public const string Inactive = "Inactive";

    public static readonly string[] All = [Active, Inactive];
}

/// <summary>One condition on a mapped record: Field Operator Value.</summary>
public sealed class SyncFilter
{
    [BsonElement("field")]
    public string Field { get; set; } = null!;

    /// <summary>See <see cref="SyncFilterOperators"/>.</summary>
    [BsonElement("operator")]
    public string Operator { get; set; } = SyncFilterOperators.Is;

    /// <summary>In / NotIn: values separated by commas.</summary>
    [BsonElement("value")]
    public string? Value { get; set; }
}

public static class SyncFilterOperators
{
    public const string Is = "Equals";
    public const string IsNot = "NotEquals";
    public const string In = "In";
    public const string NotIn = "NotIn";
    public const string Contains = "Contains";
    public const string StartsWith = "StartsWith";
    public const string Exists = "Exists";
    public const string Missing = "Missing";

    public static readonly string[] All = [Is, IsNot, In, NotIn, Contains, StartsWith, Exists, Missing];
}

public static class SyncConflictRules
{
    /// <summary>The outside system is the source of truth: its change replaces an Asset360 change still waiting to be sent.</summary>
    public const string SourceSystem = "SourceSystem";

    /// <summary>Asset360 is the source of truth: a record waiting to be sent keeps its Asset360 values.</summary>
    public const string Asset360 = "Asset360";

    /// <summary>The later change wins: the outside record's change time (the job's change-time field, or when it was read) against Asset360's.</summary>
    public const string LatestUpdate = "LatestUpdate";

    /// <summary>Both versions are kept and nothing is sent until a person chooses.</summary>
    public const string ManualReview = "ManualReview";

    public static readonly string[] All = [SourceSystem, Asset360, LatestUpdate, ManualReview];

    public static string Label(string rule, string? systemName) => rule switch
    {
        Asset360 => "Source of Truth – Asset360",
        LatestUpdate => "Latest Update Wins",
        ManualReview => "Manual Review",
        _ => $"Source of Truth – {systemName ?? "source system"}"
    };
}

public static class SyncModes
{
    public const string Full = "Full";
    public const string Incremental = "Incremental";

    public static readonly string[] All = [Full, Incremental];
}
