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

    /// <summary>Inbound: the operation listing records (none: push only). Outbound: the operation each record is sent to.</summary>
    [BsonElement("endpoint_code")]
    public string? EndpointCode { get; set; }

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

public static class SyncModes
{
    public const string Full = "Full";
    public const string Incremental = "Incremental";

    public static readonly string[] All = [Full, Incremental];
}
