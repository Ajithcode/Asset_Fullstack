using A360.Inspection.Api.Contracts;
using A360.Inspection.Domain.Entities;

namespace A360.Inspection.Api.Validation;

/// <summary>New Checklist: Checklist name and at least one module (Inspection, Maintenance, WIP, Audit) are required.</summary>
public static class ChecklistValidationExtensions
{
    public static Dictionary<string, string[]> Validate(this CreateChecklistRequest request)
    {
        var errors = Common(request);
        if (request.Modules is null || request.Modules.All(string.IsNullOrWhiteSpace)) errors["Modules"] = ["Choose at least one module"];
        if (string.IsNullOrWhiteSpace(request.Scoring)) errors["Scoring"] = ["Scoring method is required"];
        return errors;
    }

    public static Dictionary<string, string[]> Validate(this UpdateChecklistRequest request) => Common(request);

    private static Dictionary<string, string[]> Common(ChecklistFields request)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(request.TemplateName))
        {
            errors["TemplateName"] = ["TemplateName is required"];
        }

        if (request.Modules is { } modules)
        {
            if (modules.Count > 0 && modules.All(string.IsNullOrWhiteSpace)) errors["Modules"] = ["Choose at least one module"];
            else if (modules.FirstOrDefault(m => !string.IsNullOrWhiteSpace(m) && !ChecklistStatuses.Modules.Contains(m.Trim(), StringComparer.OrdinalIgnoreCase)) is { } unknown)
                errors["Modules"] = [$"\"{unknown}\" isn't a module: {string.Join(", ", ChecklistStatuses.Modules)}"];
        }

        if (request.Status is { Length: > 0 } status && !ChecklistStatuses.All.Contains(status, StringComparer.OrdinalIgnoreCase)
            && !status.Equals("Active", StringComparison.OrdinalIgnoreCase))
            errors["Status"] = [$"Status is one of {string.Join(", ", ChecklistStatuses.All)}"];
        return errors;
    }
}
