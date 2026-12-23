using System.Text.Json.Serialization;
using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.SlaEngine.Reporting;

/// <summary>
/// Compliance of the targets in one group (an SLA, a module, a target, a period …). Met counts targets met in time
/// plus breaches excluded from compliance; Breached the rest that were late (met late or still open past due);
/// Pending those still running in time. Cancelled clocks are left out.
/// </summary>
public sealed record SlaComplianceRow(
    string Group,
    string? Label,
    int Total,
    int Met,
    int Breached,
    int Pending,
    int Excluded,
    double? CompliancePercent,
    double? AverageMinutesToMeet,
    double? AveragePausedMinutes);

/// <summary>How report rows are grouped.</summary>
public static class SlaReportGroups
{
    public const string Definition = "definition";
    public const string Module = "module";
    public const string Target = "target";
    public const string RecordType = "recordType";
    public const string Day = "day";
    public const string Week = "week";
    public const string Month = "month";
    public const string Service = "service";
    public const string Priority = "priority";

    public static readonly string[] All = [Definition, Module, Target, RecordType, Service, Priority, Day, Week, Month];

    /// <summary>Everything in one row (the report's totals).</summary>
    public const string Overall = "overall";
}

/// <summary>
/// A report generated from the Reporting screen (a standard one or a custom one): its period, filters and the file,
/// kept so it can be downloaded again from Recent Reports.
/// </summary>
public sealed class SlaReportRun : BaseEntity
{
    [BsonElement("name")]
    public string Name { get; set; } = null!;

    /// <summary>See <see cref="SlaStandardReports"/> (or "custom").</summary>
    [BsonElement("report_type")]
    public string ReportType { get; set; } = null!;

    [BsonElement("report_type_name")]
    public string ReportTypeName { get; set; } = null!;

    [BsonElement("from")]
    public DateTime From { get; set; }

    /// <summary>The last day covered (inclusive).</summary>
    [BsonElement("to")]
    public DateTime To { get; set; }

    [BsonElement("format")]
    public string Format { get; set; } = SlaReportFormats.Csv;

    [BsonElement("filters")]
    public Dictionary<string, string> Filters { get; set; } = [];

    [BsonElement("file_name")]
    public string FileName { get; set; } = null!;

    [BsonElement("content_type")]
    public string ContentType { get; set; } = null!;

    [BsonElement("row_count")]
    public int RowCount { get; set; }

    [BsonElement("size_bytes")]
    public long SizeBytes { get; set; }

    /// <summary>The file; left out of lists.</summary>
    [BsonElement("content")]
    [JsonIgnore]
    public byte[]? Content { get; set; }

    [BsonElement("generated_by_name")]
    public string? GeneratedByName { get; set; }
}

public static class SlaReportFormats
{
    public const string Csv = "CSV";
    public const string Excel = "Excel";
    public const string Pdf = "PDF";
    public static readonly string[] All = [Csv, Excel, Pdf];
}

/// <summary>The standard reports of the Reporting screen.</summary>
public static class SlaStandardReports
{
    public const string Compliance = "compliance";
    public const string BreachAnalysis = "breach-analysis";
    public const string Performance = "performance";
    public const string ServiceWise = "service-wise";
    public const string PriorityWise = "priority-wise";
    public const string Aging = "aging";
    public const string Custom = "custom";

    public sealed record Kind(string Key, string Name, string Description);

    public static readonly Kind[] All =
    [
        new(Compliance, "SLA Compliance Report", "Overall compliance, within SLA and breaches"),
        new(BreachAnalysis, "Breach Analysis Report", "Breach details, trend and root cause"),
        new(Performance, "SLA Performance Report", "Resolution time, target vs. actual"),
        new(ServiceWise, "Service-wise SLA Report", "SLA by business service / module"),
        new(PriorityWise, "Priority-wise SLA Report", "Performance by priority levels"),
        new(Aging, "Aging & At-Risk Report", "Open items, aging and potential breaches")
    ];

    public static readonly Kind CustomKind = new(Custom, "Custom Report", "Your own grouping and filters");

    public static Kind? Of(string? key) =>
        string.IsNullOrWhiteSpace(key) ? null
            : All.Append(CustomKind).FirstOrDefault(k => k.Key.Equals(key.Trim(), StringComparison.OrdinalIgnoreCase)
                                                        || k.Name.Equals(key.Trim(), StringComparison.OrdinalIgnoreCase));
}
