using MongoDB.Bson.Serialization.Attributes;
using A360.Domain.Entities;

namespace A360.Wip.Domain.Entities;

/// <summary>
/// A KPI on the KPI Configuration screen (e.g. KPI-PRO-001 "Output Achievement", Production / Output, target ≥ 98 %,
/// amber from 95 %, assigned to Operations). Actual values are recorded as readings (<see cref="KpiReading"/>); the
/// latest one is cached here for the grid. Status (BaseEntity.Status): Active, Paused, Inactive.
/// The legacy fields (kpi_id, formula_definition, threshold_*, refresh_frequency, widget_type, asset) are kept:
/// threshold_green / threshold_amber hold the target and the amber limit, so older readers still see them.
/// </summary>
[BsonIgnoreExtraElements]
public class KpiMaster : BaseEntity
{
    /// <summary>KPI code, KPI-{category abbreviation}-NNN.</summary>
    [BsonElement("kpi_id")]
    public string KpiId { get; set; } = null!;

    [BsonElement("kpi_name")]
    public string KpiName { get; set; } = null!;

    /// <summary>Production / Output, Maintenance, WIP / Operations, SLA &amp; Performance, Asset Utilization, Quality, …</summary>
    [BsonElement("category")]
    public string? Category { get; set; }

    /// <summary>What is measured, e.g. "Output Achievement %".</summary>
    [BsonElement("metric")]
    public string? Metric { get; set; }

    /// <summary>The calculation, e.g. "Actual Output / Planned Output × 100".</summary>
    [BsonElement("formula_definition")]
    public string? FormulaDefinition { get; set; }

    /// <summary>%, count, hrs, min, units, …</summary>
    [BsonElement("unit")]
    public string? Unit { get; set; }

    /// <summary>Higher is better (default) or Lower is better.</summary>
    [BsonElement("direction")]
    public string? Direction { get; set; }

    /// <summary>Target: green at or beyond it.</summary>
    [BsonElement("threshold_green")]
    public double? ThresholdGreen { get; set; }

    /// <summary>Amber from: amber between it and the target, red beyond it.</summary>
    [BsonElement("threshold_amber")]
    public double? ThresholdAmber { get; set; }

    /// <summary>Legacy; kept equal to the amber limit (red starts past it).</summary>
    [BsonElement("threshold_red")]
    public double? ThresholdRed { get; set; }

    [BsonElement("assigned_to")]
    public string? AssignedTo { get; set; }

    [BsonElement("description")]
    public string? Description { get; set; }

    /// <summary>Real-time, Hourly, Daily, Weekly, Monthly.</summary>
    [BsonElement("refresh_frequency")]
    public string? RefreshFrequency { get; set; }

    /// <summary>Gauge, Card, Line, Bar, …</summary>
    [BsonElement("widget_type")]
    public string? WidgetType { get; set; }

    /// <summary>Manual (readings entered or imported) or System (posted by the calculation engine).</summary>
    [BsonElement("data_source")]
    public string? DataSource { get; set; }

    /// <summary>Alerts tab: raise an alert when a reading falls into red.</summary>
    [BsonElement("alert_on_breach")]
    public bool AlertOnBreach { get; set; }

    [BsonElement("alert_severity")]
    public string? AlertSeverity { get; set; }

    /// <summary>
    /// For a System KPI: the WIP metric the engine calculates for it (see /api/wip-kpis/library, e.g. "first_pass_yield").
    /// Each calculation is posted as a KPI reading (source System), so it shows on the KPI screen like a manual value.
    /// </summary>
    [BsonElement("metric_key")]
    public string? MetricKey { get; set; }

    /// <summary>Weight in the composite WIP performance score (null = 1).</summary>
    [BsonElement("weight")]
    public double? Weight { get; set; }

    [BsonElement("last_value")]
    public double? LastValue { get; set; }

    [BsonElement("last_value_at")]
    public DateTime? LastValueAt { get; set; }

    [BsonElement("deleted_at")]
    public DateTime? DeletedAt { get; set; }

    // ---- legacy fields

    [BsonElement("asset_id")]
    public string? AssetId { get; set; }

    [BsonElement("asset_name")]
    public string? AssetName { get; set; }
}

/// <summary>An actual value of a KPI for a moment / period (collection kpi_readings).</summary>
[BsonIgnoreExtraElements]
public class KpiReading : BaseEntity
{
    [BsonElement("kpi_master_id")]
    public string KpiMasterId { get; set; } = null!;

    [BsonElement("kpi_code")]
    public string? KpiCode { get; set; }

    [BsonElement("value")]
    public double Value { get; set; }

    /// <summary>When the value was measured (or the start of the period it covers).</summary>
    [BsonElement("measured_at")]
    public DateTime MeasuredAt { get; set; }

    /// <summary>The target and amber limit in force when it was recorded, so history keeps its colours.</summary>
    [BsonElement("target")]
    public double? Target { get; set; }

