using A360.MasterDataManagement.Api.Contracts;

namespace A360.MasterDataManagement.Api.Validation;

public static class TaskTemplateValidationExtensions
{
    public static Dictionary<string, string[]> Validate(
        this CreateTaskTemplateRequest request)
    {
        return ValidateFields(request.TemplateName, request.Code, request.MaintenanceType, request.EstimatedDuration, request.Description, request.Status, request.Tasks);
    }

    public static Dictionary<string, string[]> Validate(
        this UpdateTaskTemplateRequest request)
    {
        return ValidateFields(request.TemplateName, request.Code, request.MaintenanceType, request.EstimatedDuration, request.Description, request.Status, request.Tasks);
    }

    public static Dictionary<string, string[]> Validate(
        this UpdateTaskTemplateStatusRequest request)
    {
        var errors = new Dictionary<string, string[]>();
        AssetMasterSectionValidation.Status(errors, request.Status, required: true);
        return errors;
    }

    private static Dictionary<string, string[]> ValidateFields(
        string? name,
        string? code,
        MasterDataReferenceDto? maintenanceType,
        double? estimatedDuration,
        string? description,
        string? status,
        List<TaskTemplateTaskDto>? tasks)
    {
        var errors = new Dictionary<string, string[]>();

        AssetMasterSectionValidation.Required(errors, "TemplateName", name, "Template name", AssetMasterSectionValidation.NameMaxLength);
        AssetMasterSectionValidation.Required(errors, "Code", code, "Code", AssetMasterSectionValidation.CodeMaxLength);
        AssetMasterSectionValidation.Reference(errors, "MaintenanceType", maintenanceType, "Maintenance type", required: true);
        AssetMasterSectionValidation.Range(errors, "EstimatedDuration", estimatedDuration, 0, 1000, "Estimated duration (hours)");
        AssetMasterSectionValidation.Description(errors, description);
        AssetMasterSectionValidation.Status(errors, status);

        // Tasks
        if (tasks is not null)
        {
            if (tasks.Count > MaintenanceValidation.MaxSteps)
            {
                errors["Tasks"] = [$"A template can have at most {MaintenanceValidation.MaxSteps} tasks"];
            }

            for (var i = 0; i < tasks.Count && i < MaintenanceValidation.MaxSteps; i++)
            {
                var task = tasks[i];
                var prefix = $"Tasks[{i}]";

                if (task is null || string.IsNullOrWhiteSpace(task.Name))
                {
                    errors[$"{prefix}.Name"] = ["Every task needs a name"];
                    continue;
                }

                PeopleValidation.MaxLength(errors, $"{prefix}.Name", task.Name, "Task name", 200);
                PeopleValidation.MaxLength(errors, $"{prefix}.Description", task.Description, "Description", 1000);
                PeopleValidation.MaxLength(errors, $"{prefix}.SafetyNote", task.SafetyNote, "Safety note", 1000);
                AssetMasterSectionValidation.Reference(errors, $"{prefix}.RequiredSkill", task.RequiredSkill, "Skill", required: false);
                AssetMasterSectionValidation.Reference(errors, $"{prefix}.Checklist", task.Checklist, "Checklist", required: false);

                if (task.EstimatedMinutes is < 0 or > 10080)
                {
                    errors[$"{prefix}.EstimatedMinutes"] = ["Estimated minutes must be between 0 and 10080 (one week)"];
                }
            }
        }

        return errors;
    }
}
