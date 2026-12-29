namespace A360.Dashboard.Repository.FinancialOverview;

// Read-only views of records other services own in the shared Asset360 database.

/// <param name="Id">The registration's _id, as in the dashboard scope.</param>
/// <param name="LifeYears">The asset's own useful life, else its type's.</param>
/// <param name="SalvagePercent">0-100, from its type, like the rate and method.</param>
public sealed record FinancialAsset(
    string Id, string? Status, double? Cost, string? Currency, DateTime? PurchaseDate, DateTime? CreatedAt,
    double? LifeYears, double? SalvagePercent, double? RatePercent, string? DepreciationMethod);

/// <summary>Money spent on one day.</summary>
/// <param name="Category">See <see cref="CostCategories"/>.</param>
/// <param name="Currency">Null when the record has none: work orders and stock are kept without a currency.</param>
/// <param name="SiteKeys">Ids or names that say where it was spent when the asset does not.</param>
public sealed record FinancialCost(
    string Category, string Id, string? Reference, string? Title, DateTime Date, double Amount, string? Currency, string? AssetKey, string? AssetName, IReadOnlyList<string?> SiteKeys);

public static class CostCategories
{
    public const string Maintenance = "maintenance";
    public const string Operations = "operations";
    public const string Inventory = "inventory";
    public const string Compliance = "compliance";
    public const string Contracts = "contracts";
    public const string Other = "other";
}

/// <param name="End">The end date, or the day it was terminated when earlier; null for an open-ended contract.</param>
public sealed record FinancialContract(
    string Id, string? Number, string? Title, IReadOnlyList<string> AssetKeys, IReadOnlyList<string> SiteKeys, double Value, string? Currency, string? BillingFrequency,
    DateTime Start, DateTime? PlannedEnd, DateTime? End);

/// <summary>A cost tracking record: what was spent on an asset against the budget set for it.</summary>
public sealed record FinancialBudget(string? AssetKey, string? AssetName, DateTime Date, double Budget, double Actual);

public sealed record FinancialUsage(string? AssetKey, string? SiteName, DateTime Date, double RunningMinutes, double IdleMinutes);

/// <summary>A disposal request waiting for approval, or approved and not carried out yet.</summary>
public sealed record FinancialDisposal(
    string Id, string? Number, string? Title, string Status, DateTime? RequestedAt, DateTime? ExpectedAt, double? Cost, double? BookValue, string? Currency,
    IReadOnlyList<string> AssetKeys, IReadOnlyList<string> Locations);
