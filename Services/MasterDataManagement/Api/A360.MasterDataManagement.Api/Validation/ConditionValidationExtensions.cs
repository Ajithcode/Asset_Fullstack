using System.Text.RegularExpressions;
using A360.MasterDataManagement.Api.Contracts;

namespace A360.MasterDataManagement.Api.Validation;

public static class ConditionValidationExtensions
{
    // "#RGB" or "#RRGGBB".
    private static readonly Regex ColorPattern = new(
        "^#([0-9a-fA-F]{3}|[0-9a-fA-F]{6})$",
        RegexOptions.Compiled);

    public static Dictionary<string, string[]> Validate(
        this CreateConditionRequest request)
    {
        var errors = ValidateFields(request.ConditionName, request.Code, request.Color, request.HealthScore);
        ValidateTabs(errors, request.Type, request.Color, request.Status, request.ImageUrl, request.Icon, request.Visual, request.UsageRules);
        return request.CheckScreen(errors);
    }

    public static Dictionary<string, string[]> Validate(
        this UpdateConditionRequest request)
    {
        var errors = ValidateFields(request.ConditionName, request.Code, request.Color, request.HealthScore);
        ValidateTabs(errors, request.Type, request.Color, request.Status, request.ImageUrl, request.Icon, request.Visual, request.UsageRules);
        return request.CheckScreen(errors);
    }

    public static Dictionary<string, string[]> Validate(
        this UpdateConditionStatusRequest request)
    {
        var errors = new Dictionary<string, string[]>();

        AssetMasterSectionValidation.Status(errors, request.Status, required: true);
        return errors;
    }

    public static Dictionary<string, string[]> Validate(
        this DuplicateConditionRequest request)
    {
        var errors = new Dictionary<string, string[]>();

        if (request.ConditionName?.Trim().Length > AssetMasterSectionValidation.NameMaxLength)
        {
            errors["ConditionName"] = [$"Condition name cannot be longer than {AssetMasterSectionValidation.NameMaxLength} characters"];
        }

        if (request.Code?.Trim().Length > AssetMasterSectionValidation.CodeMaxLength)
        {
            errors["Code"] = [$"Code cannot be longer than {AssetMasterSectionValidation.CodeMaxLength} characters"];
        }

        return errors;
    }

    public static readonly string[] Types = ["Operational", "Non Operational"];
    public static readonly string[] Severities = ["Low", "Medium", "High", "Critical"];
    public static readonly string[] BadgeStyles = ["Solid", "Outline", "Soft"];

    private static void ValidateTabs(
        Dictionary<string, string[]> errors,
        string? type,
        string? color,
        string? status,
        string? imageUrl,
        string? icon,
        ConditionVisualDto? visual,
        ConditionUsageRulesDto? usageRules)
    {
        // The form marks Type and Color as required.
        if (string.IsNullOrWhiteSpace(type))
        {
            errors["Type"] = ["Type is required"];
        }
        else if (!Types.Contains(type.Trim(), StringComparer.OrdinalIgnoreCase))
        {
            errors["Type"] = [$"Type must be one of {string.Join(", ", Types)}"];
        }

        if (string.IsNullOrWhiteSpace(color))
        {
            errors["Color"] = ["Color is required"];
        }

        AssetMasterSectionValidation.Status(errors, status);
        AssetMasterSectionValidation.Image(errors, "ImageUrl", imageUrl);
        AssetMasterSectionValidation.Icon(errors, icon);

        if (visual is not null)
        {
            AssetMasterSectionValidation.HexColor(errors, "Visual.TextColor", visual.TextColor, "Text colour");
            OneOf(errors, "Visual.Severity", visual.Severity, Severities, "Severity");
            OneOf(errors, "Visual.BadgeStyle", visual.BadgeStyle, BadgeStyles, "Badge style");
        }

        if (usageRules is not null)
        {
            AssetMasterSectionValidation.Range(errors, "UsageRules.ReviewAfterDays", usageRules.ReviewAfterDays, 1, 3650, "Review after (days)");
        }
    }

    internal static void OneOf(Dictionary<string, string[]> errors, string field, string? value, string[] allowed, string label)
    {
        if (!string.IsNullOrWhiteSpace(value) && !allowed.Contains(value.Trim(), StringComparer.OrdinalIgnoreCase))
        {
            errors[field] = [$"{label} must be one of {string.Join(", ", allowed)}"];
        }
    }

    private static Dictionary<string, string[]> ValidateFields(
        string? conditionName,
        string? code,
        string? color,
        int? healthScore)
    {
        var errors = new Dictionary<string, string[]>();

        if (string.IsNullOrWhiteSpace(conditionName))
        {
            errors["ConditionName"] =
                ["ConditionName is required"];
        }

        if (string.IsNullOrWhiteSpace(code))
        {
            errors["Code"] =
                ["Code is required"];
        }

        if (!string.IsNullOrWhiteSpace(color) && !ColorPattern.IsMatch(color.Trim()))
        {
            errors["Color"] =
                ["Color must be a hex colour such as #2E7D32"];
        }

        if (healthScore is < 0 or > 100)
        {
            errors["HealthScore"] =
                ["HealthScore must be between 0 and 100"];
        }

        return errors;
    }
}
