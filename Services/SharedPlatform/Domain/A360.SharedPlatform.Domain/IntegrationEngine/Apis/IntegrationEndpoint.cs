using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.IntegrationEngine.Apis;

/// <summary>
/// One operation of an outside system's API that the platform calls: method, path (with {placeholders} filled from the
/// record being sent), query and headers. ERP documents and data sync jobs call systems through these. Status (BaseEntity):
/// Active or Inactive (<see cref="IntegrationEndpointStatus"/>).
/// </summary>
public sealed class IntegrationEndpoint : BaseEntity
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

    /// <summary>See <see cref="IntegrationMethods"/>.</summary>
    [BsonElement("method")]
    public string Method { get; set; } = IntegrationMethods.Get;

    /// <summary>Relative to the system's base address, e.g. /api/v1/vendors/{vendorId}.</summary>
    [BsonElement("path")]
    public string Path { get; set; } = null!;

    /// <summary>Query parameters; values may hold {placeholders}.</summary>
    [BsonElement("query")]
    public Dictionary<string, string> Query { get; set; } = [];

    [BsonElement("headers")]
    public Dictionary<string, string> Headers { get; set; } = [];

    /// <summary>Where the list of records is in a response, e.g. data.items (none: the response itself).</summary>
    [BsonElement("items_path")]
    public string? ItemsPath { get; set; }

    /// <summary>Overrides the system's timeout.</summary>
    [BsonElement("timeout_seconds")]
    public int? TimeoutSeconds { get; set; }

    /// <summary>Further tries after a timeout, 408, 429 or 5xx (none: the engine's setting).</summary>
    [BsonElement("max_retries")]
    public int? MaxRetries { get; set; }

    [BsonElement("last_called_at")]
    public DateTime? LastCalledAt { get; set; }

    [BsonElement("last_status_code")]
    public int? LastStatusCode { get; set; }

    [BsonElement("calls")]
    public long Calls { get; set; }

    [BsonElement("failures")]
    public long Failures { get; set; }
}

public static class IntegrationEndpointStatus
{
    public const string Active = "Active";
    public const string Inactive = "Inactive";

    public static readonly string[] All = [Active, Inactive];
}

public static class IntegrationMethods
{
    public const string Get = "GET";
    public const string Post = "POST";
    public const string Put = "PUT";
    public const string Patch = "PATCH";
    public const string Delete = "DELETE";

    public static readonly string[] All = [Get, Post, Put, Patch, Delete];

    public static bool HasBody(string method) => method is Post or Put or Patch;
}
