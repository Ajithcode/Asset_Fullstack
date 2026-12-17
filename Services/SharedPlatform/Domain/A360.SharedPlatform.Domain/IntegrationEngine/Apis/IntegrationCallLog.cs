using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.IntegrationEngine.Apis;

/// <summary>
/// One API call, out to a system or in from one: what was called, the answer and how long it took, with short excerpts of
/// the request and response (secrets never written). Kept a while (TTL), for troubleshooting.
/// </summary>
public sealed class IntegrationCallLog
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string Id { get; set; } = null!;

    [BsonElement("client_id")]
    public string? ClientId { get; set; }

    [BsonElement("at")]
    public DateTime At { get; set; }

    /// <summary>See <see cref="IntegrationDirections"/>.</summary>
    [BsonElement("direction")]
    public string Direction { get; set; } = IntegrationDirections.Outbound;

    /// <summary>What made the call: <see cref="IntegrationTriggers"/>.</summary>
    [BsonElement("trigger")]
    public string Trigger { get; set; } = IntegrationTriggers.Manual;

    /// <summary>The ERP posting or sync run number the call was for.</summary>
    [BsonElement("reference")]
    public string? Reference { get; set; }

    [BsonElement("system_code")]
    public string? SystemCode { get; set; }

    [BsonElement("endpoint_code")]
    public string? EndpointCode { get; set; }

    [BsonElement("api_key_prefix")]
    public string? ApiKeyPrefix { get; set; }

    [BsonElement("method")]
    public string Method { get; set; } = null!;

    /// <summary>Address without credentials.</summary>
    [BsonElement("url")]
    public string Url { get; set; } = null!;

    [BsonElement("attempt")]
    public int Attempt { get; set; } = 1;

    /// <summary>null: no answer (network error, timeout, refused before sending).</summary>
    [BsonElement("status_code")]
    public int? StatusCode { get; set; }

    [BsonElement("success")]
    public bool Success { get; set; }

    [BsonElement("duration_ms")]
    public long DurationMs { get; set; }

    [BsonElement("error")]
    public string? Error { get; set; }

    [BsonElement("request_excerpt")]
    public string? RequestExcerpt { get; set; }

    [BsonElement("response_excerpt")]
    public string? ResponseExcerpt { get; set; }

    [BsonElement("ip_address")]
    public string? IpAddress { get; set; }
}

public static class IntegrationDirections
{
    public const string Inbound = "Inbound";
    public const string Outbound = "Outbound";

    /// <summary>Both ways (sync jobs, integration flows and systems; never a single call).</summary>
    public const string BiDirectional = "Bi-directional";

    public static readonly string[] All = [Inbound, Outbound];

    public static readonly string[] WithBoth = [Inbound, Outbound, BiDirectional];

    public static bool TakesIn(string? direction) => direction is Inbound or BiDirectional;

    public static bool SendsOut(string? direction) => direction is Outbound or BiDirectional;
}

public static class IntegrationTriggers
{
    public const string Manual = "Manual";
    public const string Schedule = "Schedule";
    public const string Erp = "ERP";
    public const string Sync = "Sync";
    public const string Health = "Health";
    public const string Inbound = "Inbound";

    public static readonly string[] All = [Manual, Schedule, Erp, Sync, Health, Inbound];
}
