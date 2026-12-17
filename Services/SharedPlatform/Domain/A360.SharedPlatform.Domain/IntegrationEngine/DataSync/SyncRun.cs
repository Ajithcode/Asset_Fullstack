using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.IntegrationEngine.DataSync;

/// <summary>One run of a sync job (scheduled, by hand, or a push): what it read, created, changed, sent and why records failed.
/// Status (BaseEntity): <see cref="SyncRunStatus"/>.</summary>
public sealed class SyncRun : BaseEntity
{
    [BsonElement("number")]
    public string Number { get; set; } = null!;

    [BsonElement("job_id")]
    public string JobId { get; set; } = null!;

    [BsonElement("job_code")]
    public string JobCode { get; set; } = null!;

    [BsonElement("direction")]
    public string Direction { get; set; } = null!;

    /// <summary>See <see cref="IntegrationTriggers"/> (Schedule, Manual, Inbound).</summary>
    [BsonElement("trigger")]
    public string Trigger { get; set; } = null!;

    [BsonElement("started_at")]
    public DateTime StartedAt { get; set; }

    [BsonElement("finished_at")]
    public DateTime? FinishedAt { get; set; }

    [BsonElement("read")]
    public int Read { get; set; }

    [BsonElement("created")]
    public int Created { get; set; }

    [BsonElement("updated")]
    public int Updated { get; set; }

    [BsonElement("unchanged")]
    public int Unchanged { get; set; }

    [BsonElement("deleted")]
    public int Deleted { get; set; }

    [BsonElement("sent")]
    public int Sent { get; set; }

    [BsonElement("failed")]
    public int Failed { get; set; }

    /// <summary>Left out by the job's filters.</summary>
    [BsonElement("skipped")]
    public int Skipped { get; set; }

    /// <summary>Bi-directional: changed on both sides; settled by the job's conflict rule.</summary>
    [BsonElement("conflicts")]
    public int Conflicts { get; set; }

    /// <summary>A retry of a failed run (which try).</summary>
    [BsonElement("retry")]
    public int? Retry { get; set; }

    /// <summary>The first 100 record failures.</summary>
    [BsonElement("errors")]
    public List<SyncRunError> Errors { get; set; } = [];

    /// <summary>Why the whole run failed.</summary>
    [BsonElement("message")]
    public string? Message { get; set; }

    [BsonElement("watermark_before")]
    public string? WatermarkBefore { get; set; }

    [BsonElement("watermark_after")]
    public string? WatermarkAfter { get; set; }
}

public sealed class SyncRunError
{
    [BsonElement("key")]
    public string? Key { get; set; }

    [BsonElement("message")]
    public string Message { get; set; } = null!;
}

public static class SyncRunStatus
{
    public const string Running = "Running";
    public const string Succeeded = "Succeeded";
    public const string CompletedWithErrors = "CompletedWithErrors";
    public const string Failed = "Failed";

    public static readonly string[] All = [Running, Succeeded, CompletedWithErrors, Failed];
}
