using MongoDB.Bson.Serialization.Attributes;
using A360.Domain.Entities;

namespace A360.MovementCustody.Domain.Entities;

/// <summary>
/// The schedule of one Movement &amp; Custody report for a client (Report Catalogue › Schedule). Reports without a
/// stored schedule use the catalogue's default.
/// </summary>
[BsonIgnoreExtraElements]
public sealed class ReportSchedule : BaseEntity
{
    // RPT-MC-01 …
    [BsonElement("report_code")]
    public string ReportCode { get; set; } = string.Empty;

    // Daily, Weekly, Monthly or On Demand.
    [BsonElement("frequency")]
    public string Frequency { get; set; } = ReportFrequency.OnDemand;

    // "07:00", UTC.
    [BsonElement("time")]
    public string Time { get; set; } = "07:00";

    // Weekly: Monday … Sunday.
    [BsonElement("day_of_week")]
    public string? DayOfWeek { get; set; }

    // Monthly: 1 … 28.
    [BsonElement("day_of_month")]
    public int? DayOfMonth { get; set; }

    // PDF, Excel, CSV.
    [BsonElement("formats")]
    public List<string> Formats { get; set; } = [];

    // Users (user id, username or email) the report is sent to.
    [BsonElement("recipients")]
    public List<string> Recipients { get; set; } = [];

    // Filters used by the scheduled run; the period is the one before the run (day / week / month).
    [BsonElement("site_id")]
    public string? SiteId { get; set; }

    [BsonElement("category")]
    public string? Category { get; set; }

    [BsonElement("custodian")]
    public string? Custodian { get; set; }

    [BsonElement("enabled")]
    public bool Enabled { get; set; } = true;

    [BsonElement("next_run_at")]
    public DateTime? NextRunAt { get; set; }

    [BsonElement("last_run_at")]
    public DateTime? LastRunAt { get; set; }
}

/// <summary>One generated report (Run / Preview download or a scheduled run), kept with its file.</summary>
[BsonIgnoreExtraElements]
public sealed class ReportRun : BaseEntity
{
    [BsonElement("report_code")]
    public string ReportCode { get; set; } = string.Empty;

    [BsonElement("report_name")]
    public string ReportName { get; set; } = string.Empty;

    // Manual or Scheduled.
    [BsonElement("trigger")]
    public string Trigger { get; set; } = "Manual";

    [BsonElement("format")]
    public string Format { get; set; } = "CSV";

    [BsonElement("generated_at")]
    public DateTime GeneratedAt { get; set; }

    [BsonElement("generated_by")]
    public string? GeneratedBy { get; set; }

    [BsonElement("from")]
    public DateTime? From { get; set; }

    [BsonElement("to")]
    public DateTime? To { get; set; }

    [BsonElement("site_id")]
    public string? SiteId { get; set; }

    [BsonElement("category")]
    public string? Category { get; set; }

    [BsonElement("custodian")]
    public string? Custodian { get; set; }

    [BsonElement("row_count")]
    public int RowCount { get; set; }

    [BsonElement("file_name")]
    public string FileName { get; set; } = string.Empty;

    [BsonElement("content_type")]
    public string ContentType { get; set; } = "text/csv";

    // Kept for scheduled runs (and manual ones under the size limit) so they can be downloaded later.
    [BsonElement("content")]
    public byte[]? Content { get; set; }

    [BsonElement("has_file")]
    public bool HasFile { get; set; }

    [BsonElement("recipients")]
    public List<string> Recipients { get; set; } = [];

    [BsonElement("error")]
    public string? Error { get; set; }
}

public static class ReportFrequency
{
    public const string Daily = "Daily";
    public const string Weekly = "Weekly";
    public const string Monthly = "Monthly";
    public const string OnDemand = "On Demand";

    public static readonly IReadOnlyList<string> All = [Daily, Weekly, Monthly, OnDemand];
}

public static class ReportFormat
{
    public const string Pdf = "PDF";
    public const string Excel = "Excel";
    public const string Csv = "CSV";

    public static readonly IReadOnlyList<string> All = [Pdf, Excel, Csv];

    public static string? Normalize(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "pdf" => Pdf,
        "excel" or "xlsx" or "xls" => Excel,
        "csv" => Csv,
        _ => null
    };
}
