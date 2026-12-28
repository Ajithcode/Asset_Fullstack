using System.Text.RegularExpressions;
using A360.MasterDataManagement.Api.Contracts;

namespace A360.MasterDataManagement.Api.Validation;

public static class CriticalityValidationExtensions
{
    // "#RGB" or "#RRGGBB".
    private static readonly Regex ColorPattern = new(
        "^#([0-9a-fA-F]{3}|[0-9a-fA-F]{6})$",
        RegexOptions.Compiled);

    public static Dictionary<string, string[]> Validate(
        this CreateCriticalityRequest request)
    {
        var errors = ValidateFields(request.CriticalityName, request.Code, request.Color);
        ValidateTabs(errors, request.Color, request.RiskLevel, request.MaintenancePriority, request.Status, request.ImageUrl, request.Icon, request.RiskImpact, request.Maintenance);
        return request.CheckScreen(errors);
    }

    public static Dictionary<string, string[]> Validate(
        this UpdateCriticalityRequest request)
    {
        var errors = ValidateFields(request.CriticalityName, request.Code, request.Color);
        ValidateTabs(errors, request.Color, request.RiskLevel, request.MaintenancePriority, request.Status, request.ImageUrl, request.Icon, request.RiskImpact, request.Maintenance);
        return request.CheckScreen(errors);
    }

    public static Dictionary<string, string[]> Validate(
        this UpdateCriticalityStatusRequest request)
    {
        var errors = new Dictionary<string, string[]>();

        AssetMasterSectionValidation.Status(errors, request.Status, required: true);
        return errors;
    }

    public static Dictionary<string, string[]> Validate(
        this DuplicateCriticalityRequest request)
    {
        var errors = new Dictionary<string, string[]>();

        if (request.CriticalityName?.Trim().Length > AssetMasterSectionValidation.NameMaxLength)
        {
            errors["CriticalityName"] = [$"Criticality name cannot be longer than {AssetMasterSectionValidation.NameMaxLength} characters"];
        }

        if (request.Code?.Trim().Length > AssetMasterSectionValidation.CodeMaxLength)
        {
            errors["Code"] = [$"Code cannot be longer than {AssetMasterSectionValidation.CodeMaxLength} characters"];
        }

        return errors;
    }

    private static void ValidateTabs(
        Dictionary<string, string[]> errors,
        string? color,
        string? riskLevel,
        string? maintenancePriority,
        string? status,
        string? imageUrl,
        string? icon,
        CriticalityRiskImpactDto? riskImpact,
        CriticalityMaintenanceDto? maintenance)
    {
        // The form marks Color, Risk Level and Maintenance Priority as required. Their wording varies between
        // records ("Very High" / "Critical", "Highest" / "P1 - Immediate"), so any text is accepted.
        if (string.IsNullOrWhiteSpace(color))
        {
            errors["Color"] = ["Color is required"];
        }

        if (string.IsNullOrWhiteSpace(riskLevel))
        {
            errors["RiskLevel"] = ["Risk level is required"];
        }

        if (string.IsNullOrWhiteSpace(maintenancePriority))
        {
            errors["MaintenancePriority"] = ["Maintenance priority is required"];
        }

        AssetMasterSectionValidation.Status(errors, status);
        AssetMasterSectionValidation.Image(errors, "ImageUrl", imageUrl);
        AssetMasterSectionValidation.Icon(errors, icon);

        if (riskImpact is not null)
        {
            if (!CriticalityRatings.IsValid(riskImpact.Likelihood))
            {
                errors["RiskImpact.Likelihood"] = [$"Likelihood must be one of {string.Join(", ", CriticalityRatings.All)}"];
            }

            if (!CriticalityRatings.IsValid(riskImpact.Consequence))
            {
                errors["RiskImpact.Consequence"] = [$"Consequence must be one of {string.Join(", ", CriticalityRatings.All)}"];
            }

            AssetMasterSectionValidation.Range(errors, "RiskImpact.MinScore", (double?)riskImpact.MinScore, 0, 100, "Minimum score");
            AssetMasterSectionValidation.Range(errors, "RiskImpact.MaxScore", (double?)riskImpact.MaxScore, 0, 100, "Maximum score");

            if (riskImpact.MinScore > riskImpact.MaxScore)
            {
                errors["RiskImpact.MaxScore"] = ["Maximum score cannot be below the minimum score"];
            }
        }

        if (maintenance is not null)
        {
            AssetMasterSectionValidation.Range(errors, "Maintenance.ResponseTimeHours", maintenance.ResponseTimeHours, 0, 8760, "Response time (hours)");
            AssetMasterSectionValidation.Range(errors, "Maintenance.ResolutionTimeHours", maintenance.ResolutionTimeHours, 0, 8760, "Resolution time (hours)");
            AssetMasterSectionValidation.Range(errors, "Maintenance.MaxDowntimeHours", maintenance.MaxDowntimeHours, 0, 8760, "Maximum downtime (hours)");
            AssetMasterSectionValidation.Range(errors, "Maintenance.ReassessmentMonths", maintenance.ReassessmentMonths, 1, 120, "Reassessment interval (months)");
        }
    }

    private static Dictionary<string, string[]> ValidateFields(
        string? criticalityName,
        string? code,
        string? color)
    {
        var errors = new Dictionary<string, string[]>();

        if (string.IsNullOrWhiteSpace(criticalityName))
        {
            errors["CriticalityName"] =
                ["CriticalityName is required"];
        }

        if (string.IsNullOrWhiteSpace(code))
        {
            errors["Code"] =
                ["Code is required"];
        }

        if (!string.IsNullOrWhiteSpace(color) && !ColorPattern.IsMatch(color.Trim()))
        {
            errors["Color"] =
                ["Color must be a hex colour such as #C62828"];
        }

        return errors;
    }
}
