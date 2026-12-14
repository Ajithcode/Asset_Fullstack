using System.Globalization;
using A360.Wip.Domain.Entities;

namespace A360.Wip.Api.Contracts;

/// <summary>
/// Add KPI / Edit (and one row of an import). On create KPI Name and Metric are required; Category defaults to
/// Production / Output, Target to 90, Amber from to 80 (or 10 below / above the target), Assigned To to Operations and
/// Status to Active. KpiCode is optional (KPI-{category}-NNN is generated). On edit a field left null keeps its value
/// and "" clears it.
/// </summary>
public sealed record SaveKpiRequest(
    string? KpiName = null,
    string? Category = null,
    string? Metric = null,
    string? Calculation = null,
    string? Unit = null,
    string? Direction = null,
    double? Target = null,
    double? AmberFrom = null,
    string? AssignedTo = null,
    string? Status = null,
    string? Description = null,
    string? Frequency = null,
    string? WidgetType = null,
    string? DataSource = null,
    bool? AlertOnBreach = null,
    string? AlertSeverity = null,
    string? KpiCode = null,
    string? AssetId = null,
    string? AssetName = null,
    string? UserName = null)
{
    public Dictionary<string, string[]> Validate(bool isCreate)
    {
        var errors = new Dictionary<string, string[]>();

        if ((isCreate || KpiName is not null) && KpiMath.Clean(KpiName) is null)
        {
            errors["KpiName"] = ["KPI Name is required."];
        }

        if ((isCreate || Metric is not null) && KpiMath.Clean(Metric) is null)
        {
            errors["Metric"] = ["Metric is required."];
        }

        if (KpiMath.Clean(Status) is { } status && !KpiStatuses.All.Contains(status, StringComparer.OrdinalIgnoreCase))
        {
            errors["Status"] = [$"Status must be one of: {string.Join(", ", KpiStatuses.All)}."];
        }

        if (KpiMath.Clean(Direction) is { } direction && KpiDefaults.DirectionOf(direction) is null)
        {
            errors["Direction"] = [$"Direction must be one of: {string.Join(", ", KpiDefaults.Directions)}."];
        }

        if (KpiMath.Clean(AlertSeverity) is { } severity && AlertDefaults.SeverityOf(severity) is null)
        {
            errors["AlertSeverity"] = [$"Alert severity must be one of: {string.Join(", ", AlertDefaults.Severities)}."];
        }

        if (Target is { } t && (double.IsNaN(t) || double.IsInfinity(t)) || AmberFrom is { } a && (double.IsNaN(a) || double.IsInfinity(a)))
        {
            errors["Target"] = ["Target and Amber from must be numbers."];
        }

        return errors;
    }

    public void ApplyTo(KpiMaster kpi)
    {
        if (KpiMath.Clean(KpiName) is { } name) kpi.KpiName = name;
        if (Category is not null) kpi.Category = KpiDefaults.CategoryOf(Category) ?? KpiMath.Clean(Category);
        if (Metric is not null) kpi.Metric = KpiMath.Clean(Metric);
        if (Calculation is not null) kpi.FormulaDefinition = KpiMath.Clean(Calculation);
        if (Unit is not null) kpi.Unit = KpiMath.Clean(Unit);
        if (KpiDefaults.DirectionOf(Direction) is { } direction) kpi.Direction = direction;
        if (Target is { } target) kpi.ThresholdGreen = target;
        if (AmberFrom is { } amber) kpi.ThresholdAmber = amber;
        if (AssignedTo is not null) kpi.AssignedTo = KpiMath.Clean(AssignedTo);
        if (KpiMath.Clean(Status) is { } status) kpi.Status = KpiStatuses.Of(status);
        if (Description is not null) kpi.Description = KpiMath.Clean(Description);
        if (Frequency is not null) kpi.RefreshFrequency = KpiMath.Clean(Frequency);
        if (WidgetType is not null) kpi.WidgetType = KpiMath.Clean(WidgetType);
        if (DataSource is not null) kpi.DataSource = KpiMath.Clean(DataSource);
        if (AlertOnBreach is { } alert) kpi.AlertOnBreach = alert;
        if (AlertSeverity is not null) kpi.AlertSeverity = AlertDefaults.SeverityOf(AlertSeverity);
        if (AssetId is not null) kpi.AssetId = KpiMath.Clean(AssetId);
        if (AssetName is not null) kpi.AssetName = KpiMath.Clean(AssetName);

        kpi.ThresholdRed = kpi.ThresholdAmber;
    }
}

public sealed record UpdateKpiStatusRequest(string? Status, string? UserName = null);

public sealed record DuplicateKpiRequest(string? KpiName = null, string? UserName = null);