    [BsonElement("amber_from")]
    public double? AmberFrom { get; set; }

    /// <summary>Green, Amber, Red.</summary>
    [BsonElement("performance")]
    public string? Performance { get; set; }

    /// <summary>Manual, Import, System.</summary>
    [BsonElement("source")]
    public string? Source { get; set; }

    [BsonElement("remarks")]
    public string? Remarks { get; set; }

    [BsonElement("alert_id")]
    public string? AlertId { get; set; }

    [BsonElement("deleted_at")]
    public DateTime? DeletedAt { get; set; }
}

public static class KpiStatuses
{
    public const string Active = "Active";
    public const string Paused = "Paused";
    public const string Inactive = "Inactive";

    public static readonly IReadOnlyList<string> All = [Active, Paused, Inactive];

    public static string Of(string? status) =>
        All.FirstOrDefault(s => string.Equals(s, status?.Trim(), StringComparison.OrdinalIgnoreCase))
        ?? (string.Equals(status?.Trim(), "Disabled", StringComparison.OrdinalIgnoreCase) ? Inactive : Active);
}

public static class KpiPerformance
{
    public const string Green = "Green";
    public const string Amber = "Amber";
    public const string Red = "Red";
    public const string NoData = "No Data";

    public static readonly IReadOnlyList<string> All = [Green, Amber, Red, NoData];

    /// <summary>Chart labels: ≥ Target, Within Tolerance, Below Threshold, No Data.</summary>
    public static string Label(string performance) => performance switch
    {
        Green => "≥ Target",
        Amber => "Within Tolerance",
        Red => "Below Threshold",
        _ => NoData
    };
}

public static class KpiDefaults
{
    public const string HigherIsBetter = "Higher is better";
    public const string LowerIsBetter = "Lower is better";

    public static readonly IReadOnlyList<string> Categories =
        ["Production / Output", "Maintenance", "WIP / Operations", "SLA & Performance", "Asset Utilization", "Quality", "Safety & Compliance", "Inventory / Materials",
            "Operations (WIP)", "Asset Performance", "SLA & Service"];

    public const string DefaultCategory = "Production / Output";

    public static readonly IReadOnlyList<string> Directions = [HigherIsBetter, LowerIsBetter];

    public static readonly IReadOnlyList<string> Teams = ["Operations", "Production", "Maintenance", "Quality", "Safety", "Stores", "Management", "Service", "Asset Team"];
    public const string DefaultTeam = "Operations";

    public static readonly IReadOnlyList<string> Frequencies = ["Real-time", "Hourly", "Daily", "Weekly", "Monthly"];
    public const string DefaultFrequency = "Daily";

    public static readonly IReadOnlyList<string> Units = ["%", "count", "units", "hrs", "min", "days", "ratio"];
    public const string DefaultUnit = "%";

    public static readonly IReadOnlyList<string> WidgetTypes = ["Gauge", "Card", "Line", "Bar"];

    public static readonly IReadOnlyList<string> DataSources = ["Manual", "System"];

    public const double DefaultTarget = 90;
    public const double DefaultAmberFrom = 80;

    /// <summary>The code part of a category: PRO, MNT, WIP, SLA, AST, QLT, SAF, MAT; else the first three letters.</summary>
    public static string Abbreviation(string? category)
    {
        var c = category?.ToLowerInvariant() ?? string.Empty;

        if (c.StartsWith("production") || c.Contains("output")) return "PRO";
        if (c.StartsWith("maint")) return "MNT";
        if (c.StartsWith("wip") || c.Contains("operation")) return "WIP";
        if (c.StartsWith("sla")) return "SLA";
        if (c.StartsWith("asset")) return "AST";
        if (c.StartsWith("quality")) return "QLT";
        if (c.StartsWith("safety") || c.Contains("complian")) return "SAF";
        if (c.StartsWith("inventory") || c.Contains("material")) return "MAT";

        var letters = new string(c.Where(char.IsLetter).Take(3).ToArray()).ToUpperInvariant();
        return letters.Length == 0 ? "GEN" : letters;
    }

    public static string? CategoryOf(string? value) =>
        Categories.FirstOrDefault(c => string.Equals(c, value?.Trim(), StringComparison.OrdinalIgnoreCase));

    public static string? DirectionOf(string? value)
    {
        var v = value?.Trim().ToLowerInvariant();

        return v switch
        {
            null or "" => null,
            _ when v.StartsWith("higher") || v is "up" or "max" or "maximize" or ">=" or "≥" => HigherIsBetter,
            _ when v.StartsWith("lower") || v is "down" or "min" or "minimize" or "<=" or "≤" => LowerIsBetter,
            _ => null
        };
    }

    public static bool IsLowerBetter(KpiMaster kpi) => DirectionOf(kpi.Direction) == LowerIsBetter;
}
