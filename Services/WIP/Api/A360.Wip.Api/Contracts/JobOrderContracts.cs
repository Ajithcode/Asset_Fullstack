using A360.Wip.Domain.Entities;

namespace A360.Wip.Api.Contracts;

// ---------------------------------------------------------------------------------------------
// Job Order (Instance). PlannedStart / DueDate are the form's date-time inputs and are stored as
// sent. Linked Asset is one asset code (e.g. CNC-00123); several may be sent comma separated or
// as LinkedAssets. The template is fixed once the order exists.
// ---------------------------------------------------------------------------------------------

public sealed record CreateJobOrderRequest(
    string? JobOrderNo,
    string? JobName,
    string? TemplateId,
    string? LinkedAsset,
    List<string>? LinkedAssets,
    string? LocationId,
    string? Location,
    string? Priority,
    DateTime? PlannedStart,
    DateTime? DueDate,
    string? AssignedTo,
    string? SupervisorId,
    string? Description,
    string? ClientId,
    string? TenantId,
    string? UserName,
    string? ProjectId = null,
    string? WorkOrderRef = null,
    string? LinkedIssueId = null,
    string? Team = null,
    string? SupportingTeam = null,
    List<string>? Tools = null,
    string? AssetName = null)
{
    public List<string> AllLinkedAssets() => JobOrderText.Assets(LinkedAsset, LinkedAssets);
}

public sealed record UpdateJobOrderRequest(
    string? JobName,
    string? LinkedAsset,
    List<string>? LinkedAssets,
    string? LocationId,
    string? Location,
    string? Priority,
    DateTime? PlannedStart,
    DateTime? DueDate,
    string? AssignedTo,
    string? SupervisorId,
    string? Description,
    string? Remarks,
    string? UserName,
    string? ProjectId = null,
    string? WorkOrderRef = null,
    string? LinkedIssueId = null,
    string? Team = null,
    string? SupportingTeam = null,
    List<string>? Tools = null,
    string? AssetName = null)
{
    public List<string> AllLinkedAssets() => JobOrderText.Assets(LinkedAsset, LinkedAssets);

    /// <remarks>ProjectId: null keeps the order's project, "" removes it.</remarks>
    public void ApplyTo(JobOrder order)
    {
        if (ProjectId is not null)
        {
            order.ProjectId = JobOrderText.Clean(ProjectId);
        }

        var assets = AllLinkedAssets();

        order.JobName = JobName!.Trim();
        order.LinkedAssets = assets;
        order.AssetId = assets.FirstOrDefault();
        order.LocationId = JobOrderText.Clean(LocationId) ?? JobOrderText.Clean(Location);
        order.LocationName = JobOrderText.Clean(Location) ?? JobOrderText.Clean(LocationId);
        order.Priority = JobTemplatePriorities.Normalize(Priority) ?? order.Priority;
        order.PlannedStartDate = PlannedStart;
        order.PlannedEndDate = DueDate;
        order.AssignedTo = JobOrderText.Clean(AssignedTo);
        order.SupervisorId = JobOrderText.Clean(SupervisorId);
        order.Description = JobOrderText.Clean(Description);
        order.Remarks = JobOrderText.Clean(Remarks);

        // Overview fields: null keeps the stored value, "" (or [] for Tools) clears it.
        if (WorkOrderRef is not null) order.WorkOrderRef = JobOrderText.Clean(WorkOrderRef);
        if (LinkedIssueId is not null) order.LinkedIssueId = JobOrderText.Clean(LinkedIssueId);
        if (Team is not null) order.Team = JobOrderText.Clean(Team);
        if (SupportingTeam is not null) order.SupportingTeam = JobOrderText.Clean(SupportingTeam);
        if (Tools is not null) order.Tools = JobOrderText.List(Tools);
        if (AssetName is not null) order.AssetName = JobOrderText.Clean(AssetName);
        JobOrderText.StampAssigned(order, DateTime.UtcNow);
    }
}

public sealed record UpdateJobOrderStatusRequest(string? Status, string? Notes, string? UserName);

public sealed record UpdateJobOrderProgressRequest(double? ProgressPercentage, string? UserName);

public sealed record UpdateJobOrderTaskRequest(bool? IsCompleted, string? UserName);

public sealed record AddJobOrderTaskRequest(string? TaskName, string? Description, int? EstimatedDurationMinutes, bool? IsMandatory, string? UserName);

public sealed record DuplicateJobOrderRequest(string? JobName, DateTime? PlannedStart, DateTime? DueDate, string? UserName);

