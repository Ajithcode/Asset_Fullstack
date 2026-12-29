namespace A360.Dashboard.Api.Contracts;

/// <param name="Value">Null when there is no data to work it out from.</param>
/// <param name="Change">Against the previous period; null when that has no data.</param>
/// <param name="ChangeUnit">"%" (relative change) or "pts" (percentage points).</param>
public sealed record KpiCard(double? Value, string Unit, double? Change = null, string? ChangeUnit = null, bool HigherIsBetter = true);

/// <param name="AssetHealth">Average score of the assessed assets at the end of the period, against its start.</param>
/// <param name="MaintenanceSla">See <see cref="KpiSla"/>.</param>
/// <param name="InspectionCompliance">The compliance rate of the Inspection Overview: passed ÷ completed.</param>
/// <param name="OperationalEfficiency">Average OEE of the period's production runs, as on the WIP / Operations Overview.</param>
/// <param name="AssetUtilization">Running ÷ (running + idle) time, as on the Executive Dashboard.</param>
/// <param name="OverallCompliance">As on the Compliance Overview.</param>
public sealed record KpiCards(
    KpiCard AssetHealth, KpiCard MaintenanceSla, KpiCard InspectionCompliance, KpiCard OperationalEfficiency, KpiCard AssetUtilization, KpiCard OverallCompliance);

/// <param name="Unit">%, hours or currency (in the response's Currency).</param>
/// <param name="Comparison">AtLeast or AtMost.</param>
/// <param name="Target">Dashboard:KpiTargets:{Key} in the settings, else the default; null when none applies.</param>
/// <param name="Status">On Target or Off Target; null without a value or a target.</param>
public sealed record KpiRow(string Key, string Name, string Unit, double? Current, string Comparison, double? Target, string? Status);

/// <param name="Month">yyyy-MM; the current month is up to now.</param>
public sealed record KpiTrendPoint(string Month, string Label, double? AssetHealth, double? MaintenanceSla, double? OperationalEfficiency);

/// <param name="Tone">positive, negative or neutral.</param>
public sealed record KpiInsight(string Key, string Tone, string Message);

/// <param name="Measure">What the percentage is, as it differs per module.</param>
public sealed record KpiModule(string Key, string Name, double? Percent, string Measure);

public sealed record KpiSlice(string Key, string Name, int Count, double Percent);

/// <summary>
/// The work orders finished in the period or open at its end that have a due date. Breached = finished after the due day, or
/// open and overdue; AtRisk = open and due within 3 days.
/// </summary>
/// <param name="Adherence">Not breached ÷ all × 100; null without work orders.</param>
public sealed record KpiSla(int Total, double? Adherence, IReadOnlyList<KpiSlice> Items);

/// <param name="MaintenanceCostYtd">Since 1 January, against the same dates a year earlier.</param>
/// <param name="NetBookValue">Of the assets held now; the change is what they lost since 1 January.</param>
/// <param name="AssetRoi">Always null: no income is recorded per asset.</param>
public sealed record KpiValueWidget(KpiCard MaintenanceCostYtd, KpiCard NetBookValue, KpiCard AssetRoi);

public sealed record KpiCategoryHealth(string Name, int Assets, int Rated, double? Score);

/// <param name="Bands">Healthy (90+), Watch (70 – 89) and Critical (below 70) by score, and Not Rated: never assessed, or disposed.</param>
public sealed record KpiHealthWidget(double? Overall, int Assets, IReadOnlyList<KpiSlice> Bands, IReadOnlyList<KpiCategoryHealth> Categories);

/// <summary>Ranked by the average of the figures the site has.</summary>
public sealed record KpiSite(int Rank, string Id, string Name, double? AssetHealth, double? Sla, double? Utilization);

public sealed record KpiFocusArea(int Rank, string Key, string Message);

public sealed record KpisInsightsResponse(
    DateTime From,
    DateTime To,
    DateTime GeneratedAt,
    string? Currency,
    KpiCards Cards,
    IReadOnlyList<KpiRow> Kpis,
    IReadOnlyList<KpiTrendPoint> Trends,
    IReadOnlyList<KpiInsight> Insights,
    IReadOnlyList<KpiModule> Modules,
    KpiSla Sla,
    KpiValueWidget Value,
    KpiHealthWidget Health,
    IReadOnlyList<KpiSite> TopSites,
    IReadOnlyList<KpiFocusArea> FocusAreas);
