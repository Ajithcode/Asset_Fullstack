using A360.Wip.Domain.Entities;
using ProcessStageEntity = A360.Wip.Domain.Entities.ProcessStage;

namespace A360.Wip.Api.Contracts;

// ---------------------------------------------------------------------------------------------
// Process Stage / Routing. Planned Duration is sent as "HH:mm" (e.g. "01:00") or plain hours ("1.5");
// SLA Target likewise. Both are stored as minutes and returned in both forms.
// The Add Stage dialog sends only the first fields; the stage page's Save sends every tab.
// ---------------------------------------------------------------------------------------------

public sealed record StageConditionDto(string? Text, bool? IsMandatory);

public sealed record StageRoutingRuleDto(
    int? Sequence,
    string? Label,
    string? Field,
    string? Operator,
    string? Value,
    string? NextStageId,
    bool? IsDefault,
    string? NextStageNo = null,
    string? NextStageName = null);

public sealed record StageApproverDto(int? Level, string? Role, string? UserId, string? UserName);

public sealed record StageTaskDto(int? Sequence, string? TaskMasterId, string? TaskCode, string? TaskName, int? EstimatedMinutes, bool? IsMandatory);

public sealed record StageNotificationDto(string? Event, List<string>? Recipients, List<string>? Channels, bool? IsEnabled);

public sealed record StageEscalationDto(int? Level, int? AfterMinutes, string? EscalateTo);

public sealed record StageHistoryDto(string Action, string? Notes, string? ChangedBy, DateTime ChangedAt);

