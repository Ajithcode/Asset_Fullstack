using Microsoft.AspNetCore.Mvc;

namespace A360.Dashboard.Api.Contracts;

/// <summary>
/// The Organization / Site / period dropdowns of the Financial Overview. The period is <c>period</c> = last-12-months (default:
/// this month and the 11 before it) or ytd (since 1 January), else the last <c>days</c> days, else <c>from</c> … <c>to</c>.
/// </summary>
public sealed class FinancialOverviewQuery
{
    public const string Last12Months = "last-12-months";
    public const string YearToDate = "ytd";

    [FromQuery(Name = "organizationId")]
    public string? OrganizationId { get; init; }

    [FromQuery(Name = "siteId")]
    public string? SiteId { get; init; }

    [FromQuery(Name = "period")]
    public string? Period { get; init; }

    [FromQuery(Name = "days")]
    public int? Days { get; init; }

    [FromQuery(Name = "from")]
    public DateTime? From { get; init; }

    [FromQuery(Name = "to")]
    public DateTime? To { get; init; }

    /// <summary>The named period in use; null when the days or dates were given instead.</summary>
    public string? Preset => Period?.Trim().ToLowerInvariant() is { Length: > 0 } period ? period : Days is null && From is null && To is null ? Last12Months : null;

    /// <summary>Null when valid; otherwise the errors per query parameter.</summary>
    public Dictionary<string, string[]>? Validate() => Preset is null or Last12Months or YearToDate
        ? Filter(DateTime.UtcNow).Validate()
        : new() { ["period"] = [$"period must be {Last12Months} or {YearToDate}."] };

    public DashboardFilterQuery Filter(DateTime now)
    {
        var month = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        return new DashboardFilterQuery
        {
            OrganizationId = OrganizationId,
            SiteId = SiteId,
            Days = Preset is null ? Days : null,
            From = Preset switch { null => From, YearToDate => month.AddMonths(1 - now.Month), _ => month.AddMonths(-11) },
            To = Preset is null ? To : null
        };
    }

    /// <summary>What the period is compared with: the same dates a year earlier for a named period, else the same length just before.</summary>
    public DashboardPeriod Previous(DashboardPeriod period) =>
        Preset is null ? period.Previous : new DashboardPeriod(period.From.AddYears(-1), period.To.AddYears(-1));
}

public sealed record FinancialPeriodOption(string Key, string Name);

public sealed record FinancialFiltersResponse(
    IReadOnlyList<DashboardOrganizationOption> Organizations, IReadOnlyList<DashboardSiteOption> Sites, IReadOnlyList<FinancialPeriodOption> Periods, string DefaultPeriod);

/// <param name="Value">Null when there is no data to work it out from.</param>
/// <param name="Unit">"currency" (in the response's Currency) or "%".</param>
/// <param name="Change">Against the previous period; null when that has no data.</param>
/// <param name="ChangeUnit">"%" (relative change) or "pts" (percentage points, for values that are percentages).</param>
public sealed record FinancialKpi(double? Value, string Unit, double? Change = null, string? ChangeUnit = null, bool HigherIsBetter = true);

/// <param name="TotalAssetValue">Purchase cost of the assets held now.</param>
/// <param name="Depreciation">What those assets lost in value during the period.</param>
/// <param name="Opex">All running costs of the period, maintenance included: the total of CostByCategory.</param>
public sealed record FinancialCards(
    FinancialKpi TotalAssetValue,
    FinancialKpi NetBookValue,
    FinancialKpi Depreciation,
    FinancialKpi MaintenanceCost,
    FinancialKpi Opex,
    FinancialKpi BudgetUtilization);

public sealed record FinancialAmount(string Key, string Name, double Amount, double Percent);

public sealed record FinancialBreakdown(double Total, IReadOnlyList<FinancialAmount> Items);

/// <param name="Month">yyyy-MM.</param>
public sealed record FinancialMonth(string Month, string Label, double TotalCost, double MaintenanceCost);

/// <summary>From the cost tracking records, the only place budgets are kept: both sides are maintenance money of the same records.</summary>
/// <param name="Utilization">Actual ÷ budget × 100; null without a budget.</param>
public sealed record FinancialBudgetWidget(double Budget, double Actual, double? Utilization);

/// <param name="NetBookValue">At the end of the year (now, for the current one), of the assets held now that were owned by then.</param>
public sealed record FinancialYear(int Year, double NetBookValue, double Depreciation);

/// <param name="AssetRoi">Always null: no income is recorded per asset.</param>
/// <param name="AssetUtilization">Running time ÷ (running + idle) time.</param>
/// <param name="CostPerAsset">Opex ÷ assets held.</param>
public sealed record FinancialPerformance(FinancialKpi AssetRoi, FinancialKpi AssetUtilization, FinancialKpi CostPerAsset);

/// <param name="Percent">Share of all maintenance cost.</param>
public sealed record FinancialCostDriver(int Rank, string? AssetId, string? AssetTag, string? AssetName, string? Category, double MaintenanceCost, double Percent);

/// <param name="Key">over-budget and end-of-life open /assets?view=…; disposals opens /disposals; savings is over-budget's money.</param>
/// <param name="Severity">Critical, Warning, Info or Success.</param>
public sealed record FinancialAlert(string Key, string Severity, int? Count, double? Amount, string Message);

/// <summary>Records in another currency than the dashboard's; they are left out of every amount, never converted.</summary>
public sealed record FinancialOtherCurrency(string Currency, int Assets, double AssetValue, double Cost);

/// <param name="Currency">Dashboard:Currency, else the one most assets are bought in. Records without a currency count as this one.</param>
/// <param name="AssetsNotDepreciated">Assets held at cost for want of a purchase date or useful life.</param>
/// <param name="AssetsWithoutCost">Assets held that have no purchase cost.</param>
public sealed record FinancialOverviewResponse(
    DateTime From,
    DateTime To,
    DateTime GeneratedAt,
    string? Currency,
    FinancialCards Cards,
    FinancialBreakdown CostByCategory,
    IReadOnlyList<FinancialMonth> MonthlyTrend,
    FinancialBudgetWidget Budget,
    IReadOnlyList<FinancialYear> AssetValueByYear,
    IReadOnlyList<FinancialAmount> CostBySite,
    IReadOnlyList<FinancialAmount> CostByAssetCategory,
    FinancialPerformance Performance,
    IReadOnlyList<FinancialCostDriver> TopCostDrivers,
    IReadOnlyList<FinancialAlert> Alerts,
    int AssetsNotDepreciated,
    int AssetsWithoutCost,
    IReadOnlyList<FinancialOtherCurrency> OtherCurrencies);

/// <param name="Reference">The work order, consumption, stock transaction, contract or disposal request number.</param>
public sealed record FinancialCostRow(
    string Category, string Id, string? Reference, string? Title, DateTime Date, double Amount, string? AssetId, string? AssetTag, string? AssetName, string? Site);

/// <param name="Budget">From cost tracking, like Actual; null in the end-of-life view.</param>
/// <param name="EndOfLife">Purchase date plus useful life; null in the over-budget view.</param>
public sealed record FinancialAssetRow(
    string? AssetId, string? AssetTag, string? AssetName, string? Category, string? Site, double? Budget, double? Actual, double? OverBudgetPercent,
    DateTime? PurchaseDate, double? LifeYears, DateTime? EndOfLife, double? NetBookValue);

public sealed record FinancialDisposalRow(
    string Id, string? RequestNumber, string? Title, string Status, DateTime? RequestedAt, DateTime? ExpectedAt, int Assets, double? Cost, double? BookValue, string? Currency);
