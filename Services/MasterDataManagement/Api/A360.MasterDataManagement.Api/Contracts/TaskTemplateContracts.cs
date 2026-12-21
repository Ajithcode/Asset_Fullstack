using TaskTemplateEntity = A360.MasterDataManagement.Domain.Entities.TaskTemplate;

namespace A360.MasterDataManagement.Api.Contracts;

/// <summary>EstimatedDuration is in hours (e.g. 1.5). On update, Tasks left out (null) are kept; send [] to clear.</summary>
public sealed record CreateTaskTemplateRequest(
    string? TemplateName,
    string? Code,
    MasterDataReferenceDto? MaintenanceType,
    double? EstimatedDuration,
    string? Description,
    List<TaskTemplateTaskDto>? Tasks,
    string? Status,
    string? CreatedBy,
    string? ClientId,
    string? TenantId)
{
    public TaskTemplateEntity ToEntity()
    {
        return new TaskTemplateEntity
        {
            TemplateName = TemplateName!.Trim(),
            Code = Code!.Trim(),
            MaintenanceType = AssetMasterText.ReferenceOrNull(MaintenanceType),
            EstimatedDuration = EstimatedDuration,
            Description = AssetMasterText.TrimOrNull(Description),
            Tasks = TaskTemplateTaskDto.ToEntities(Tasks),

            CreatedBy = CreatedBy,
            ClientId = ClientId,
            TenantId = TenantId,
            Status = string.IsNullOrWhiteSpace(Status) ? MasterDataStatuses.Active : PeopleContractText.ActiveInactive(Status),

            CreatedAt = DateTime.UtcNow,
            IsDeleted = false
        };
    }
}

public sealed record UpdateTaskTemplateRequest(
    string? TemplateName,
    string? Code,
    MasterDataReferenceDto? MaintenanceType,
    double? EstimatedDuration,
    string? Description,
    List<TaskTemplateTaskDto>? Tasks,
    string? Status,
    string? UpdatedBy)
{
    public void ApplyTo(TaskTemplateEntity taskTemplate)
    {
        taskTemplate.TemplateName = TemplateName!.Trim();
        taskTemplate.Code = Code!.Trim();
        taskTemplate.MaintenanceType = AssetMasterText.ReferenceOrNull(MaintenanceType);
        taskTemplate.EstimatedDuration = EstimatedDuration;
        taskTemplate.Description = AssetMasterText.TrimOrNull(Description);

        if (Tasks is not null)
        {
            taskTemplate.Tasks = TaskTemplateTaskDto.ToEntities(Tasks, taskTemplate.Tasks);
        }

        taskTemplate.UpdatedBy = UpdatedBy;
        taskTemplate.UpdatedAt = DateTime.UtcNow;

        if (!string.IsNullOrWhiteSpace(Status))
        {
            taskTemplate.Status = PeopleContractText.ActiveInactive(Status);
        }
    }
}

public sealed record UpdateTaskTemplateStatusRequest(
    string? Status,
    string? UpdatedBy);

/// <summary>TaskCount is the list's Tasks column; TotalTaskMinutes adds up the tasks' estimates.</summary>
public sealed record TaskTemplateResponse(
    string Id,
    string TemplateName,
    string Code,
    MasterDataReferenceDto? MaintenanceType,
    double? EstimatedDuration,
    string? Description,
    IReadOnlyList<TaskTemplateTaskDto> Tasks,
    int TaskCount,
    int MandatoryTaskCount,
    int TotalTaskMinutes,
    string? CreatedBy,
    DateTime? CreatedAt,
    string? UpdatedBy,
    DateTime? UpdatedAt,
    string? ClientId,
    string? TenantId,
    string? Status,
    bool IsDeleted)
{
    public static TaskTemplateResponse FromEntity(TaskTemplateEntity taskTemplate)
    {
        var tasks = TaskTemplateTaskDto.FromEntities(taskTemplate.Tasks);

        return new TaskTemplateResponse(
            taskTemplate.Id ?? string.Empty,
            taskTemplate.TemplateName ?? string.Empty,
            taskTemplate.Code ?? string.Empty,
            AssetMasterText.ReferenceDtoOrNull(taskTemplate.MaintenanceType),
            taskTemplate.EstimatedDuration,
            taskTemplate.Description,
            tasks,
            tasks.Count,
            tasks.Count(task => task.IsMandatory != false),
            tasks.Sum(task => task.EstimatedMinutes ?? 0),
            taskTemplate.CreatedBy,
            taskTemplate.CreatedAt,
            taskTemplate.UpdatedBy,
            taskTemplate.UpdatedAt,
            taskTemplate.ClientId,
            taskTemplate.TenantId,
            taskTemplate.Status,
            taskTemplate.IsDeleted
        );
    }
}