/// <summary>
/// Body of create and update. On create a blank StageNo gets the next STG-NN of the process and a blank
/// Sequence goes last. On update, any field left null keeps its current value ("" or [] clears it);
/// routing changes only when RoutingType is sent.
/// </summary>
public sealed record SaveProcessStageRequest(
    string? ProcessMasterId,
    string? StageNo,
    string? StageName,
    string? StageType,
    int? Sequence,
    string? PlannedDuration,
    string? OwnerRole,
    string? Description,
    List<string>? Tags,
    string? EntryCriteria,
    List<StageConditionDto>? EntryConditions,
    string? ExitCriteria,
    List<StageConditionDto>? ExitConditions,
    string? RoutingType,
    string? NextStageId,
    List<StageRoutingRuleDto>? RoutingRules,
    string? ApprovalFlowId,
    string? ApprovalFlowName,
    bool? RequiresApproval,
    List<StageApproverDto>? Approvers,
    List<StageTaskDto>? Tasks,
    string? ChecklistMasterId,
    List<JobTemplateChecklistItemDto>? Checklist,
    List<StageNotificationDto>? Notifications,
    string? SlaTarget,
    List<StageEscalationDto>? Escalations,
    string? Status,
    string? ClientId,
    string? TenantId,
    string? UserName)
{
    /// <summary>Minutes of a "HH:mm" or hours text; 0 when blank, null when it does not parse.</summary>
    public static int? MinutesOf(string? text) =>
        string.IsNullOrWhiteSpace(text) ? 0 : JobDuration.TryParse(text, out var minutes) ? minutes : null;

    /// <summary>Copies the fields that do not need other stages. Routing is resolved by the endpoint.</summary>
    public void ApplyTo(ProcessStageEntity stage)
    {
        stage.StageName = StageName!.Trim();
        // A field left out (null) keeps its value; send "" to clear it.
        stage.StageType = Clean(StageType) ?? stage.StageType;
        if (PlannedDuration is not null) stage.PlannedDurationMinutes = MinutesOf(PlannedDuration) ?? 0;
        if (OwnerRole is not null) stage.OwnerRole = Clean(OwnerRole);
        if (Description is not null) stage.Description = Clean(Description);
        if (EntryCriteria is not null) stage.EntryCriteria = Clean(EntryCriteria);
        if (ExitCriteria is not null) stage.ExitCriteria = Clean(ExitCriteria);

        if (Tags is not null)
        {
            stage.Tags = Tags.Select(Clean).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        if (EntryConditions is not null) stage.EntryConditions = Conditions(EntryConditions);
        if (ExitConditions is not null) stage.ExitConditions = Conditions(ExitConditions);

        // The grid's one-line criteria default to the first condition.
        stage.EntryCriteria ??= stage.EntryConditions.FirstOrDefault()?.Text;
        stage.ExitCriteria ??= stage.ExitConditions.FirstOrDefault()?.Text;

        if (RequiresApproval is not null) stage.RequiresApproval = RequiresApproval.Value;
        if (ApprovalFlowId is not null) stage.ApprovalFlowId = Clean(ApprovalFlowId);
        if (ApprovalFlowName is not null) stage.ApprovalFlowName = Clean(ApprovalFlowName);

        if (Approvers is not null)
        {
            stage.Approvers = Approvers
                .Select((a, i) => new StageApprover { Level = a.Level ?? i + 1, Role = Clean(a.Role), UserId = Clean(a.UserId), UserName = Clean(a.UserName) })
                .OrderBy(a => a.Level)
                .ToList();
        }

        if (Tasks is not null)
        {
            stage.Tasks = Tasks
                .Select((t, i) => new StageTask
                {
                    Sequence = t.Sequence ?? i + 1,
                    TaskMasterId = Clean(t.TaskMasterId),
                    TaskCode = Clean(t.TaskCode),
                    TaskName = t.TaskName!.Trim(),
                    EstimatedMinutes = Math.Max(0, t.EstimatedMinutes ?? 0),
                    IsMandatory = t.IsMandatory ?? true
                })
                .OrderBy(t => t.Sequence)
                .ToList();
        }

        if (ChecklistMasterId is not null) stage.ChecklistMasterId = Clean(ChecklistMasterId);

        if (Checklist is not null)
        {
            stage.Checklist = Checklist
                .Select((item, i) => new JobTemplateChecklistItem
                {
                    Sequence = item.Sequence ?? i + 1,
                    Item = item.Item!.Trim(),
                    ResponseType = Clean(item.ResponseType),
                    IsMandatory = item.IsMandatory ?? false
                })
                .OrderBy(item => item.Sequence)
                .ToList();
        }

        if (Notifications is not null)
        {
            stage.Notifications = Notifications
                .Select(n => new StageNotification
                {
                    Event = n.Event!.Trim(),
                    Recipients = (n.Recipients ?? []).Select(Clean).OfType<string>().Distinct().ToList(),
                    Channels = (n.Channels ?? []).Select(Clean).OfType<string>().Distinct().ToList(),
                    IsEnabled = n.IsEnabled ?? true
                })
                .ToList();
        }

        if (SlaTarget is not null) stage.SlaTargetMinutes = MinutesOf(SlaTarget) ?? 0;

        if (Escalations is not null)
        {
            stage.Escalations = Escalations
                .Select((e, i) => new StageEscalation { Level = e.Level ?? i + 1, AfterMinutes = e.AfterMinutes ?? 0, EscalateTo = e.EscalateTo!.Trim() })
                .OrderBy(e => e.Level)
                .ToList();
        }
    }

    private static List<StageCondition> Conditions(IEnumerable<StageConditionDto> items) =>
        items.Where(c => !string.IsNullOrWhiteSpace(c.Text))
            .Select(c => new StageCondition { Text = c.Text!.Trim(), IsMandatory = c.IsMandatory ?? true })
            .ToList();

    internal static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

public sealed record UpdateProcessStageStatusRequest(string? Status, string? UserName);

/// <summary>Clone Stage: a Draft copy at the end of the same process unless another process is given.</summary>
public sealed record DuplicateProcessStageRequest(string? ProcessMasterId, string? StageName, string? UserName);

public sealed record BulkDeleteProcessStagesRequest(List<string>? Ids, string? UserName);

/// <summary>A stage. NextStageLabel is the grid's Next Stage (Routing) text, e.g. "STG-04 (If Pass)" or "–".</summary>
public sealed record ProcessStageResponse(
    string Id,
    string ProcessMasterId,
    string? ProcessCode,
    string? ProcessName,
    string StageNo,
    string StageName,
    string StageType,
    int Sequence,
    string PlannedDuration,
    int PlannedDurationMinutes,
    double PlannedDurationHours,
    string? OwnerRole,
    string? Description,
    IReadOnlyList<string> Tags,
    string? EntryCriteria,
    IReadOnlyList<StageConditionDto> EntryConditions,
    string? ExitCriteria,
    IReadOnlyList<StageConditionDto> ExitConditions,
    string RoutingType,
    string? NextStageId,
    string? NextStageNo,
    string? NextStageName,
    string NextStageLabel,
    IReadOnlyList<StageRoutingRuleDto> RoutingRules,
    string? ApprovalFlowId,
    string? ApprovalFlowName,
    bool RequiresApproval,
    IReadOnlyList<StageApproverDto> Approvers,
    IReadOnlyList<StageTaskDto> Tasks,
    string? ChecklistMasterId,
    IReadOnlyList<JobTemplateChecklistItemDto> Checklist,
    IReadOnlyList<StageNotificationDto> Notifications,
    string SlaTarget,
    int SlaTargetMinutes,
    IReadOnlyList<StageEscalationDto> Escalations,
    string? Status,
    string? ClientId,
    string? TenantId,
    string? CreatedBy,
    DateTime? CreatedAt,
    string? UpdatedBy,
    DateTime? UpdatedAt)
{
    /// <summary>The screen's Routing Mode label: Automatic, Conditional, Approval Based or End.</summary>
    public string RoutingMode { get; init; } = StageRoutingTypes.End;

    public static ProcessStageResponse FromEntity(ProcessStageEntity s) => new(
        s.Id,
        s.ProcessMasterId,
        s.ProcessCode,
        s.ProcessName,
        s.StageNo,
        s.StageName,
        s.StageType,
        s.Sequence,
        JobDuration.Format(s.PlannedDurationMinutes),
        s.PlannedDurationMinutes,
        JobDuration.Hours(s.PlannedDurationMinutes),
        s.OwnerRole,
        s.Description,
        s.Tags,
        s.EntryCriteria,
        s.EntryConditions.Select(c => new StageConditionDto(c.Text, c.IsMandatory)).ToList(),
        s.ExitCriteria,
        s.ExitConditions.Select(c => new StageConditionDto(c.Text, c.IsMandatory)).ToList(),
        s.RoutingType,
        s.NextStageId,
        s.NextStageNo,
        s.NextStageName,
        NextLabel(s),
        s.RoutingRules.Select(r => new StageRoutingRuleDto(r.Sequence, r.Label, r.Field, r.Operator, r.Value, r.NextStageId, r.IsDefault, r.NextStageNo, r.NextStageName)).ToList(),
        s.ApprovalFlowId,
        s.ApprovalFlowName,
        s.RequiresApproval,
        s.Approvers.Select(a => new StageApproverDto(a.Level, a.Role, a.UserId, a.UserName)).ToList(),
        s.Tasks.Select(t => new StageTaskDto(t.Sequence, t.TaskMasterId, t.TaskCode, t.TaskName, t.EstimatedMinutes, t.IsMandatory)).ToList(),
        s.ChecklistMasterId,
        s.Checklist.Select(c => new JobTemplateChecklistItemDto(c.Sequence, c.Item, c.ResponseType, c.IsMandatory)).ToList(),
        s.Notifications.Select(n => new StageNotificationDto(n.Event, n.Recipients, n.Channels, n.IsEnabled)).ToList(),
        JobDuration.Format(s.SlaTargetMinutes),
        s.SlaTargetMinutes,
        s.Escalations.Select(e => new StageEscalationDto(e.Level, e.AfterMinutes, e.EscalateTo)).ToList(),
        s.Status,
        s.ClientId,
        s.TenantId,
        s.CreatedBy,
        s.CreatedAt,
        s.UpdatedBy,
        s.UpdatedAt)
    {
        RoutingMode = StageRoutingTypes.Label(s.RoutingType)
    };

    public static string NextLabel(ProcessStageEntity s)
    {
        switch (s.RoutingType)
        {
            case StageRoutingTypes.Auto when s.NextStageNo is not null:
                return $"{s.NextStageNo} (Auto)";

            case StageRoutingTypes.Approval when s.NextStageNo is not null:
                return $"{s.NextStageNo} (After Approval)";

            case StageRoutingTypes.Conditional:
                var rule = s.RoutingRules.FirstOrDefault(r => !r.IsDefault && r.NextStageNo is not null)
                    ?? s.RoutingRules.FirstOrDefault(r => r.NextStageNo is not null);
                return rule is null ? "–" : $"{rule.NextStageNo} ({rule.Label ?? "Conditional"})";

            default:
                return "–";
        }
    }
}

public sealed record ProcessStagePageResponse(IReadOnlyList<ProcessStageResponse> Items, long TotalCount, int Page, int PageSize);

/// <summary>The five cards of the page.</summary>
public sealed record ProcessStageSummaryResponse(long Processes, long Stages, long RoutingRules, long Active, long Inactive, long Draft);

/// <summary>The Process Flow &amp; Routing diagram: stages in sequence and the routes leaving each.</summary>
public sealed record ProcessFlowResponse(
    string ProcessMasterId,
    string ProcessCode,
    string ProcessName,
    IReadOnlyList<ProcessFlowNode> Stages);

public sealed record ProcessFlowNode(
    string Id,
    string StageNo,
    string StageName,
    string StageType,
    int Sequence,
    string? Status,
    string RoutingType,
    IReadOnlyList<ProcessFlowRoute> Routes);

public sealed record ProcessFlowRoute(string NextStageId, string? NextStageNo, string? Label);

public sealed record StageHistoryResponse(string StageId, string StageNo, IReadOnlyList<StageHistoryDto> History);
