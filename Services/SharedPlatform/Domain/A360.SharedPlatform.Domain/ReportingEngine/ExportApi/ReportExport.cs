using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.ReportingEngine.ExportApi;

/// <summary>A record of data taken out of the system: a file downloaded or a page read through the export API.</summary>
public sealed class ReportExport : BaseEntity
{
    /// <summary>EXP-0001 (Numbering Engine) for files; null for pages read through the API.</summary>
    [BsonElement("number")]
    public string? Number { get; set; }

    [BsonElement("module")]
    public string? Module { get; set; }

    [BsonElement("options")]
    public ExportOptions? Options { get; set; }

    /// <summary>The date range asked for (Report Export › Date Range).</summary>
    [BsonElement("from")]
    public DateTime? From { get; set; }

    [BsonElement("to")]
    public DateTime? To { get; set; }

    [BsonElement("file_name")]
    public string? FileName { get; set; }

    [BsonElement("content_type")]
    public string? ContentType { get; set; }

    [BsonElement("size")]
    public long Size { get; set; }

    /// <summary>The file is kept (platform_report_files) and can be downloaded again until <see cref="FileExpiresAt"/>.</summary>
    [BsonElement("file_stored")]
    public bool FileStored { get; set; }

    [BsonElement("file_expires_at")]
    public DateTime? FileExpiresAt { get; set; }

    /// <summary>Besides the exporter, who may download the kept file (recipients of a scheduled report: user keys, "role:x").</summary>
    [BsonElement("shared_with")]
    public List<string> SharedWith { get; set; } = [];

    [BsonElement("schedule_code")]
    public string? ScheduleCode { get; set; }

    [BsonElement("api_key_id")]
    public string? ApiKeyId { get; set; }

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
    public const string Pdf = "pdf";
    public const string Xlsx = "xlsx";
    public const string Csv = "csv";
    public const string Docx = "docx";
    public const string Pptx = "pptx";
    public const string Json = "json";
    public static readonly string[] All = [Pdf, Xlsx, Csv, Docx, Pptx, Json];

    /// <summary>The Export Format cards: label, extension.</summary>
    public static readonly IReadOnlyList<(string Format, string Label, string Extension)> Cards =
        [(Pdf, "PDF", ".pdf"), (Xlsx, "Excel", ".xlsx"), (Csv, "CSV", ".csv"), (Docx, "Word", ".docx"), (Pptx, "PowerPoint", ".pptx")];

    /// <summary>"Excel", "Word", "PowerPoint", ".xlsx", "pdf" … to a format; null when unknown.</summary>
    public static string? Parse(string? value)
    {
        var text = value?.Trim().TrimStart('.').ToLowerInvariant();
        return text switch
        {
            null or "" => null,
            "excel" or "xls" => Xlsx,
            "word" or "doc" => Docx,
            "powerpoint" or "ppt" => Pptx,
            _ => All.FirstOrDefault(f => f == text)
        };
    }

    /// <summary>Formats that can be password protected.</summary>
    public static readonly string[] Protectable = [Pdf];
}

/// <summary>Report Export › Options.</summary>
public sealed class ExportOptions
{
    [BsonElement("include_charts")]
    public bool IncludeCharts { get; set; } = true;

    [BsonElement("include_summary")]
    public bool IncludeSummary { get; set; } = true;

    /// <summary>"Export All Data (Detailed)": the rows behind a grouped report instead of its totals.</summary>
    [BsonElement("detailed")]
    public bool Detailed { get; set; }

    /// <summary>The file was protected with a password (the password itself is never kept).</summary>
    [BsonElement("password_protected")]
    public bool PasswordProtected { get; set; }
}

public static class ExportChannels
{
    /// <summary>A file downloaded.</summary>
    public const string Download = "Download";

    /// <summary>A page read through /api/reporting-engine/v1.</summary>
    public const string Api = "Api";

    /// <summary>Sent to another system by a data feed.</summary>
    public const string Feed = "Feed";

    public static readonly string[] All = [Download, Api, Feed];
}
