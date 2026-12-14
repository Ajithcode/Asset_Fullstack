using A360.Wip.Domain.Entities;
using TaskMasterEntity = A360.Wip.Domain.Entities.TaskMaster;

namespace A360.Wip.Api.Contracts;

// ---------------------------------------------------------------------------------------------
// Task Master (task library). Est. Time is sent as EstimatedHours (the dialog's number, e.g. 0.5)
// or EstimatedTime ("HH:mm"); it is stored as minutes and returned in both forms.
// ---------------------------------------------------------------------------------------------

/// <summary>Body of create and update. On create a blank TaskCode gets the next TSK-NNN.</summary>
public sealed record SaveTaskMasterRequest(
    string? TaskCode,
    string? TaskName,
    string? Category,
    string? TaskType,
    string? LinkedAssetTypeId,
    string? LinkedAssetType,
    string? Criticality,
    double? EstimatedHours,
    string? EstimatedTime,
    string? SkillRole,
    string? Description,
    string? Status,
    string? ChecklistMasterId,
    List<JobTemplateChecklistItemDto>? Checklist,
    string? ClientId,
    string? TenantId,
    string? UserName)
{
    /// <summary>Minutes from EstimatedTime when given, else from EstimatedHours; null when neither parses.</summary>
    public int? EstimatedMinutes()
    {
        if (!string.IsNullOrWhiteSpace(EstimatedTime))
        {
            return JobDuration.TryParse(EstimatedTime, out var minutes) ? minutes : null;
        }

        return EstimatedHours is { } hours and >= 0 ? (int)Math.Round(hours * 60) : EstimatedHours is null ? 0 : null;
    }

    public void ApplyTo(TaskMasterEntity task)
    {
        task.TaskName = TaskName!.Trim();
        task.Category = Clean(Category) ?? "Maintenance";
        task.TaskType = Clean(TaskType) ?? "Regular";
        task.LinkedAssetTypeId = Clean(LinkedAssetTypeId);
        task.LinkedAssetType = Clean(LinkedAssetType) ?? TaskMasterDefaults.AnyAsset;
        task.Criticality = TaskMasterDefaults.NormalizeCriticality(Criticality) ?? "Medium";
        task.CriticalityRank = TaskMasterDefaults.RankOf(task.Criticality);
        task.EstimatedMinutes = EstimatedMinutes() ?? 0;
        task.SkillRole = Clean(SkillRole);
        task.Description = Clean(Description);
        task.ChecklistMasterId = Clean(ChecklistMasterId);
        task.Checklist = (Checklist ?? [])
            .Select((item, index) => new JobTemplateChecklistItem
            {
                Sequence = item.Sequence ?? index + 1,
                Item = item.Item!.Trim(),
                ResponseType = Clean(item.ResponseType),
                IsMandatory = item.IsMandatory ?? false
            })
            .OrderBy(item => item.Sequence)
            .ToList();
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

public sealed record UpdateTaskMasterStatusRequest(string? Status, string? UserName);

public sealed record DuplicateTaskMasterRequest(string? TaskCode, string? TaskName, string? UserName);

public sealed record BulkDeleteTaskMastersRequest(List<string>? Ids, string? UserName);

public sealed record TaskMasterResponse(
    string Id,
    string TaskCode,
    string TaskName,
    string Category,
    string TaskType,
    string? LinkedAssetTypeId,
    string LinkedAssetType,
    string Criticality,
    string EstimatedTime,
    double EstimatedHours,
    int EstimatedMinutes,
    string? SkillRole,
    string? Description,
    string? Status,
    string? ChecklistMasterId,
    IReadOnlyList<JobTemplateChecklistItemDto> Checklist,
    string? ClientId,
    string? TenantId,
    string? CreatedBy,
    DateTime? CreatedAt,
    string? UpdatedBy,
    DateTime? UpdatedAt)
{
    public static TaskMasterResponse FromEntity(TaskMasterEntity t) => new(
        t.Id,
        t.TaskCode,
        t.TaskName,
        t.Category,
        t.TaskType,
        t.LinkedAssetTypeId,
        t.LinkedAssetType,
        t.Criticality,
        JobDuration.Format(t.EstimatedMinutes),
        JobDuration.Hours(t.EstimatedMinutes),
        t.EstimatedMinutes,
        t.SkillRole,
        t.Description,
        t.Status,
        t.ChecklistMasterId,
        t.Checklist.Select(c => new JobTemplateChecklistItemDto(c.Sequence, c.Item, c.ResponseType, c.IsMandatory)).ToList(),
        t.ClientId,
        t.TenantId,
        t.CreatedBy,
        t.CreatedAt,
        t.UpdatedBy,
        t.UpdatedAt);
}

public sealed record TaskMasterPageResponse(IReadOnlyList<TaskMasterResponse> Items, long TotalCount, int Page, int PageSize);
