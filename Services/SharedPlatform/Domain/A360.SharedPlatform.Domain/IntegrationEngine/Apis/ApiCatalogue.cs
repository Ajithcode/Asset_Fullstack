using A360.Domain.Entities;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.IntegrationEngine.Apis;

/// <summary>
/// One API Asset360 offers to others (APIs screen › API Catalogue): what it does, which module it belongs to, method and
/// path ({placeholders} allowed), how callers sign in, rate limit, version, data format and examples. A catalogue entry
/// documents an API: it doesn't create or guard the route itself. Status (BaseEntity): see <see cref="ApiCatalogueStatus"/>.
/// </summary>
public sealed class ApiCatalogueEntry : BaseEntity
{
    [BsonElement("code")]
    public string Code { get; set; } = null!;

    [BsonElement("name")]
    public string Name { get; set; } = null!;

    [BsonElement("description")]
    public string? Description { get; set; }

    /// <summary>e.g. "Asset360 – Asset Management", "People360", "IoT Engine".</summary>
    [BsonElement("module")]
    public string Module { get; set; } = null!;

    /// <summary>See <see cref="IntegrationMethods"/>.</summary>
    [BsonElement("method")]
    public string Method { get; set; } = IntegrationMethods.Get;

    /// <summary>Path from the API's base address, e.g. /api/v1/assets/{id}.</summary>
    [BsonElement("path")]
    public string Path { get; set; } = null!;

    /// <summary>See <see cref="ApiCatalogueAuth"/>.</summary>
    [BsonElement("auth")]
    public string Auth { get; set; } = ApiCatalogueAuth.OAuth2;

    /// <summary>e.g. "Client Credentials / Authorization Code".</summary>
    [BsonElement("auth_detail")]
    public string? AuthDetail { get; set; }

    /// <summary>Requests a minute a consumer may make; none: no limit stated.</summary>
    [BsonElement("rate_limit_per_minute")]
    public int? RateLimitPerMinute { get; set; }

    [BsonElement("version")]
    public string Version { get; set; } = "v1.0";

    /// <summary>See <see cref="ApiDataFormats"/>.</summary>
    [BsonElement("data_format")]
    public string DataFormat { get; set; } = ApiDataFormats.Json;

    [BsonElement("tags")]
    public List<string> Tags { get; set; } = [];

    /// <summary>A sample request body (JSON text) shown in the examples and used by a test call when none is given.</summary>
    [BsonElement("sample_request")]
    public string? SampleRequest { get; set; }

    /// <summary>A sample answer (JSON text).</summary>
    [BsonElement("sample_response")]
    public string? SampleResponse { get; set; }

    /// <summary>Values for the path's {placeholders} in examples, e.g. id = AS-10045.</summary>
    [BsonElement("sample_values")]
    public Dictionary<string, string> SampleValues { get; set; } = [];

    [BsonElement("documentation_url")]
    public string? DocumentationUrl { get; set; }

    /// <summary>Set when it was deprecated: from when, and what to use instead.</summary>
    [BsonElement("deprecated_at")]
    public DateTime? DeprecatedAt { get; set; }

    [BsonElement("replaced_by")]
    public string? ReplacedBy { get; set; }

    [BsonElement("last_tested_at")]
    public DateTime? LastTestedAt { get; set; }
}

public static class ApiCatalogueStatus
{
    public const string Active = "Active";
    public const string Deprecated = "Deprecated";
    public const string Draft = "Draft";
    public const string Retired = "Retired";

    public static readonly string[] All = [Active, Deprecated, Draft, Retired];
}

public static class ApiCatalogueAuth
{
    public const string OAuth2 = "OAuth2";
    public const string ApiKey = "API Key";
    public const string Bearer = "Bearer (JWT)";
    public const string Basic = "Basic";
    public const string None = "None";

    public static readonly string[] All = [OAuth2, ApiKey, Bearer, Basic, None];
}

public static class ApiDataFormats
{
    public const string Json = "JSON";
    public const string Xml = "XML";
    public const string Csv = "CSV";

