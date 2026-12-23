using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.ReportingEngine.ExportApi;

/// <summary>
/// A client's own reporting settings (Export / API › Settings, Dashboards › Refresh Settings). One per client; anything
/// not set follows the service's settings.
/// </summary>
public sealed class ReportingClientSettings : BaseEntity
{
    /// <summary><see cref="ExportFormats"/>; used when an export names no format.</summary>
    [BsonElement("default_format")]
    public string? DefaultFormat { get; set; }

    /// <summary>Export files are kept this many days.</summary>
    [BsonElement("retention_days")]
    public int? RetentionDays { get; set; }

    /// <summary>Calls an API key may make in an hour.</summary>
    [BsonElement("rate_limit_per_hour")]
    public int? RateLimitPerHour { get; set; }

    /// <summary>Addresses ("52.18.4.10") and ranges ("10.0.0.0/24") the API may be called from; empty for anywhere.</summary>
    [BsonElement("ip_allowlist")]
    public List<string> IpAllowlist { get; set; } = [];

    /// <summary>PDF exports carry "CONFIDENTIAL" across every page.</summary>
    [BsonElement("watermark")]
    public bool Watermark { get; set; }

    /// <summary>Seconds between refreshes of an open dashboard; 0 for only by hand.</summary>
    [BsonElement("refresh_seconds")]
    public int? RefreshSeconds { get; set; }

    /// <summary>Seconds a dashboard's figures may be reused for the same person; 0 for never.</summary>
    [BsonElement("cache_seconds")]
    public int? CacheSeconds { get; set; }

    [BsonElement("refresh_on_open")]
    public bool? RefreshOnOpen { get; set; }
}

/// <summary>One call to the external API with a key (Usage &amp; Logs). MongoDB removes it when it expires.</summary>
public sealed class ReportApiCall : BaseEntity
{
    [BsonElement("at")]
    public DateTime At { get; set; }

    [BsonElement("method")]
    public string Method { get; set; } = null!;

    [BsonElement("path")]
    public string Path { get; set; } = null!;

    [BsonElement("status_code")]
    public int StatusCode { get; set; }

    [BsonElement("took_ms")]
    public long TookMs { get; set; }

    [BsonElement("api_key_id")]
    public string ApiKeyId { get; set; } = null!;

    [BsonElement("api_key_name")]
    public string ApiKeyName { get; set; } = null!;

    [BsonElement("ip_address")]
    public string? IpAddress { get; set; }

    [BsonElement("error")]
    public string? Error { get; set; }

    [BsonElement("expires_at")]
    public DateTime ExpiresAt { get; set; }
}

/// <summary>
/// A data feed: a report's rows sent to another system's web address on a timetable. It runs with the permissions its
/// owner had when it was last saved, never more. Status (BaseEntity): Active or Paused. Code FED-001.
/// </summary>
public sealed class ReportDataFeed : BaseEntity
{
    [BsonElement("code")]
    public string Code { get; set; } = null!;

    [BsonElement("name")]
    public string Name { get; set; } = null!;

    [BsonElement("report_code")]
    public string ReportCode { get; set; } = null!;

    [BsonElement("report_name")]
    public string? ReportName { get; set; }

    /// <summary>json or csv.</summary>
    [BsonElement("format")]
    public string Format { get; set; } = ExportFormats.Json;

    /// <summary>The address the rows are posted to.</summary>
    [BsonElement("url")]
    public string Url { get; set; } = null!;

    /// <summary>Sent as "Authorization: Bearer …"; encrypted.</summary>
    [BsonElement("token_protected")]
    public string? TokenProtected { get; set; }

    /// <summary><see cref="FeedFrequencies"/>.</summary>
    [BsonElement("frequency")]
    public string Frequency { get; set; } = FeedFrequencies.Daily;

    [BsonElement("time_zone")]
    public string TimeZone { get; set; } = "UTC";

    [BsonElement("next_run_at")]
    public DateTime? NextRunAt { get; set; }

    [BsonElement("last_run_at")]
    public DateTime? LastRunAt { get; set; }

    /// <summary>Sent or Failed.</summary>
    [BsonElement("last_status")]
    public string? LastStatus { get; set; }

    [BsonElement("last_error")]
    public string? LastError { get; set; }

    [BsonElement("last_rows")]
    public int LastRows { get; set; }

    [BsonElement("run_count")]
    public long RunCount { get; set; }

    [BsonElement("locked_until")]
    public DateTime? LockedUntil { get; set; }

    [BsonElement("owner")]
    public string? Owner { get; set; }

    [BsonElement("owner_keys")]
    public List<string> OwnerKeys { get; set; } = [];

    [BsonElement("access")]
    public ReportAccessSnapshot Access { get; set; } = new();
}

public static class FeedFrequencies
{
    public const string Hourly = "Hourly";
    public const string Daily = "Daily";
    public const string Weekly = "Weekly";
    public static readonly string[] All = [Hourly, Daily, Weekly];
}
