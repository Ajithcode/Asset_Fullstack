namespace A360.Dashboard.Repository.InspectionOverview;

// Read-only views of records the Inspection service owns in the shared Asset360 database.

/// <param name="AssetCode">The asset's registration id, tag or _id; the first one when several are in scope.</param>
/// <param name="Failed">Its result is Fail, or a checklist item failed.</param>
public sealed record OverviewInspection(
    string Id,
    string? Code,
    string? Title,
    string? TypeName,
    string? TypeShort,
    string? Priority,
    string? Status,
    string? AssetCode,
    string? AssetName,
    string? SiteName,
    string? Location,
    string? AssignedTo,
    DateTime? DueDate,
    DateTime? ScheduledStart,
    DateTime? StartedAt,
    DateTime? CompletedAt,
    DateTime? CreatedAt,
    bool Failed,
    int FindingsCount);

public sealed record OverviewFinding(
    string? InspectionCode,
    string? AssetCode,
    string? SiteName,
    string? Location,
    string? Severity,
    string? Status,
    DateTime? DueDate,
    DateTime? CreatedAt);