    public static readonly string[] All = [Json, Xml, Csv];

    public static string MediaType(string format) => format switch { Xml => "application/xml", Csv => "text/csv", _ => "application/json" };
}

/// <summary>
/// Someone who calls Asset360's APIs (a partner, a vendor's system, an internal app): who they are, who to contact and
/// which catalogue APIs they use. Status (BaseEntity): Active or Inactive.
/// </summary>
public sealed class ApiConsumer : BaseEntity
{
    [BsonElement("code")]
    public string Code { get; set; } = null!;

    [BsonElement("name")]
    public string Name { get; set; } = null!;

    /// <summary>See <see cref="ApiConsumerTypes"/>.</summary>
    [BsonElement("type")]
    public string Type { get; set; } = ApiConsumerTypes.Partner;

    [BsonElement("organization")]
    public string? Organization { get; set; }

    [BsonElement("contact_name")]
    public string? ContactName { get; set; }

    [BsonElement("contact_email")]
    public string? ContactEmail { get; set; }

    /// <summary>OAuth client id (or API key name) the consumer signs in with; usage reports are matched on it.</summary>
    [BsonElement("client_identifier")]
    public string? ClientIdentifier { get; set; }

    /// <summary>Catalogue codes the consumer may use (none: all active ones).</summary>
    [BsonElement("api_codes")]
    public List<string> ApiCodes { get; set; } = [];

    [BsonElement("last_call_at")]
    public DateTime? LastCallAt { get; set; }
}

public static class ApiConsumerStatus
{
    public const string Active = "Active";
    public const string Inactive = "Inactive";

    public static readonly string[] All = [Active, Inactive];
}

public static class ApiConsumerTypes
{
    public const string Internal = "Internal Application";
    public const string Partner = "Partner";
    public const string Vendor = "Vendor";
    public const string Customer = "Customer";

    public static readonly string[] All = [Internal, Partner, Vendor, Customer];
}

/// <summary>Calls to one catalogue API on one day (UTC), as reported by whoever serves it; one document per API, day and consumer.</summary>
public sealed class ApiUsageDay
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string Id { get; set; } = null!;

    [BsonElement("client_id")]
    public string? ClientId { get; set; }

    [BsonElement("api_id")]
    public string ApiId { get; set; } = null!;

    [BsonElement("api_code")]
    public string ApiCode { get; set; } = null!;

    /// <summary>Midnight UTC.</summary>
    [BsonElement("day")]
    public DateTime Day { get; set; }

    /// <summary>"" when the caller wasn't known.</summary>
    [BsonElement("consumer")]
    public string Consumer { get; set; } = "";

    [BsonElement("calls")]
    public long Calls { get; set; }

    [BsonElement("failures")]
    public long Failures { get; set; }

    [BsonElement("total_duration_ms")]
    public long TotalDurationMs { get; set; }
}

/// <summary>A test call made from the catalogue (Test API).</summary>
public sealed class ApiTestCall
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string Id { get; set; } = null!;

    [BsonElement("client_id")]
    public string? ClientId { get; set; }

    [BsonElement("api_id")]
    public string ApiId { get; set; } = null!;

    [BsonElement("api_code")]
    public string ApiCode { get; set; } = null!;

    [BsonElement("api_name")]
    public string ApiName { get; set; } = null!;

    [BsonElement("method")]
    public string Method { get; set; } = null!;

    [BsonElement("url")]
    public string Url { get; set; } = null!;

    [BsonElement("at")]
    public DateTime At { get; set; }

    [BsonElement("by")]
    public string By { get; set; } = null!;

    [BsonElement("status_code")]
    public int? StatusCode { get; set; }

    [BsonElement("success")]
    public bool Success { get; set; }

    [BsonElement("duration_ms")]
    public long DurationMs { get; set; }

    [BsonElement("error")]
    public string? Error { get; set; }

    [BsonElement("response_excerpt")]
    public string? ResponseExcerpt { get; set; }
}
