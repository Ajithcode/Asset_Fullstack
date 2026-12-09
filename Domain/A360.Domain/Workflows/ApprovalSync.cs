namespace A360.Domain.Workflows;

/// <summary>
/// A module's approval request as it stands now, sent to the Workflows service so approvers see it in their task list
/// (PUT /api/workflow-approval-tasks/by-source). The whole state is sent each time, so a resend or an out-of-order
/// delivery is harmless: Workflows keeps the highest <see cref="Version"/>.
/// </summary>
/// <param name="SourceModule">e.g. "Movement &amp; Custody".</param>
/// <param name="SourceType">e.g. "Asset Movement", "Reservation", "Ownership Change".</param>
/// <param name="RecordStatus">The request's own status (Requested, Approved, Rejected, Cancelled, ...).</param>
/// <param name="Version">Increases with every change of the request (its last-updated time in ticks).</param>
public sealed record ApprovalSyncRequest(
    string SourceModule,
    string SourceType,
    string SourceId,
    string? SourceNumber,
    string? Title,
    string RecordStatus,
    bool AwaitingDecision,
    string? RequestedBy,
    string? Priority,
    DateTime? DueDate,
    string? Link,
    long Version,
    string? ClientId,
    string? TenantId,
    List<ApprovalSyncStep> Steps);

/// <param name="Status">Pending (its turn), Waiting (a later level), Approved, Rejected or Skipped.</param>
public sealed record ApprovalSyncStep(
    int Level,
    string? Role,
    string? UserName,
    string? Name,
    string Status,
    string? ActedBy,
    DateTime? ActedAt,
    string? Remarks);

public static class ApprovalTaskStatus
{
    public const string Pending = "Pending";
    public const string Waiting = "Waiting";
    public const string Approved = "Approved";
    public const string Rejected = "Rejected";
    public const string Skipped = "Skipped";

    /// <summary>The request ended (cancelled, rejected at another level) before this level decided.</summary>
    public const string Closed = "Closed";
}
