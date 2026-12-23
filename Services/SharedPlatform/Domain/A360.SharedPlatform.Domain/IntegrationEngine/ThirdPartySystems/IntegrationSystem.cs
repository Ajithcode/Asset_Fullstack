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

    /// <summary>What kind of system it is (Third-Party Systems screen), see <see cref="IntegrationSystemTypes"/>.</summary>
    [BsonElement("system_type")]
    public string? SystemType { get; set; }

    /// <summary>How it is connected, as said on the screen: REST API, Web Service, BACnet / API, SNMP / API, …</summary>
    [BsonElement("integration_type")]
    public string? IntegrationType { get; set; }

    /// <summary>Which way data flows: Inbound, Outbound or Bi-directional (<see cref="IntegrationDirections.WithBoth"/>).</summary>
    [BsonElement("direction")]
    public string? Direction { get; set; }

    /// <summary>What is exchanged, e.g. "Cameras, Events, Alarms".</summary>
    [BsonElement("data_exchanged")]
    public string? DataExchanged { get; set; }

    /// <summary>http(s) address every API path of the system is relative to; none while the integration is being set up (then nothing can be called).</summary>
    [BsonElement("base_url")]
    public string? BaseUrl { get; set; }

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

    /// <summary>None: the engine's setting.</summary>
    [BsonElement("timeout_seconds")]
    public int? TimeoutSeconds { get; set; }

    /// <summary>The connector's version, as its maker numbers it.</summary>
    [BsonElement("connector_version")]
    public string? ConnectorVersion { get; set; }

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

    /// <summary>Being set up: listed, not called and not checked.</summary>
    public const string InProgress = "In Progress";

    /// <summary>Shown, never stored: an active system that is down or whose last sync failed.</summary>
    public const string Failed = "Failed";

    public static readonly string[] All = [Active, Inactive, InProgress];
}

/// <summary>Kinds of outside system, with the group each is drawn in on the integration architecture.</summary>
public static class IntegrationSystemTypes
{
    public const string Vms = "Video Management (VMS)";
    public const string Acs = "Access Control (ACS)";
    public const string Bms = "Building Management (BMS)";
    public const string Grms = "Guest Room Management (GRMS)";
    public const string Nms = "Network Management (NMS)";
    public const string Gis = "GIS / Mapping";
    public const string Hris = "HR / Payroll (HRIS)";
    public const string Erp = "ERP";
    public const string Crm = "CRM";
    public const string Finance = "Finance / Accounting";
    public const string Itsm = "ITSM / Service Desk";
    public const string Cmms = "CMMS / Maintenance";
    public const string Iot = "IoT Platform";
    public const string Document = "Document Management";
    public const string Other = "Other";

    public static readonly string[] All = [Vms, Acs, Bms, Grms, Nms, Gis, Hris, Itsm, Erp, Crm, Finance, Cmms, Iot, Document, Other];

    /// <summary>The architecture panel's groups: VMS / Video, Access Control (ACS), BMS / GRMS, GIS / Map, Network / NMS, Other Systems.</summary>
    public static string GroupOf(string? type) => type switch
    {
        Vms => "VMS / Video",
        Acs => "Access Control (ACS)",
        Bms or Grms => "BMS / GRMS",
        Gis => "GIS / Map",
        Nms => "Network / NMS",
        Hris => "HR / Payroll (HRIS)",
        Erp => "ERP",
        _ => "Other Systems"
    };

    public static readonly string[] Groups = ["VMS / Video", "Access Control (ACS)", "BMS / GRMS", "GIS / Map", "Network / NMS", "HR / Payroll (HRIS)", "ERP", "Other Systems"];

    /// <summary>The category a type usually belongs to (used when none is given).</summary>
    public static string CategoryOf(string? type) => type switch
    {
        Vms or Acs => IntegrationCategories.Security,
        Bms or Grms => IntegrationCategories.Facilities,
        Gis => IntegrationCategories.Location,
        Nms => IntegrationCategories.Network,
        Hris => IntegrationCategories.Hr,
        Erp => IntegrationCategories.Erp,
        Crm => IntegrationCategories.Crm,
        Finance => IntegrationCategories.Finance,
        Itsm => IntegrationCategories.Itsm,
        Cmms => IntegrationCategories.Cmms,
        Iot => IntegrationCategories.Iot,
        Document => IntegrationCategories.Document,
        _ => IntegrationCategories.Other
    };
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
    public const string Security = "Security";
    public const string Facilities = "Facilities";
    public const string Location = "Location";
    public const string Network = "IT / Network";
    public const string Itsm = "ITSM";
    public const string Enterprise = "Enterprise";
    public const string Other = "Other";

    public static readonly string[] All = [Security, Facilities, Location, Network, Hr, Itsm, Cmms, Enterprise, Erp, Crm, Finance, Gis, Iot, Document, Partner, Other];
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
