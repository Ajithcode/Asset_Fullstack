using A360.Inspection.Api.Contracts;
using A360.Inspection.Domain.Entities;

namespace A360.Inspection.Api.Validation;

/// <summary>Add Inspection Type: Inspection Type Name, Category and Frequency are required; Selected asset types need at least one.</summary>
public static class InspectionTypeValidationExtensions
{
    public static Dictionary<string, string[]> Validate(this CreateInspectionTypeRequest request)
    {
        var errors = Common(request);
        if (string.IsNullOrWhiteSpace(request.Category)) errors["Category"] = ["Category is required"];
        if (string.IsNullOrWhiteSpace(request.DefaultFrequency)) errors["DefaultFrequency"] = ["Frequency is required"];
        return errors;
    }

    public static Dictionary<string, string[]> Validate(this UpdateInspectionTypeRequest request) => Common(request);

    private static Dictionary<string, string[]> Common(InspectionTypeFields request)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(request.InspectionTypeName))
        {
            errors["InspectionTypeName"] = ["InspectionTypeName is required"];
        }
        else if (request.InspectionTypeName.Trim().Length > 150)
        {
            errors["InspectionTypeName"] = ["InspectionTypeName is at most 150 characters"];
        }

        if (request.DefaultFrequency is { Length: > 0 } frequency && InspectionScreenValues.Frequency(frequency) is null)
            errors["DefaultFrequency"] = [$"Frequency is one of {string.Join(", ", InspectionScreenValues.Frequencies)}"];
        var mode = InspectionScreenValues.Applicability(request.ApplicableAssetMode);
        if (mode is not null and not (InspectionApplicability.All or InspectionApplicability.Selected))
            errors["ApplicableAssetMode"] = ["Applicable assets is All Assets or Selected Asset Types / Categories"];
        if (mode == InspectionApplicability.Selected && InspectionScreenValues.Clean(request.ApplicableAssetTypes).Count == 0)
            errors["ApplicableAssetTypes"] = ["Choose at least one asset type or category"];
        if (request.Description?.Length > 2000) errors["Description"] = ["Description is at most 2000 characters"];
        return errors;
    }
}