public sealed record BulkDeleteJobOrdersRequest(List<string>? Ids, string? UserName);

/// <summary>One row of the Job Order (Instance) grid.</summary>
public sealed record JobOrderListItemResponse(
    string Id,
    string JobOrderNo,
    string JobName,
    string? TemplateId,
    string? TemplateCode,
    string? TemplateName,
    string? Category,
    string? OperationType,
    IReadOnlyList<string> LinkedAssets,
    string? LocationId,
    string? Location,
    string Priority,
    DateTime? PlannedStart,
    DateTime? DueDate,
    double ProgressPercentage,
    string Status,
    bool IsOverdue,
    string? AssignedTo,
    DateTime? CreatedAt,
    DateTime? UpdatedAt)
{
    public string? LifecycleStatus { get; init; }
    public string? ScheduleHealth { get; init; }
    public string? CurrentStage { get; init; }
    public string? ProcessCode { get; init; }
    public double? PlannedQuantity { get; init; }
    public double GoodQuantity { get; init; }
    public string? ExternalOrderNo { get; init; }
    public string? BatchNo { get; init; }
    public string? AssetName { get; init; }
    public string? Team { get; init; }
    public DateTime? AssignedAt { get; init; }
    public string? WorkOrderRef { get; init; }
    public string? LinkedIssueId { get; init; }

    /// <summary>Statuses the order may be moved to with PATCH /status (Overdue is derived and never offered).</summary>
    public IReadOnlyList<string> AllowedStatuses { get; init; } = [];

    public static JobOrderListItemResponse FromEntity(JobOrder o, DateTime now) => new(
        o.Id,
        o.JobOrderNo,
        o.JobName,
        o.TemplateId,
        o.TemplateCode,
        o.TemplateName,
        o.Category,
        o.OperationType,
        JobOrderText.AssetsOf(o),
        o.LocationId,
        o.LocationName ?? o.LocationId,
        o.Priority,
        o.PlannedStartDate,
        o.PlannedEndDate,
        o.ProgressPercentage,
        JobOrderText.StatusOf(o),
        JobOrderText.IsOverdue(o, now),
        o.AssignedTo,
        o.CreatedAt,
        o.UpdatedAt)
    {
        LifecycleStatus = A360.Wip.Api.Operations.JobExecutionService.LifecycleOf(o),
        ScheduleHealth = A360.Wip.Api.Operations.JobExecutionService.HealthOf(o, now),
        CurrentStage = o.CurrentStageName,
        ProcessCode = o.ProcessCode,
        PlannedQuantity = o.PlannedQuantity,
        GoodQuantity = o.GoodQuantity,
        ExternalOrderNo = o.ExternalOrderNo,
        BatchNo = o.BatchNo,
        AssetName = o.AssetName,
        Team = o.Team,
        AssignedAt = o.AssignedAt,
        WorkOrderRef = o.WorkOrderRef,
        LinkedIssueId = o.LinkedIssueId,
        AllowedStatuses = JobOrderStatuses.AllowedFrom(JobOrderText.StatusOf(o))
    };
}

public sealed record JobOrderPageResponse(IReadOnlyList<JobOrderListItemResponse> Items, long TotalCount, int Page, int PageSize);

public sealed record JobOrderTaskResponse(
    int Sequence,
    string? TaskMasterId,
    string TaskName,
    string? Description,
    int? EstimatedDurationMinutes,
    bool IsMandatory,
    bool IsAdHoc,
    bool IsCompleted,
    DateTime? CompletedAt,
    string? CompletedBy,
    IReadOnlyList<JobTemplateChecklistItemDto> Checklist);

public sealed record JobOrderStatusEntryResponse(string Status, string? ChangedBy, DateTime ChangedAt, string? Notes);

