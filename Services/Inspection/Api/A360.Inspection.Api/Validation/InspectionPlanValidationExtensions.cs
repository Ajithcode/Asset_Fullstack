using A360.Inspection.Api.Contracts;
using A360.Inspection.Domain.Entities;

namespace A360.Inspection.Api.Validation;

/// <summary>Create Inspection Plan: Plan Name, Inspection Type, Frequency, Start Date and Applicable Assets are required; End Date is optional.</summary>
public static class InspectionPlanValidationExtensions
{
    public static Dictionary<string, string[]> Validate(this CreateInspectionPlanRequest request)
    {
        var errors = Common(request);
        if (string.IsNullOrWhiteSpace(request.InspectionTypeName) && string.IsNullOrWhiteSpace(request.InspectionTypeCode))
            errors["InspectionTypeName"] = ["Inspection type is required"];
        if (string.IsNullOrWhiteSpace(request.Frequency)) errors["Frequency"] = ["Frequency is required"];
        if (string.IsNullOrWhiteSpace(request.StartDate)) errors["StartDate"] = ["Start date is required"];
        if (string.IsNullOrWhiteSpace(request.ScopeType)) errors["ScopeType"] = ["Choose the applicable assets"];
        return errors;
    }

    public static Dictionary<string, string[]> Validate(this UpdateInspectionPlanRequest request) => Common(request);

    private static Dictionary<string, string[]> Common(InspectionPlanFields request)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(request.PlanName))
        {
            errors["PlanName"] = ["PlanName is required"];
        }

        if (request.Frequency is { Length: > 0 } frequency && InspectionScreenValues.Frequency(frequency) is null)
            errors["Frequency"] = [$"Frequency is one of {string.Join(", ", InspectionScreenValues.Frequencies)}"];
        var start = PlanSchedule.Date(request.StartDate);
        var end = PlanSchedule.Date(request.EndDate);
        if (!string.IsNullOrWhiteSpace(request.StartDate) && start is null) errors["StartDate"] = ["Start date is a date (yyyy-MM-dd)"];
        if (!string.IsNullOrWhiteSpace(request.EndDate) && end is null) errors["EndDate"] = ["End date is a date (yyyy-MM-dd)"];
        else if (start is not null && end is not null && end < start) errors["EndDate"] = ["End date is on or after the start date"];
        if (request.ScopeType is { Length: > 0 } scope && !PlanScopeTypes.All.Contains(InspectionScreenValues.Scope(scope)))
            errors["ScopeType"] = ["Applicable assets is By Asset / Asset Group, By Location / Facility, By Organization / Department or Custom Selection"];
        if (request.ScopeItems?.Count > 1000) errors["ScopeItems"] = ["At most 1000 items in scope"];
        if (request.AssetCount is < 0) errors["AssetCount"] = ["AssetCount can't be negative"];
        return errors;
    }
}
