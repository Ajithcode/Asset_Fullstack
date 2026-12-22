namespace A360.ReportAnalytics.Api.Contracts;

/// <summary>
/// Query for GET /api/standard-reports/{reportId}/details on an Asset Movement report. Every value is optional; without dates
/// or times the report's saved period is used. Date picks one day (same as StartDate = EndDate = Date).
/// Dates are yyyy-MM-dd and times HH:mm or HH:mm:ss, both in TimeZone (default: the report's time zone).
/// </summary>
public sealed record AssetMovementReportRequest(
    DateOnly? Date = null,
    DateOnly? StartDate = null,
    DateOnly? EndDate = null,
    TimeOnly? StartTime = null,
    TimeOnly? EndTime = null,
    string? TimeZone = null,
    string? AssetId = null,
    string? Category = null,
    string? SubCategory = null)
{
    public bool NamesPeriod => Date is not null || StartDate is not null || EndDate is not null || StartTime is not null || EndTime is not null;
}

/// <summary>
/// ToUtc is exclusive: a visit is included when it overlaps [FromUtc, ToUtc). Note is set when the period reaches back before the
/// fast-mode cut-over (no zone visits exist before it).
/// </summary>
public sealed record AssetMovementReportResponse(
    DateTime? FromUtc,
    DateTime? ToUtc,
    string TimeZone,
    int TotalRecords,
    bool Truncated,
    IReadOnlyList<AssetMovementDateGroup> Dates,
    string? Note = null);

/// <summary>The zone visits that start on one calendar date (in the report's time zone), oldest first.</summary>
public sealed record AssetMovementDateGroup(
    string Date,
    int RecordCount,
    IReadOnlyList<AssetMovementRow> Records);

/// <summary>
/// One zone visit of an asset. ZoneIn / ZoneOut are UTC (ZoneOut null while current); ZoneInLocal / ZoneOutLocal are in the report's
/// time zone (yyyy-MM-dd HH:mm:ss; ZoneOutLocal is "Current" for an open visit). TimeSpent is HH:mm:ss (hours may pass 24; for a
/// current visit up to now). ZoneName is the Master Data name of the stored zone id.
/// </summary>
/// <param name="AssetId">The asset registration id (e.g. AR000001).</param>
/// <param name="TagId">The asset's tag.</param>
/// <param name="DeviceId">The device that decided the zone (name and type in DeviceName / DeviceType: Gateway or Repeater).</param>
/// <param name="FromZone">The zone of the tag's previous visit, null for its first.</param>
public sealed record AssetMovementRow(
    string AssetId,
    string? AssetName,
    string? Category,
    string? SubCategory,
    string TagId,
    string? ZoneName,
    string DeviceId,
    string? DeviceName,
    string DeviceType,
    DateTime ZoneIn,
    DateTime? ZoneOut,
    string ZoneInLocal,
    string ZoneOutLocal,
    long TimeSpentSeconds,
    string TimeSpent,
    bool IsCurrent,
    string? FromZone);