/// <summary>A whole order, for the view and edit screens.</summary>
public sealed record JobOrderResponse(
    string Id,
    string JobOrderNo,
    string JobName,
    string? Description,
    string? TemplateId,
    string? TemplateCode,
    string? TemplateName,
    string? TemplateVersion,
    string? Category,
    string? OperationType,
    string? WorkType,
    string EstimatedDuration,
    string SlaTarget,
    IReadOnlyList<string> LinkedAssets,
    string? AssetType,
    string? LocationId,
    string? Location,
    string Priority,
    DateTime? PlannedStart,
    DateTime? DueDate,
    DateTime? ActualStart,
    DateTime? ActualEnd,
    string? AssignedTo,
    string? SupervisorId,
    double ProgressPercentage,
    string Status,
    bool IsOverdue,
    string? Remarks,
    bool AllowAdHocTasks,
    IReadOnlyList<JobOrderTaskResponse> Tasks,
    IReadOnlyList<JobTemplateResourceDto> Resources,
    IReadOnlyList<JobTemplateMaterialDto> Materials,
    IReadOnlyList<JobTemplatePermitDto> Permits,
    IReadOnlyList<JobOrderStatusEntryResponse> StatusHistory,
    string? ClientId,
    string? TenantId,
    string? CreatedBy,
    DateTime? CreatedAt,
    string? UpdatedBy,
    DateTime? UpdatedAt,
    string? ProjectId = null)
{
    public JobOrderExecutionView? Execution { get; init; }

    // ---- Overview panel ----
    public string? WorkOrderRef { get; init; }
    public string? LinkedIssueId { get; init; }
    public string? Team { get; init; }
    public string? SupportingTeam { get; init; }
    public IReadOnlyList<string> Tools { get; init; } = [];
    public string? AssetName { get; init; }
    public DateTime? AssignedAt { get; init; }

    /// <summary>Hours since the actual start (to the actual end once finished); null before the start.</summary>
    public double? ElapsedHours { get; init; }

    /// <summary>Open + closed issues raised against the order (set by GET /{id}).</summary>
    public long? IssueCount { get; init; }

    /// <summary>Statuses the order may be moved to with PATCH /status (Overdue is derived and never offered).</summary>
    public IReadOnlyList<string> AllowedStatuses { get; init; } = [];

    public static JobOrderResponse FromEntity(JobOrder o, DateTime now) => new(
        o.Id,
        o.JobOrderNo,
        o.JobName,
        o.Description,
        o.TemplateId,
        o.TemplateCode,
        o.TemplateName,
        o.TemplateVersion,
        o.Category,
        o.OperationType,
        o.WorkType,
        JobDuration.Format(o.EstimatedDurationMinutes),
        JobDuration.Format(o.SlaTargetMinutes),
        JobOrderText.AssetsOf(o),
        o.AssetCategory,
        o.LocationId,
        o.LocationName ?? o.LocationId,
        o.Priority,
        o.PlannedStartDate,
        o.PlannedEndDate,
        o.ActualStartDate,
        o.ActualEndDate,
        o.AssignedTo,
        o.SupervisorId,
        o.ProgressPercentage,
        JobOrderText.StatusOf(o),
        JobOrderText.IsOverdue(o, now),
        o.Remarks,
        o.AllowAdHocTasks,
        o.Tasks.Select(t => new JobOrderTaskResponse(
            t.Sequence,
            t.TaskMasterId,
            t.TaskName,
            t.Description,
            t.EstimatedDurationMinutes,
            t.IsMandatory,
            t.IsAdHoc,
            t.IsCompleted,
            t.CompletedAt,
            t.CompletedBy,
            t.Checklist.Select(c => new JobTemplateChecklistItemDto(c.Sequence, c.Item, c.ResponseType, c.IsMandatory)).ToList())).ToList(),
        o.Resources.Select(r => new JobTemplateResourceDto(r.ResourceMasterId, r.ResourceName, r.ResourceType, r.Quantity, r.EstimatedHours)).ToList(),
        o.Materials.Select(m => new JobTemplateMaterialDto(m.MaterialId, m.MaterialCode, m.MaterialName, m.Quantity, m.Unit, m.UnitCost)).ToList(),
        o.Permits.Select(p => new JobTemplatePermitDto(p.PermitMasterId, p.PermitName, p.IsMandatory)).ToList(),
        o.StatusHistory.Select(s => new JobOrderStatusEntryResponse(s.Status, s.ChangedBy, s.ChangedAt, s.Notes)).ToList(),
        o.ClientId,
        o.TenantId,
        o.CreatedBy,
        o.CreatedAt,
        o.UpdatedBy,
        o.UpdatedAt,
        o.ProjectId)
    {
        Execution = JobOrderExecutionView.From(o, now),
        WorkOrderRef = o.WorkOrderRef,
        LinkedIssueId = o.LinkedIssueId,
        Team = o.Team,
        SupportingTeam = o.SupportingTeam,
        Tools = o.Tools,
        AssetName = o.AssetName,
        AssignedAt = o.AssignedAt,
        ElapsedHours = JobOrderText.ElapsedHours(o, now),
        AllowedStatuses = JobOrderStatuses.AllowedFrom(JobOrderText.StatusOf(o))
    };
}

