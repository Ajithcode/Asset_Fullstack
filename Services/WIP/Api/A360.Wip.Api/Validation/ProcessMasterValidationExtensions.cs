using A360.Wip.Api.Contracts;
using A360.Wip.Domain.Entities;

namespace A360.Wip.Api.Validation;

public static class ProcessMasterValidationExtensions
{
    private const double MaxHours = 10000;

    /// <summary>Process Name is the dialog's only mandatory field; the rest are checked when sent.</summary>
    public static Dictionary<string, string[]> Validate(this SaveProcessMasterRequest request)
    {
        var errors = new Dictionary<string, string[]>();

        if (string.IsNullOrWhiteSpace(request.ProcessName))
        {
            errors["ProcessName"] = ["Process Name is required."];
        }
        else if (request.ProcessName.Trim().Length > 150)
        {
            errors["ProcessName"] = ["Process Name must be 150 characters or fewer."];
        }

        if (request.ProcessCode is { Length: > 30 })
        {
            errors["ProcessCode"] = ["Process Code must be 30 characters or fewer."];
        }

        if (request.EstimatedDurationHours is < 0 or > MaxHours)
        {
            errors["EstimatedDurationHours"] = [$"Est. Duration must be between 0 and {MaxHours} hours."];
        }

        if (request.SlaTargetHours is < 0 or > MaxHours)
        {
            errors["SlaTargetHours"] = [$"SLA Target must be between 0 and {MaxHours} hours."];
        }

        if (request.Version is { Length: > 20 })
        {
            errors["Version"] = ["Version must be 20 characters or fewer."];
        }

        if (!string.IsNullOrWhiteSpace(request.Status) && JobTemplateStatuses.Normalize(request.Status) is null)
        {
            errors["Status"] = [$"Status must be one of: {string.Join(", ", JobTemplateStatuses.All)}."];
        }

        if (!string.IsNullOrWhiteSpace(request.Priority) && JobTemplatePriorities.Normalize(request.Priority) is null)
        {
            errors["Priority"] = [$"Priority must be one of: {string.Join(", ", JobTemplatePriorities.All)}."];
        }

        if (!string.IsNullOrWhiteSpace(request.Recurrence) && ProcessMasterDefaults.NormalizeRecurrence(request.Recurrence) is null)
        {
            errors["Recurrence"] = [$"Recurrence must be one of: {string.Join(", ", ProcessMasterDefaults.Recurrences)}."];
        }

        if (request.Applicability?.FirstOrDefault(a => !string.IsNullOrWhiteSpace(a) && ProcessMasterDefaults.NormalizeApplicability(a) is null) is { } unknown)
        {
            errors["Applicability"] = [$"Unknown applicability '{unknown}'. Use: {string.Join(", ", ProcessMasterDefaults.Applicability)}."];
        }

        if (request.ApplicabilityOther is { Length: > 150 })
        {
            errors["ApplicabilityOther"] = ["Other applicability must be 150 characters or fewer."];
        }

        if (request.Tags is { Count: > 30 } || request.Tags?.Any(t => t is { Length: > 50 }) == true)
        {
            errors["Tags"] = ["Up to 30 tags of 50 characters or fewer."];
        }

        if (request.Description is { Length: > 1000 })
        {
            errors["Description"] = ["Description must be 1000 characters or fewer."];
        }

        return errors;
    }
}