public sealed record BulkDeleteKpisRequest(List<string>? Ids, string? UserName = null);

/// <summary>Import (JSON form): rows of the Add KPI fields. A row whose KpiCode exists is updated when UpdateExisting, else skipped.</summary>
public sealed record ImportKpisRequest(List<SaveKpiRequest>? Rows, bool UpdateExisting = false, string? UserName = null);

public sealed record KpiImportRowResult(int Row, string? KpiCode, string? KpiName, string Outcome, string? Message);

public sealed record KpiImportResponse(int Created, int Updated, int Skipped, int Failed, IReadOnlyList<KpiImportRowResult> Rows);

/// <summary>Records an actual value. MeasuredAt defaults to now; a value in red raises an alert when the KPI's Alerts setting is on.</summary>
public sealed record RecordKpiReadingRequest(double? Value, DateTime? MeasuredAt = null, string? Remarks = null, string? Source = null, string? UserName = null);

public sealed record KpiReadingResponse(
    string Id,
    string KpiMasterId,
    string? KpiCode,
    double Value,
    string ValueText,
    DateTime MeasuredAt,
    double? Target,
    double? AmberFrom,
    string Performance,
    double? Score,
    string? Source,
    string? Remarks,
    string? AlertId,
    DateTime? CreatedAt,
    string? CreatedBy)
{
    public static KpiReadingResponse From(KpiReading r, KpiMaster? kpi)
    {
        var lower = kpi is not null && KpiDefaults.IsLowerBetter(kpi);
        var performance = r.Performance ?? KpiMath.PerformanceOf(r.Value, r.Target, r.AmberFrom, lower);

        return new KpiReadingResponse(
            r.Id, r.KpiMasterId, r.KpiCode ?? kpi?.KpiId, r.Value, KpiMath.Format(r.Value, kpi?.Unit), r.MeasuredAt, r.Target, r.AmberFrom,
            performance, KpiMath.Score(r.Value, r.Target, lower), r.Source, r.Remarks, r.AlertId, r.CreatedAt, r.CreatedBy);
    }
}

public sealed record KpiResponse(
    string Id,
    string KpiCode,
    string KpiName,
    string Category,
    string? Metric,
    string? Calculation,
    string? Unit,
    string Direction,
    double? Target,
    double? AmberFrom,
    string? TargetText,
    string? GreenText,
    string? AmberText,
    string? RedText,
    string AssignedTo,
    string Status,
    string? Description,
    string Frequency,
    string? WidgetType,
    string DataSource,
    bool AlertOnBreach,
    string? AlertSeverity,
    double? LastValue,
    string? LastValueText,
    DateTime? LastValueAt,
    string Performance,
    string PerformanceLabel,
    double? Score,
    int UsedByTemplates,
    string? AssetId,
    string? AssetName,
    DateTime? CreatedAt,
    string? CreatedBy,
    DateTime? UpdatedAt,
    string? UpdatedBy)
{
    public static KpiResponse From(KpiMaster k, int usedByTemplates = 0)
    {
        var lower = KpiDefaults.IsLowerBetter(k);
        var target = k.ThresholdGreen;
        var amber = k.ThresholdAmber ?? k.ThresholdRed;
        var performance = k.LastValue is { } v ? KpiMath.PerformanceOf(v, target, amber, lower) : KpiPerformance.NoData;
        var (green, amberText, red) = KpiMath.ThresholdTexts(target, amber, lower, k.Unit);

        return new KpiResponse(
            k.Id,
            k.KpiId,
            k.KpiName,
            k.Category ?? KpiDefaults.DefaultCategory,
            k.Metric,
            k.FormulaDefinition,
            k.Unit,
            lower ? KpiDefaults.LowerIsBetter : KpiDefaults.HigherIsBetter,
            target,
            amber,
            target is { } t ? (lower ? "≤" : "≥") + KpiMath.Format(t, k.Unit) : null,
            green,
            amberText,
            red,
            k.AssignedTo ?? KpiDefaults.DefaultTeam,
            KpiStatuses.Of(k.Status),
            k.Description,
            k.RefreshFrequency ?? KpiDefaults.DefaultFrequency,
            k.WidgetType,
            k.DataSource ?? "Manual",
            k.AlertOnBreach,
            k.AlertSeverity,
            k.LastValue,
            k.LastValue is { } lv ? KpiMath.Format(lv, k.Unit) : null,
            k.LastValueAt,
            performance,
            KpiPerformance.Label(performance),
            k.LastValue is { } value ? KpiMath.Score(value, target, lower) : null,
            usedByTemplates,
            k.AssetId,
            k.AssetName,
            k.CreatedAt,
            k.CreatedBy,
            k.UpdatedAt,
            k.UpdatedBy);
    }
}

