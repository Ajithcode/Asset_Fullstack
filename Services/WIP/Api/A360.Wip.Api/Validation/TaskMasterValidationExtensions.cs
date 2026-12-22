using A360.Wip.Api.Contracts;
using A360.Wip.Domain.Entities;

namespace A360.Wip.Api.Validation;

public static class TaskMasterValidationExtensions
{
    /// <summary>Task Name is the dialog's only mandatory field; the rest are checked when sent.</summary>
    public static Dictionary<string, string[]> Validate(this SaveTaskMasterRequest request)
    {
        var errors = new Dictionary<string, string[]>();

        if (string.IsNullOrWhiteSpace(request.TaskName))
        {
            errors["TaskName"] = ["Task Name is required."];
        }
        else if (request.TaskName.Trim().Length > 150)
        {
            errors["TaskName"] = ["Task Name must be 150 characters or fewer."];
        }

        if (request.TaskCode is { Length: > 30 })
        {
            errors["TaskCode"] = ["Task Code must be 30 characters or fewer."];
        }

        if (!string.IsNullOrWhiteSpace(request.Criticality) && TaskMasterDefaults.NormalizeCriticality(request.Criticality) is null)
        {
            errors["Criticality"] = [$"Criticality must be one of: {string.Join(", ", TaskMasterDefaults.Criticalities)}."];
        }

        if (request.EstimatedMinutes() is null)
        {
            errors["EstimatedHours"] = ["Est. Time must be 0 or more hours (or HH:mm)."];
        }
        else if (request.EstimatedMinutes() > 1000 * 60)
        {
            errors["EstimatedHours"] = ["Est. Time must be 1000 hours or less."];
        }

        if (!string.IsNullOrWhiteSpace(request.Status) && JobTemplateStatuses.Normalize(request.Status) is null)
        {
            errors["Status"] = [$"Status must be one of: {string.Join(", ", JobTemplateStatuses.All)}."];
        }

        if (request.Description is { Length: > 1000 })
        {
            errors["Description"] = ["Description must be 1000 characters or fewer."];
        }

        if (!string.IsNullOrWhiteSpace(request.Frequency) && TaskMasterDefaults.NormalizeFrequency(request.Frequency) is null)
        {
            errors["Frequency"] = [$"Frequency must be one of: {string.Join(", ", TaskMasterDefaults.Frequencies)}."];
        }

        if (request.TeamSize is < 1 or > 100)
        {
            errors["TeamSize"] = ["Team Size must be between 1 and 100."];
        }

        if (request.SlaTargetMinutes() is { } sla && (sla < 0 || sla > 1000 * 60))
        {
            errors["SlaTarget"] = ["SLA Target must be HH:mm (or 0 to 1000 hours)."];
        }

        if (request.Ppe?.FirstOrDefault(p => !string.IsNullOrWhiteSpace(p) && TaskMasterDefaults.NormalizePpe(p) is null) is { } ppe)
        {
            errors["Ppe"] = [$"Unknown PPE '{ppe}'. Use: {string.Join(", ", TaskMasterDefaults.PpeOptions)}."];
        }

        if (request.Escalations?.Any(e => e is null || e.AfterMinutes is < 0 || e.Level is < 1) == true)
        {
            errors["Escalations"] = ["Every escalation needs a level of 1 or more and minutes of 0 or more."];
        }

        if (request.Instructions is { Count: > 100 } || request.Instructions?.Any(i => i is { Length: > 1000 }) == true)
        {
            errors["Instructions"] = ["Up to 100 instruction steps of 1000 characters or fewer."];
        }

        if (request.Tags is { Count: > 30 } || request.Tags?.Any(t => t is { Length: > 50 }) == true)
        {
            errors["Tags"] = ["Up to 30 tags of 50 characters or fewer."];
        }

        if (request.ReferenceDocument is { Length: > 500 } || request.WorkAid is { Length: > 500 })
        {
            errors["ReferenceDocument"] = ["Reference document and work aid must be 500 characters or fewer."];
        }

        if (request.Checklist?.Any(item => item is null || string.IsNullOrWhiteSpace(item.Item)) == true)
        {
            errors["Checklist"] = ["Checklist item is required for every row."];
        }

        return errors;
    }
}
