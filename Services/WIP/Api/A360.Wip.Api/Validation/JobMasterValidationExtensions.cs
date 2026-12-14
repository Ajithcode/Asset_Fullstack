using A360.Wip.Api.Contracts;
using A360.Wip.Domain.Entities;

namespace A360.Wip.Api.Validation;

public static class JobMasterValidationExtensions
{
    public const int MaxDescriptionLength = 500;

    /// <summary>
    /// Validates a template about to be saved with the given status. A Draft needs only a code and a name
    /// (Save as Draft keeps half-filled forms); Active and Inactive need every mandatory (*) field of the form.
    /// </summary>
    public static Dictionary<string, string[]> Validate(this SaveJobMasterRequest request, string status)
    {
        var errors = new Dictionary<string, string[]>();
        var complete = status != JobTemplateStatuses.Draft;

        if (string.IsNullOrWhiteSpace(request.TemplateName))
        {
            errors["TemplateName"] = ["Template Name is required."];
        }
        else if (request.TemplateName.Trim().Length > 150)
        {
            errors["TemplateName"] = ["Template Name must be 150 characters or fewer."];
        }

        if (request.TemplateCode is { Length: > 50 })
        {
            errors["TemplateCode"] = ["Template Code must be 50 characters or fewer."];
        }

        if (complete)
        {
            Require(errors, "Category", request.Category, "Category");
            Require(errors, "OperationType", request.OperationType, "Operation Type");

            if (string.IsNullOrWhiteSpace(request.LinkedAssetType) && string.IsNullOrWhiteSpace(request.LinkedAssetTypeId))
            {
                errors["LinkedAssetType"] = ["Linked Asset Type is required."];
            }
        }

        if (!string.IsNullOrWhiteSpace(request.JobType) && JobTemplateJobTypes.Normalize(request.JobType) is null)
        {
            errors["JobType"] = [$"Job Type must be one of: {string.Join(", ", JobTemplateJobTypes.All)}."];
        }

        if (!string.IsNullOrWhiteSpace(request.Priority) && JobTemplatePriorities.Normalize(request.Priority) is null)
        {
            errors["Priority"] = [$"Priority must be one of: {string.Join(", ", JobTemplatePriorities.All)}."];
        }

        if (request.Description is { Length: > MaxDescriptionLength })
        {
            errors["Description"] = [$"Description must be {MaxDescriptionLength} characters or fewer."];
        }

        ValidateDuration(errors, "EstimatedDuration", "Est. Duration", request.EstimatedDuration, complete);
        ValidateDuration(errors, "SlaTarget", "SLA Target", request.SlaTarget, complete);

        if (request.EffectiveFrom is { } from && request.EffectiveTo is { } to && to.Date < from.Date)
        {
            errors["EffectiveTo"] = ["Effective To cannot be before Effective From."];
        }

        ValidateItems(errors, "Tasks", request.Tasks, task => task.TaskName, "Task name");

        if (request.Tasks is not null)
        {
            for (var i = 0; i < request.Tasks.Count; i++)
            {
                if (request.Tasks[i].EstimatedDurationMinutes is < 0)
                {
                    errors[$"Tasks[{i}].EstimatedDurationMinutes"] = ["Task duration cannot be negative."];
                }

                ValidateItems(errors, $"Tasks[{i}].Checklist", request.Tasks[i].Checklist, item => item.Item, "Checklist item");
            }
        }

        ValidateItems(errors, "Resources", request.Resources, resource => resource.ResourceName, "Resource name");

        if (request.Resources?.Any(resource => resource.Quantity is <= 0) == true)
        {
            errors["Resources.Quantity"] = ["Resource quantity must be greater than 0."];
        }

        ValidateItems(errors, "Materials", request.Materials, material => material.MaterialName, "Material name");

        if (request.Materials?.Any(material => material.Quantity is < 0 || material.UnitCost is < 0) == true)
        {
            errors["Materials.Quantity"] = ["Material quantity and unit cost cannot be negative."];
        }

        ValidateItems(errors, "Kpis", request.Kpis, kpi => kpi.KpiName, "KPI name");
        ValidateItems(errors, "Permits", request.Permits, permit => permit.PermitName, "Permit name");
        ValidateItems(errors, "Instructions", request.Instructions, instruction => instruction.Content, "Instruction content");

        if (request.Attachments?.Any(a => string.IsNullOrWhiteSpace(a.FileName) || string.IsNullOrWhiteSpace(a.FileUrl)) == true)
        {
            errors["Attachments"] = ["Every attachment needs a file name and a file URL."];
        }

        if (complete && request.RequiresApproval == true && (request.Approvers is null || request.Approvers.Count == 0))
        {
            errors["Approvers"] = ["Add at least one approver when approval is required."];
        }

        if (request.Approvers?.Any(a => string.IsNullOrWhiteSpace(a.ApproverId) && string.IsNullOrWhiteSpace(a.Role)) == true)
        {
            errors["Approvers"] = ["Every approver needs a user or a role."];
        }

        return errors;
    }

    private static void Require(Dictionary<string, string[]> errors, string key, string? value, string label)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            errors[key] = [$"{label} is required."];
        }
    }

    private static void ValidateDuration(
        Dictionary<string, string[]> errors,
        string key,
        string label,
        string? value,
        bool required)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            if (required)
            {
                errors[key] = [$"{label} is required."];
            }

            return;
        }

        if (!JobDuration.TryParse(value, out var minutes))
        {
            errors[key] = [$"{label} must be in HH:mm format, e.g. 04:30."];
        }
        else if (required && minutes <= 0)
        {
            errors[key] = [$"{label} must be greater than 00:00."];
        }
    }

    private static void ValidateItems<T>(
        Dictionary<string, string[]> errors,
        string key,
        IReadOnlyList<T>? items,
        Func<T, string?> name,
        string label)
    {
        if (items is not null && items.Any(item => item is null || string.IsNullOrWhiteSpace(name(item))))
        {
            errors[key] = [$"{label} is required for every row."];
        }
    }
}