public sealed record KpiPageResponse(IReadOnlyList<KpiResponse> Items, long Total, int Page, int PageSize);

public sealed record KpiOverviewSlice(string Performance, string Label, int Count, double Percent);

public sealed record KpiTrendPoint(DateTime Date, string Label, double? Score, int Readings, int Green, int Amber, int Red);

public sealed record KpiCategoryCount(string Category, int Count, int Active, double? AverageScore);

/// <summary>
/// Cards: Total / Active / Paused / Inactive KPIs; Overall Performance = the average score of the active KPIs' latest
/// reading in the last 30 days (score = attainment of the target, 0–100); vs. Previous Period = the change in points
/// against the 30 days before. Charts: performance overview (latest reading of each active KPI: ≥ Target / Within
/// Tolerance / Below Threshold / No Data), the 30-day trend (average score of each day's readings), KPIs by category.
/// </summary>
public sealed record KpiSummaryResponse(
    int Total,
    int Active,
    int Paused,
    int Inactive,
    double? OverallPerformance,
    double? PreviousPerformance,
    double? ChangeVsPrevious,
    IReadOnlyList<KpiOverviewSlice> Overview,
    IReadOnlyList<KpiTrendPoint> Trend,
    IReadOnlyList<KpiCategoryCount> ByCategory);

public static class KpiMath
{
    public static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>Higher is better: Green at or above the target, Amber at or above the amber limit, else Red (mirrored for lower is better).</summary>
    public static string PerformanceOf(double value, double? target, double? amberFrom, bool lowerIsBetter)
    {
        if (target is not { } t)
        {
            return KpiPerformance.NoData;
        }

        if (lowerIsBetter)
        {
            return value <= t ? KpiPerformance.Green : amberFrom is { } a && value <= a ? KpiPerformance.Amber : KpiPerformance.Red;
        }

        return value >= t ? KpiPerformance.Green : amberFrom is { } b && value >= b ? KpiPerformance.Amber : KpiPerformance.Red;
    }

    /// <summary>Attainment of the target, 0–100: value ÷ target (target ÷ value when lower is better), capped at 100.</summary>
    public static double? Score(double value, double? target, bool lowerIsBetter)
    {
        if (target is not { } t)
        {
            return null;
        }

        double score;

        if (lowerIsBetter)
        {
            score = value <= t ? 100 : t <= 0 ? 0 : 100 * t / value;
        }
        else
        {
            score = value >= t ? 100 : t <= 0 ? 0 : 100 * value / t;
        }

        return Math.Round(Math.Clamp(score, 0, 100), 1);
    }

    /// <summary>The Thresholds column: green "≥98%", amber "95–98%", red "&lt;95%" (mirrored for lower is better).</summary>
    public static (string? Green, string? Amber, string? Red) ThresholdTexts(double? target, double? amberFrom, bool lowerIsBetter, string? unit)
    {
        if (target is not { } t)
        {
            return (null, null, null);
        }

        if (amberFrom is not { } a)
        {
            return lowerIsBetter
                ? ("≤" + Format(t, unit), null, ">" + Format(t, unit))
                : ("≥" + Format(t, unit), null, "<" + Format(t, unit));
        }

        return lowerIsBetter
            ? ("≤" + Format(t, unit), $"{Number(t)}–{Format(a, unit)}", ">" + Format(a, unit))
            : ("≥" + Format(t, unit), $"{Number(a)}–{Format(t, unit)}", "<" + Format(a, unit));
    }

    /// <summary>Thresholds must be on the right side of the target: amber below it when higher is better, above it when lower is.</summary>
    public static string? ThresholdError(KpiMaster kpi)
    {
        if (kpi.ThresholdGreen is not { } target || kpi.ThresholdAmber is not { } amber)
        {
            return null;
        }

        if (KpiDefaults.IsLowerBetter(kpi))
        {
            return amber < target ? "When lower is better, Amber from must be at or above the Target." : null;
        }

        return amber > target ? "Amber from must be at or below the Target." : null;
    }

    /// <summary>The amber limit when none is given: 80 for the default 90 % target, else 10 points (or 10 %) on the wrong side of the target.</summary>
    public static double DefaultAmber(double target, bool lowerIsBetter, string? unit)
    {
        var step = unit == "%" || unit is null ? 10 : Math.Abs(target) * 0.1;
        return Math.Round(lowerIsBetter ? target + step : target - step, 2);
    }

    public static string Number(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    public static string Format(double value, string? unit) => unit switch
    {
        null or "" => Number(value),
        "%" => Number(value) + "%",
        _ => $"{Number(value)} {unit}"
    };
}
