using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.ReportAnalytics.Domain.Entities;

public class ExportFilterRule
{
    [BsonElement("field")]
    public string Field { get; set; } = string.Empty;

    [BsonElement("operator")]
    public string Operator { get; set; } = string.Empty;

    [BsonElement("value")]
    public string Value { get; set; } = string.Empty;
}

/// <summary>An export set up on the Data Export / API screen. Status is Active, Paused or Draft; the outcome of its last run is kept beside it.</summary>
[BsonIgnoreExtraElements]
public class ExportJob : BaseEntity
{
    [BsonElement("job_id")]
    public string JobId { get; set; } = string.Empty;

    [BsonElement("name")]
    public string Name { get; set; } = string.Empty;

    [BsonElement("dataset_id")]
    public string DatasetId { get; set; } = string.Empty;

    [BsonElement("format")]
    public string Format { get; set; } = string.Empty;

    [BsonElement("delivery")]
    public string Delivery { get; set; } = string.Empty;

    [BsonElement("target")]
    public string Target { get; set; } = string.Empty;

    [BsonElement("frequency")]
    public string Frequency { get; set; } = string.Empty;

    /// <summary>As the screen writes it: "02:00", "Mon 02:00", "15" (minute of the hour), Manual. Gulf Standard Time.</summary>
    [BsonElement("time")]
    public string Time { get; set; } = string.Empty;

    [BsonElement("fields")]
    public List<string> Fields { get; set; } = [];

    [BsonElement("filters")]
    public List<ExportFilterRule> Filters { get; set; } = [];

    /// <summary>Encrypted exports are never attached to an email; recipients are told to download them after signing in.</summary>
    [BsonElement("encrypted")]
    public bool Encrypted { get; set; }

    [BsonElement("last_run_at")]
    public DateTime? LastRunAt { get; set; }

    [BsonElement("last_result")]
    public string? LastResult { get; set; }

    [BsonElement("last_error")]
    public string? LastError { get; set; }

    [BsonElement("last_size_bytes")]
    public long LastSizeBytes { get; set; }

    [BsonElement("next_run_at")]
    public DateTime? NextRunAt { get; set; }

    /// <summary>Set while a run is in progress, so two servers (or two clicks) never run it twice.</summary>
    [BsonElement("running_since")]
    public DateTime? RunningSince { get; set; }
}

[BsonIgnoreExtraElements]
public class ExportRun : BaseEntity
{
    [BsonElement("job_id")]
    public string JobId { get; set; } = string.Empty;

    [BsonElement("job_name")]
    public string JobName { get; set; } = string.Empty;

    [BsonElement("started_at")]
    public DateTime StartedAt { get; set; }

    [BsonElement("finished_at")]
    public DateTime FinishedAt { get; set; }

    /// <summary>Success or Failed.</summary>
    [BsonElement("result")]
    public string Result { get; set; } = string.Empty;

    [BsonElement("error")]
    public string? Error { get; set; }

    [BsonElement("rows")]
    public int Rows { get; set; }

    [BsonElement("size_bytes")]
    public long SizeBytes { get; set; }

    /// <summary>The user who started it, or Schedule.</summary>
    [BsonElement("trigger")]
    public string Trigger { get; set; } = string.Empty;
}

/// <summary>An external API the organization registered. Secrets are never accepted or stored.</summary>
[BsonIgnoreExtraElements]
public class ExportConnection : BaseEntity
{
    [BsonElement("connection_id")]
    public string ConnectionId { get; set; } = string.Empty;

    [BsonElement("name")]
    public string Name { get; set; } = string.Empty;

    [BsonElement("type")]
    public string Type { get; set; } = string.Empty;

    [BsonElement("base_url")]
    public string BaseUrl { get; set; } = string.Empty;

    [BsonElement("auth")]
    public string Auth { get; set; } = string.Empty;

    /// <summary>Of the last test: Connected, Warning or Disconnected; null before the first one.</summary>
    [BsonElement("last_result")]
    public string? LastResult { get; set; }

    [BsonElement("last_message")]
    public string? LastMessage { get; set; }

    [BsonElement("last_tested_at")]
    public DateTime? LastTestedAt { get; set; }

    [BsonElement("certificate_expires_at")]
    public DateTime? CertificateExpiresAt { get; set; }

    [BsonElement("tests")]
    public int Tests { get; set; }

    [BsonElement("tests_passed")]
    public int TestsPassed { get; set; }
}

/// <summary>One line of the screen's access log.</summary>
[BsonIgnoreExtraElements]
public class ExportAccessLog : BaseEntity
{
    [BsonElement("at")]
    public DateTime At { get; set; }

    [BsonElement("actor")]
    public string Actor { get; set; } = string.Empty;

    [BsonElement("action")]
    public string Action { get; set; } = string.Empty;

    [BsonElement("resource")]
    public string Resource { get; set; } = string.Empty;

    [BsonElement("client")]
    public string Client { get; set; } = string.Empty;

    [BsonElement("ip")]
    public string Ip { get; set; } = string.Empty;

    /// <summary>Success or Failed.</summary>
    [BsonElement("result")]
    public string Result { get; set; } = string.Empty;
}
