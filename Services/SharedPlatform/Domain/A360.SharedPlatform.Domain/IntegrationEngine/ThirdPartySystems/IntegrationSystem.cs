using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.IntegrationEngine.ThirdPartySystems;

/// <summary>
/// An outside system the platform talks to (an ERP, CRM, HR, GIS or finance system, a partner portal, …): where it is,
/// how to sign in to it and whether it is reachable. The secret (API key, password, bearer token or OAuth client secret)
/// is kept encrypted (AES-256-GCM) and never returned; only its last characters are shown. Status (BaseEntity): Active or
/// Inactive (<see cref="IntegrationSystemStatus"/>); calls to an inactive system are refused.
/// </summary>
public sealed class IntegrationSystem : BaseEntity
{
    [BsonElement("code")]
    public string Code { get; set; } = null!;

    [BsonElement("name")]
    public string Name { get; set; } = null!;

    [BsonElement("description")]
    public string? Description { get; set; }

    /// <summary>See <see cref="IntegrationCategories"/>.</summary>
    [BsonElement("category")]
    public string Category { get; set; } = IntegrationCategories.Other;

    [BsonElement("vendor")]
    public string? Vendor { get; set; }

    /// <summary>See <see cref="IntegrationEnvironments"/>.</summary>
    [BsonElement("environment")]
    public string Environment { get; set; } = IntegrationEnvironments.Production;

    /// <summary>http(s) address every API path of the system is relative to.</summary>
    [BsonElement("base_url")]
    public string BaseUrl { get; set; } = null!;

    /// <summary>See <see cref="IntegrationAuthTypes"/>.</summary>
    [BsonElement("auth_type")]
    public string AuthType { get; set; } = IntegrationAuthTypes.None;

    /// <summary>Basic: the user name. OAuth 2.0: the client id.</summary>
    [BsonElement("auth_user_name")]
    public string? AuthUserName { get; set; }

    /// <summary>API key: the header it is sent in.</summary>
    [BsonElement("api_key_header")]
    public string? ApiKeyHeader { get; set; }

    /// <summary>OAuth 2.0 (client credentials): where tokens are issued.</summary>
    [BsonElement("token_url")]
    public string? TokenUrl { get; set; }

    [BsonElement("token_scope")]
    public string? TokenScope { get; set; }

    /// <summary>The secret, encrypted ("v1:…"); null when none is set.</summary>
    [BsonElement("secret_protected")]
    public string? SecretProtected { get; set; }

    /// <summary>The secret's last characters, e.g. "••••3f9a".</summary>
    [BsonElement("secret_hint")]
    public string? SecretHint { get; set; }

    /// <summary>Headers sent on every call (not secret: they are shown).</summary>
    [BsonElement("headers")]
    public Dictionary<string, string> Headers { get; set; } = [];

    [BsonElement("timeout_seconds")]
    public int TimeoutSeconds { get; set; } = 30;

    /// <summary>Path checked for reachability (GET, any 2xx/3xx is healthy); none: not checked.</summary>
    [BsonElement("health_path")]
    public string? HealthPath { get; set; }

    [BsonElement("contact_name")]
    public string? ContactName { get; set; }

    [BsonElement("contact_email")]
    public string? ContactEmail { get; set; }

    [BsonElement("last_check_at")]
    public DateTime? LastCheckAt { get; set; }

    /// <summary>null: never checked.</summary>
    [BsonElement("last_check_ok")]
    public bool? LastCheckOk { get; set; }

    [BsonElement("last_check_message")]
    public string? LastCheckMessage { get; set; }

    [BsonElement("last_latency_ms")]
    public long? LastLatencyMs { get; set; }

    [BsonElement("consecutive_failures")]
    public int ConsecutiveFailures { get; set; }

    /// <summary>Set while the system fails its checks: since the first failure.</summary>
    [BsonElement("down_since")]
    public DateTime? DownSince { get; set; }
}

public static class IntegrationSystemStatus
{
    public const string Active = "Active";
    public const string Inactive = "Inactive";

    public static readonly string[] All = [Active, Inactive];
}

public static class IntegrationCategories
{
    public const string Erp = "ERP";
    public const string Crm = "CRM";
    public const string Hr = "HR";
    public const string Finance = "Finance";
    public const string Gis = "GIS";
    public const string Cmms = "CMMS";
    public const string Iot = "IoT";
    public const string Document = "Document Management";
    public const string Partner = "Partner / Vendor";
    public const string Other = "Other";

    public static readonly string[] All = [Erp, Crm, Hr, Finance, Gis, Cmms, Iot, Document, Partner, Other];
}

public static class IntegrationEnvironments
{
    public const string Production = "Production";
    public const string Test = "Test";
    public const string Sandbox = "Sandbox";

    public static readonly string[] All = [Production, Test, Sandbox];
}

public static class IntegrationAuthTypes
{
    public const string None = "None";
    public const string ApiKey = "ApiKey";
    public const string Basic = "Basic";
    public const string Bearer = "Bearer";
    public const string OAuth2 = "OAuth2";

    public static readonly string[] All = [None, ApiKey, Basic, Bearer, OAuth2];
}
