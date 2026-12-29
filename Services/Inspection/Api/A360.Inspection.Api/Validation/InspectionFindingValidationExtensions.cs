using A360.Inspection.Api.Contracts;
using A360.Inspection.Domain.Entities;

namespace A360.Inspection.Api.Validation;

/// <summary>
/// New Finding: Finding title, Severity and Owner are required (a finding raised from an inspection may have no owner yet).
/// An update may send only the fields it changes.
/// </summary>
public static class InspectionFindingValidationExtensions
{
    public static Dictionary<string, string[]> Validate(this CreateInspectionFindingRequest request)
    {
        var errors = Common(request);
        if (request.Title is null) errors["Title"] = ["Title is required"];
        if (string.IsNullOrWhiteSpace(request.Severity)) errors["Severity"] = ["Severity is required"];
        if (string.IsNullOrWhiteSpace(request.Owner) && string.IsNullOrWhiteSpace(request.InspectionCode)) errors["Owner"] = ["Owner is required"];
        return errors;
    }

    public static Dictionary<string, string[]> Validate(this UpdateInspectionFindingRequest request) => Common(request);

    private static Dictionary<string, string[]> Common(InspectionFindingFields request)
    {
        var errors = new Dictionary<string, string[]>();
        if (request.Title is not null && string.IsNullOrWhiteSpace(request.Title))
        {
            errors["Title"] = ["Title is required"];
        }
        else if (request.Title?.Trim().Length > 200)
        {
            errors["Title"] = ["Title is at most 200 characters"];
        }

        if (!string.IsNullOrWhiteSpace(request.Severity) && FindingRules.Severity(request.Severity) is null)
            errors["Severity"] = [$"Severity is one of {string.Join(", ", FindingRules.Severities.Select(s => s.Level))}"];
        if (!string.IsNullOrWhiteSpace(request.Priority) && FindingRules.Priority(request.Priority) is null)
            errors["Priority"] = [$"Priority is one of {string.Join(", ", FindingRules.Priorities.Select(p => p.Priority))}"];
        if (!string.IsNullOrWhiteSpace(request.ActionPriority) && FindingRules.Priority(request.ActionPriority) is null)
            errors["ActionPriority"] = [$"Priority is one of {string.Join(", ", FindingRules.Priorities.Select(p => p.Priority))}"];
        if (!string.IsNullOrWhiteSpace(request.Status) && !FindingStatuses.All.Contains(FindingRules.Status(request.Status)))
            errors["Status"] = [$"Status is one of {string.Join(", ", FindingStatuses.All)}"];
        if (!string.IsNullOrWhiteSpace(request.DueDate) && InspectionResults.ParseDate(request.DueDate) is null)
            errors["DueDate"] = ["Due date is a date (yyyy-MM-dd)"];
        if (!string.IsNullOrWhiteSpace(request.ActionTargetDate) && InspectionResults.ParseDate(request.ActionTargetDate) is null)
            errors["ActionTargetDate"] = ["Target date is a date (yyyy-MM-dd)"];
        if (request.Observation?.Length > 4000) errors["Observation"] = ["Observation is at most 4000 characters"];
        if (request.CorrectiveAction?.Length > 4000) errors["CorrectiveAction"] = ["Corrective action is at most 4000 characters"];
        return errors;
    }
}
