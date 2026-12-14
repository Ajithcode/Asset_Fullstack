using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.ReportingEngine.ExportApi;

/// <summary>A record of data taken out of the system: a file downloaded or a page read through the export API.</summary>
public sealed class ReportExport : BaseEntity
{
    [BsonElement("report_id")]
    public string? ReportId { get; set; }

    /// <summary>The report's code, or "query" for an unsaved query.</summary>
    [BsonElement("report_code")]
    public string ReportCode { get; set; } = null!;

    [BsonElement("report_name")]
    public string? ReportName { get; set; }

    [BsonElement("source")]
    public string Source { get; set; } = null!;

    /// <summary><see cref="ExportFormats"/>.</summary>
    [BsonElement("format")]
    public string Format { get; set; } = null!;

    /// <summary><see cref="ExportChannels"/>.</summary>
    [BsonElement("channel")]
    public string Channel { get; set; } = null!;

    [BsonElement("parameters")]
    public Dictionary<string, string> Parameters { get; set; } = [];

    [BsonElement("rows")]
    public int Rows { get; set; }

    /// <summary>True when the export stopped at the row limit.</summary>
    [BsonElement("truncated")]
    public bool Truncated { get; set; }

    [BsonElement("page")]
    public int? Page { get; set; }

    [BsonElement("took_ms")]
    public long TookMs { get; set; }

    [BsonElement("exported_by")]
    public string ExportedBy { get; set; } = null!;

    [BsonElement("exported_by_keys")]
    public List<string> ExportedByKeys { get; set; } = [];

    [BsonElement("is_service")]
    public bool IsService { get; set; }

    [BsonElement("exported_at")]
    public DateTime ExportedAt { get; set; }

    [BsonElement("ip_address")]
    public string? IpAddress { get; set; }
}

public static class ExportFormats
{
    public const string Csv = "csv";
    public const string Xlsx = "xlsx";
    public const string Json = "json";
    public static readonly string[] All = [Csv, Xlsx, Json];
}

public static class ExportChannels
{
    /// <summary>A file downloaded.</summary>
    public const string Download = "Download";

    /// <summary>A page read through /api/reporting-engine/v1.</summary>
    public const string Api = "Api";

    public static readonly string[] All = [Download, Api];
}
