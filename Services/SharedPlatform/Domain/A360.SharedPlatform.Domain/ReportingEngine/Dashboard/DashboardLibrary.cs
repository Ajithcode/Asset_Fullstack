using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.ReportingEngine.Dashboard;

/// <summary>
/// A Widget Library entry: a ready widget (a report drawn a certain way, or a KPI table) people tick when creating a
/// dashboard. Standard entries are built in (STD-WGT-001 …); custom ones (WGT-001) follow the report sharing rules.
/// </summary>
public sealed class LibraryWidget : BaseEntity, IReportCatalogItem
{
    [BsonElement("code")]
    public string Code { get; set; } = null!;

    [BsonElement("name")]
    public string Name { get; set; } = null!;

    [BsonElement("description")]
    public string? Description { get; set; }

    [BsonElement("kind")]
    public string Kind { get; set; } = ReportKinds.Custom;

    /// <summary>The module of its data ("Assets" …).</summary>
    [BsonElement("module")]
    public string? Module { get; set; }

    /// <summary><see cref="ReportChartTypes"/>.</summary>
    [BsonElement("type")]
    public string Type { get; set; } = ReportChartTypes.Table;

    [BsonElement("report_code")]
    public string? ReportCode { get; set; }

    [BsonElement("measure")]
    public string? Measure { get; set; }

    [BsonElement("kpi_codes")]
    public List<string> KpiCodes { get; set; } = [];

    [BsonElement("parameters")]
    public Dictionary<string, string> Parameters { get; set; } = [];

    [BsonElement("max_rows")]
    public int MaxRows { get; set; }

    /// <summary>Default size on the 12-column grid.</summary>
    [BsonElement("w")]
    public int W { get; set; } = 6;

    [BsonElement("h")]
    public int H { get; set; } = 4;

    [BsonElement("visibility")]
    public string Visibility { get; set; } = ReportVisibility.Shared;

    [BsonElement("team_roles")]
    public List<string> TeamRoles { get; set; } = [];

    [BsonElement("owner")]
    public string? Owner { get; set; }

    [BsonElement("owner_keys")]
    public List<string> OwnerKeys { get; set; } = [];

    [BsonElement("revision")]
    public long Revision { get; set; }
}

/// <summary>
/// A KPI (KPI tab, "Key KPIs" table, the figure cards on top of the dashboards): a report total compared with a target.
/// Its trend compares today's value with the value kept <see cref="TrendDays"/> days earlier (<see cref="KpiSnapshot"/>).
/// </summary>
public sealed class ReportKpi : BaseEntity, IReportCatalogItem
{
    /// <summary>STD-KPI-001 for standard KPIs, KPI-001 (Numbering Engine) for custom ones.</summary>
    [BsonElement("code")]
    public string Code { get; set; } = null!;

    [BsonElement("name")]
    public string Name { get; set; } = null!;

    [BsonElement("description")]
    public string? Description { get; set; }

    [BsonElement("kind")]
    public string Kind { get; set; } = ReportKinds.Custom;

    [BsonElement("module")]
    public string? Module { get; set; }

    /// <summary>The report giving the value: its first row's total <see cref="Measure"/> (the first total when empty).</summary>
    [BsonElement("report_code")]
    public string ReportCode { get; set; } = null!;

    [BsonElement("measure")]
    public string? Measure { get; set; }

    /// <summary>For a percentage of the rows: the share of this report's total in the report's total (e.g. available ÷ all assets).</summary>
    [BsonElement("of_report_code")]
    public string? OfReportCode { get; set; }

    [BsonElement("parameters")]
    public Dictionary<string, string> Parameters { get; set; } = [];

    /// <summary><see cref="KpiFormats"/>.</summary>
    [BsonElement("format")]
    public string Format { get; set; } = KpiFormats.Number;

    /// <summary>Shown after the value ("Days", "h").</summary>
    [BsonElement("unit")]
    public string? Unit { get; set; }

    [BsonElement("decimals")]
    public int Decimals { get; set; }

    [BsonElement("target")]
    public double? Target { get; set; }

    /// <summary><see cref="KpiComparisons"/>: how the value must compare with the target.</summary>
    [BsonElement("comparison")]
    public string Comparison { get; set; } = KpiComparisons.AtLeast;

    /// <summary>Within this percentage of the target (on the wrong side) the status is "At Risk" instead of "Off Track".</summary>
    [BsonElement("tolerance_percent")]
    public double TolerancePercent { get; set; } = 5;

    /// <summary>Shown as a figure card on top of the dashboards.</summary>
    [BsonElement("show_as_card")]
    public bool ShowAsCard { get; set; }

    [BsonElement("card_order")]
    public int CardOrder { get; set; }

    [BsonElement("trend_days")]
    public int TrendDays { get; set; } = 30;

    [BsonElement("visibility")]
    public string Visibility { get; set; } = ReportVisibility.Shared;

    [BsonElement("team_roles")]
    public List<string> TeamRoles { get; set; } = [];

    [BsonElement("owner")]
    public string? Owner { get; set; }

    [BsonElement("owner_keys")]
    public List<string> OwnerKeys { get; set; } = [];

    [BsonElement("revision")]
    public long Revision { get; set; }
}

/// <summary>A KPI's value on a day, per client (for the trend). Kept only from callers who see all the client's data.</summary>
public sealed class KpiSnapshot : BaseEntity
{
    [BsonElement("kpi_code")]
    public string KpiCode { get; set; } = null!;

    /// <summary>"yyyy-MM-dd" in the engine's time zone.</summary>
    [BsonElement("day")]
    public string Day { get; set; } = null!;

    [BsonElement("value")]
    public double Value { get; set; }

    [BsonElement("taken_at")]
    public DateTime TakenAt { get; set; }
}

public static class KpiFormats
{
    public const string Number = "Number";
    public const string Percent = "Percent";
    public const string Currency = "Currency";
    public const string Duration = "Duration";
    public static readonly string[] All = [Number, Percent, Currency, Duration];
}

public static class KpiComparisons
{
    /// <summary>Value ≥ target ("≥ 98%").</summary>
    public const string AtLeast = "gte";

    /// <summary>Value ≤ target ("≤ 3 Days").</summary>
    public const string AtMost = "lte";

    public const string Equal = "eq";
    public static readonly string[] All = [AtLeast, AtMost, Equal];

    public static string? Parse(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        null or "" => null,
        "gte" or ">=" or "≥" or "at least" or "atleast" or "higher" => AtLeast,
        "lte" or "<=" or "≤" or "at most" or "atmost" or "lower" => AtMost,
        "eq" or "=" or "equal" => Equal,
        _ => null
    };

    public static string Symbol(string comparison) => comparison switch { AtMost => "≤", Equal => "=", _ => "≥" };
}

public static class KpiStatuses
{
    public const string OnTrack = "On Track";
    public const string AtRisk = "At Risk";
    public const string OffTrack = "Off Track";
    public const string NoTarget = "No Target";
}
