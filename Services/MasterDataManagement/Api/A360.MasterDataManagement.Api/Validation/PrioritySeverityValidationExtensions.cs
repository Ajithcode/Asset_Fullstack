using A360.MasterDataManagement.Api.Contracts;

namespace A360.MasterDataManagement.Api.Validation;

public static class PrioritySeverityValidationExtensions
{
    public static Dictionary<string, string[]> Validate(
        this CreatePrioritySeverityRequest request)
    {
        return request.CheckScreen(ValidateFields(request.Name, request.Code, request.Type, request.Color, request.ResponseTime, request.Description, request.Status, request.Rules));
    }

    public static Dictionary<string, string[]> Validate(
        this UpdatePrioritySeverityRequest request)
    {
        return request.CheckScreen(ValidateFields(request.Name, request.Code, request.Type, request.Color, request.ResponseTime, request.Description, request.Status, request.Rules));
    }

    public static Dictionary<string, string[]> Validate(
        this UpdatePrioritySeverityStatusRequest request)
    {
        var errors = new Dictionary<string, string[]>();
        AssetMasterSectionValidation.Status(errors, request.Status, required: true);
        return errors;
    }

    private static Dictionary<string, string[]> ValidateFields(
        string? name,
        string? code,
        string? type,
        string? color,
        string? responseTime,
        string? description,
        string? status,
        PrioritySeverityRulesDto? rules)
    {
        var errors = new Dictionary<string, string[]>();

        AssetMasterSectionValidation.Required(errors, "Name", name, "Name", AssetMasterSectionValidation.NameMaxLength);
        AssetMasterSectionValidation.Required(errors, "Code", code, "Code", AssetMasterSectionValidation.CodeMaxLength);
        AssetMasterSectionValidation.HexColor(errors, "Color", color, "Colour");
        AssetMasterSectionValidation.Description(errors, description);
        AssetMasterSectionValidation.Status(errors, status);
        MaintenanceValidation.TimeText(errors, "ResponseTime", responseTime, "Response time");

        if (PrioritySeverityTypes.Normalize(type) is null)
        {
            errors["Type"] = ["Type is required: Priority or Severity"];
        }

        // Usage Rules
        if (rules is not null)
        {
            MaintenanceValidation.TimeText(errors, "Rules.ResolutionTime", rules.ResolutionTime, "Resolution time");

            if (rules.Level is < 1 or > 100)
            {
                errors["Rules.Level"] = ["Level must be between 1 (most urgent) and 100"];
            }

            if (rules.AppliesTo?.Any(area => !string.IsNullOrWhiteSpace(area) && PeopleOptions.Match(MaintenanceChoices.UsageAreas, area) is null) == true)
            {
                errors["Rules.AppliesTo"] = [$"Applies to must be from: {string.Join(", ", MaintenanceChoices.UsageAreas)}"];
            }

            if (rules.EscalationEnabled)
            {
                if (rules.EscalateAfterHours is null or <= 0 or > 720)
                {
                    errors["Rules.EscalateAfterHours"] = ["With escalation on, escalate after must be between 0 and 720 hours"];
                }

                if (string.IsNullOrWhiteSpace(rules.EscalateTo))
                {
                    errors["Rules.EscalateTo"] = ["With escalation on, say who to escalate to"];
                }
                else
                {
                    PeopleValidation.MaxLength(errors, "Rules.EscalateTo", rules.EscalateTo, "Escalate to", 100);
                }
            }

            if (MaintenanceChoices.ToMinutes(responseTime) is { } response
                && MaintenanceChoices.ToMinutes(rules.ResolutionTime) is { } resolution
                && resolution < response)
            {
                errors["Rules.ResolutionTime"] = ["Resolution time cannot be shorter than the response time"];
            }
        }

        return errors;
    }
}