/// <summary>Lifecycle, routing, product and quantity fields of an order (WIP execution).</summary>
public sealed record JobOrderExecutionView(
    string LifecycleStatus,
    IReadOnlyList<string> NextStatuses,
    string ScheduleHealth,
    string? ResumeToStatus,
    string? ProcessMasterId,
    string? ProcessCode,
    string? ProcessVersionId,
    int? ProcessVersion,
    string ProgressMethod,
    bool ProgressOverride,
    string? ProgressOverrideReason,
    int? CurrentStageNo,
    string? CurrentStage,
    string? WorkCenterId,
    string? StationId,
    string? ProductionLine,
    string? Plant,
    string? ExternalOrderNo,
    string? ExternalSystem,
    string? ParentJobId,
    string? ProductCode,
    string? ProductName,
    string? BatchNo,
    double? PlannedQuantity,
    string? Uom,
    double GoodQuantity,
    double RejectQuantity,
    double ReworkQuantity,
    double ScrapQuantity,
    string? ExecutionMode,
    DateTime? EstimatedCompletion,
    DateTime? ReleasedAt,
    string? ReleasedBy,
    DateTime? ApprovedAt,
    string? ApprovedBy,
    DateTime? ClosedAt,
    string? CancellationReason)
{
    public static JobOrderExecutionView From(JobOrder o, DateTime now)
    {
        var lifecycle = A360.Wip.Api.Operations.JobExecutionService.LifecycleOf(o);

        return new(
            lifecycle,
            JobLifecycle.NextStates(lifecycle, o.ResumeToStatus),
            A360.Wip.Api.Operations.JobExecutionService.HealthOf(o, now),
            o.ResumeToStatus,
            o.ProcessMasterId,
            o.ProcessCode,
            o.ProcessVersionId,
            o.ProcessVersion,
            ProgressMethods.Normalize(o.ProgressMethod) ?? ProgressMethods.Tasks,
            o.ProgressOverride,
            o.ProgressOverrideReason,
            o.CurrentStageNo,
            o.CurrentStageName,
            o.WorkCenterId,
            o.StationId,
            o.ProductionLine,
            o.Plant,
            o.ExternalOrderNo,
            o.ExternalSystem,
            o.ParentJobId,
            o.ProductCode,
            o.ProductName,
            o.BatchNo,
            o.PlannedQuantity,
            o.Uom,
            o.GoodQuantity,
            o.RejectQuantity,
            o.ReworkQuantity,
            o.ScrapQuantity,
            o.ExecutionMode,
            o.EstimatedCompletion,
            o.ReleasedAt,
            o.ReleasedBy,
            o.ApprovedAt,
            o.ApprovedBy,
            o.ClosedAt,
            o.CancellationReason);
    }
}

public static class JobOrderText
{
    public static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>LinkedAsset (comma separated allowed) and LinkedAssets, trimmed and de-duplicated, in order.</summary>
    public static List<string> Assets(string? linkedAsset, IEnumerable<string>? linkedAssets) =>
        (linkedAsset ?? string.Empty).Split(',')
            .Concat(linkedAssets ?? [])
            .Where(a => !string.IsNullOrWhiteSpace(a))
            .Select(a => a.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    public static List<string> List(IEnumerable<string>? values) =>
        (values ?? [])
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .Select(v => v.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>Stamps AssignedAt the first time the order gets an assignee.</summary>
    public static void StampAssigned(JobOrder order, DateTime now)
    {
        if (order.AssignedAt is null && !string.IsNullOrWhiteSpace(order.AssignedTo))
        {
            order.AssignedAt = now;
        }
    }

    public static double? ElapsedHours(JobOrder order, DateTime now) =>
        order.ActualStartDate is { } start
            ? Math.Round(Math.Max(0, ((order.ActualEndDate ?? now) - start).TotalHours), 2)
            : null;

    public static IReadOnlyList<string> AssetsOf(JobOrder order) =>
        order.LinkedAssets.Count > 0 ? order.LinkedAssets
        : string.IsNullOrWhiteSpace(order.AssetId) ? [] : [order.AssetId];

    /// <summary>The order's status in canonical spelling; statuses from older records that are not one of them read as Not Started.</summary>
    public static string StatusOf(JobOrder order) => JobOrderStatuses.Normalize(order.Status) ?? JobOrderStatuses.NotStarted;

    public static bool IsOverdue(JobOrder order, DateTime now) =>
        order.PlannedEndDate is { } due && due < now && !JobOrderStatuses.Closed.Contains(StatusOf(order));
}
