using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.IntegrationEngine.Apis;

/// <summary>A client's Integration Engine settings (the Settings tab): one record per client, defaults until saved.</summary>
public sealed class IntegrationOptions : BaseEntity
{
    /// <summary>See <see cref="IntegrationStages"/>; alerts from anything but Production say so.</summary>
    [BsonElement("environment")]
    public string Environment { get; set; } = IntegrationStages.Production;

    /// <summary>For systems and APIs without their own timeout.</summary>
    [BsonElement("timeout_seconds")]
    public int TimeoutSeconds { get; set; } = 30;

    /// <summary>Further tries of a failed call, for APIs without their own number.</summary>
    [BsonElement("retries")]
    public int Retries { get; set; } = 3;

    /// <summary>See <see cref="IntegrationBackoffs"/>.</summary>
    [BsonElement("backoff")]
    public string Backoff { get; set; } = IntegrationBackoffs.Exponential;

    /// <summary>Calls a minute to one system; more wait for the next minute.</summary>
    [BsonElement("rate_limit_per_minute")]
    public int RateLimitPerMinute { get; set; } = 1000;

    /// <summary>Failures are also emailed here.</summary>
    [BsonElement("alert_email")]
    public string? AlertEmail { get; set; }

    /// <summary>Off: only failed calls are logged.</summary>
    [BsonElement("audit_logging")]
    public bool AuditLogging { get; set; } = true;

    /// <summary>Keep the start of each request and answer in the call log.</summary>
    [BsonElement("payload_logging")]
    public bool PayloadLogging { get; set; } = true;

    /// <summary>On: records that keep failing are set aside until someone retries them. Off: every run tries them again.</summary>
    [BsonElement("dead_letter")]
    public bool DeadLetter { get; set; } = true;
}

public static class IntegrationStages
{
    public const string Production = "Production";
    public const string Staging = "Staging";
    public const string Development = "Development";

    public static readonly string[] All = [Production, Staging, Development];
}

public static class IntegrationBackoffs
{
    public const string Fixed = "Fixed";
    public const string Linear = "Linear";
    public const string Exponential = "Exponential";

    public static readonly string[] All = [Fixed, Linear, Exponential];
}
