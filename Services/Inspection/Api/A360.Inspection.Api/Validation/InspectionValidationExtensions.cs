using A360.Inspection.Api.Contracts;

namespace A360.Inspection.Api.Validation;

/// <summary>
/// New Inspection: Inspection Title, Inspection Type, Priority, Site, Trigger, Description (at most 1000 characters),
/// Inspection Scope and Inspection Category are required; the reference is generated. A draft needs only a title.
/// </summary>
public static class InspectionValidationExtensions
{
    public const int DescriptionLength = 1000;

    public static Dictionary<string, string[]> Validate(this CreateInspectionRequest request)
    {
        var errors = Common(request);
        if (string.Equals(request.Status?.Trim(), "Draft", StringComparison.OrdinalIgnoreCase)) return errors;

        void Require(string field, string? value, string label)
        {
            if (string.IsNullOrWhiteSpace(value)) errors[field] = [$"{label} is required"];
        }

        Require("InspectionTypeName", request.InspectionTypeName ?? request.InspectionTypeCode, "Inspection type");
        Require("Priority", request.Priority, "Priority");
        Require("SiteName", request.SiteName, "Site");
        Require("Trigger", request.Trigger, "Trigger");
        Require("Description", request.Description, "Description");
        Require("Scope", request.Scope, "Inspection scope");
        Require("Category", request.Category, "Inspection category");
        return errors;
    }

    public static Dictionary<string, string[]> Validate(this UpdateInspectionRequest request) => Common(request);

    private static Dictionary<string, string[]> Common(InspectionFields request)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(request.Title))
        {
            errors["Title"] = ["Title is required"];
        }
        else if (request.Title.Trim().Length > 200)
        {
            errors["Title"] = ["Title is at most 200 characters"];
        }

        if (request.Description?.Length > DescriptionLength) errors["Description"] = [$"Description is at most {DescriptionLength} characters"];
        if (request.Priority is { Length: > 0 } priority && !InspectionScreenValues.Priorities.Contains(priority, StringComparer.OrdinalIgnoreCase))
            errors["Priority"] = [$"Priority is one of {string.Join(", ", InspectionScreenValues.Priorities)}"];
        if (request.Assets?.Count > 500) errors["Assets"] = ["At most 500 assets"];
        return errors;
    }
}
