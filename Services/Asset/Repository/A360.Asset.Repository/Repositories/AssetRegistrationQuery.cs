using A360.Asset.Domain.Entities;

namespace A360.Asset.Repository.Repositories;

/// <summary>Filters, sorting and paging for the asset list. Empty values mean "all".</summary>
public sealed record AssetRegistrationQuery(
    string? Search,
    string? Category,
    string? AssetType,
    string? Status,
    string? LocationId,
    string? Department,
    string? CustodianUserId,
    string? Criticality,
    string? Manufacturer,
    string? SortBy,
    bool SortDescending,
    int Page,
    int PageSize,
    string? Condition = null,
    string? LifecycleStage = null,
    string? MaintenanceDue = null);

/// <summary>The asset list's Maintenance Due filter, on the next maintenance date.</summary>
public static class AssetListMaintenanceDue
{
    /// <summary>Next maintenance date is before today.</summary>
    public const string Overdue = "overdue";

    /// <summary>Due today or within the next 30 days.</summary>
    public const string Within30Days = "30";

    /// <summary>Due today or within the next 90 days.</summary>
    public const string Within90Days = "90";

    /// <summary>No next maintenance date.</summary>
    public const string None = "none";

    public static IReadOnlyList<string> All { get; } = [Overdue, Within30Days, Within90Days, None];

    public static bool IsValid(string? value) =>
        string.IsNullOrWhiteSpace(value) || All.Contains(value.Trim(), StringComparer.OrdinalIgnoreCase);
}

/// <param name="StatusCounts">
/// Asset counts per status for the same filters except Status, so the summary cards
/// keep showing every status while one is selected.
/// </param>
public sealed record AssetRegistrationQueryResult(
    IReadOnlyCollection<AssetRegistration> Items,
    long TotalCount,
    IReadOnlyDictionary<string, long> StatusCounts);
