using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.IotEngine.DataProcessing;

/// <summary>Data Processing of one client: which steps run, where results go, how long data is kept and the intake limits.</summary>
public sealed class IotProcessingSettings
{
    /// <summary>Calibrate numbers (scale, offset, decimals of the device's metric); off: kept as sent.</summary>
    [BsonElement("normalize")]
    public bool Normalize { get; set; } = true;

    /// <summary>Put the device's asset and site on each reading.</summary>
    [BsonElement("enrich")]
    public bool Enrich { get; set; } = true;

    /// <summary>Hourly and daily roll-ups (the Warm and Cold tiers).</summary>
    [BsonElement("aggregate")]
    public bool Aggregate { get; set; } = true;

    /// <summary>Valid ranges and repeats without a message id.</summary>
    [BsonElement("quality_checks")]
    public bool QualityChecks { get; set; } = true;

    /// <summary>Keep readings; off: only latest values and events.</summary>
    [BsonElement("storage_output")]
    public bool StorageOutput { get; set; } = true;

    /// <summary>Pass events on: notifications, incidents, work order requests.</summary>
    [BsonElement("modules_output")]
    public bool ModulesOutput { get; set; } = true;

    /// <summary>Answer reading queries (GET /readings, /readings/aggregate).</summary>
    [BsonElement("api_output")]
    public bool ApiOutput { get; set; } = true;

    /// <summary>Raw readings; none: the service's limit.</summary>
    [BsonElement("hot_days")]
    [BsonIgnoreIfNull]
    public int? HotDays { get; set; }

    [BsonElement("warm_days")]
    public int WarmDays { get; set; } = 365;

    [BsonElement("cold_days")]
    public int ColdDays { get; set; } = 2555;

    /// <summary>Messages in one call; none: the service's limit.</summary>
    [BsonElement("batch_size")]
    [BsonIgnoreIfNull]
    public int? BatchSize { get; set; }

    /// <summary>Processing slower than this (ms per batch) shows as degraded.</summary>
    [BsonElement("max_latency_ms")]
    public int MaxLatencyMs { get; set; } = 1000;

    /// <summary>The same values from a device within this time count once, when it sends no message id; 0: off.</summary>
    [BsonElement("dedupe_seconds")]
    public int DedupeSeconds { get; set; }

    /// <summary>Don't keep refused messages (they are still counted).</summary>
    [BsonElement("drop_invalid")]
    public bool DropInvalid { get; set; }

    /// <summary>Ask senders to wait (429) when more than the service's messages per minute arrive.</summary>
    [BsonElement("backpressure")]
    public bool Backpressure { get; set; }
}

/// <summary>What the pipeline did for a client in one minute. Times are per message: a batch's time × its messages.</summary>
public sealed class IotPipelineMinute
{
    [BsonId]
    public string Id { get; set; } = null!;

    [BsonElement("client_id")]
    public string? ClientId { get; set; }

    [BsonElement("minute")]
    public DateTime Minute { get; set; }

    [BsonElement("received")]
    public long Received { get; set; }

    [BsonElement("processed")]
    public long Processed { get; set; }

    [BsonElement("duplicates")]
    public long Duplicates { get; set; }

    [BsonElement("rejected")]
    public long Rejected { get; set; }

    [BsonElement("ingest_ms")]
    public double IngestMs { get; set; }

    [BsonElement("normalize_ms")]
    public double NormalizeMs { get; set; }

    [BsonElement("enrich_ms")]
    public double EnrichMs { get; set; }

    [BsonElement("process_ms")]
    public double ProcessMs { get; set; }

    [BsonElement("distribute_ms")]
    public double DistributeMs { get; set; }
}
