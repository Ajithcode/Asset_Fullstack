namespace A360.MovementCustody.Api.Contracts;

public sealed record ReportColumnResponse(string Key, string Label);

public sealed record ReportScheduleResponse(
    string Frequency,
    string Label,
    string Time,
    string? DayOfWeek,
    int? DayOfMonth,
    IReadOnlyList<string> Formats,
    IReadOnlyList<string> Recipients,
    string? SiteId,
    string? Category,
    string? Custodian,
    bool Enabled,
    DateTime? NextRunAt,
    DateTime? LastRunAt,
    bool IsDefault);

public sealed record ReportCatalogueItem(
    string Code,
    string Name,
    string Category,
    string Description,
    IReadOnlyList<string> DataSources,
    IReadOnlyList<string> Formats,
    bool Snapshot,
    ReportScheduleResponse Schedule,
    DateTime? LastGeneratedAt);

/// <summary>The KPI cards and the Report Catalogue.</summary>
public sealed record ReportCatalogueResponse(
    int ReportsInCatalogue,
    int Scheduled,
    int OnDemand,
    int GeneratedToday,
    int Categories,
    IReadOnlyDictionary<string, int> ByCategory,
    IReadOnlyList<ReportCatalogueItem> Reports);

public sealed record ReportRunResponse(
    string Id,
    string ReportCode,
    string ReportName,
    string Trigger,
    string Format,
    DateTime GeneratedAt,
    string? GeneratedBy,
    DateTime? From,
    DateTime? To,
    string? SiteId,
    string? Category,
    string? Custodian,
    int RowCount,
    string FileName,
    bool Downloadable,
    IReadOnlyList<string> Recipients,
    string? Error);

public sealed record ReportDetailResponse(
    ReportCatalogueItem Report,
    IReadOnlyList<ReportColumnResponse> Columns,
    IReadOnlyList<string> Filters,
    DateTime DefaultFrom,
    DateTime DefaultTo,
    IReadOnlyList<ReportRunResponse> RecentRuns);

/// <summary>Run / Preview filters. To given as a date means the end of that day.</summary>
public sealed record ReportRunRequest(
    DateTime? From = null,
    DateTime? To = null,
    string? SiteId = null,
    string? Category = null,
    string? Custodian = null,
    string? ClientId = null);

public sealed record ReportPreviewResponse(
    string Code,
    string Name,
    string Filters,
    DateTime From,
    DateTime To,
    DateTime GeneratedAt,
    IReadOnlyList<ReportColumnResponse> Columns,
    IReadOnlyList<IReadOnlyDictionary<string, string?>> Rows,
    int TotalRows,
    bool Truncated,
    IReadOnlyDictionary<string, string> Summary);

public sealed record ReportScheduleRequest(
    string? Frequency,
    string? Time = null,
    string? DayOfWeek = null,
    int? DayOfMonth = null,
    List<string>? Formats = null,
    List<string>? Recipients = null,
    string? SiteId = null,
    string? Category = null,
    string? Custodian = null,
    bool? Enabled = null);

public sealed record ReportOptionItem(string Id, string Name);

public sealed record ReportOptionsResponse(
    IReadOnlyList<ReportOptionItem> Sites,
    IReadOnlyList<string> AssetCategories,
    IReadOnlyList<ReportOptionItem> Custodians,
    IReadOnlyList<string> ReportCategories,
    IReadOnlyList<string> Formats,
    IReadOnlyList<string> Frequencies);
