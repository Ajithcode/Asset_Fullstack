using A360.MasterDataManagement.Api.Contracts;

namespace A360.MasterDataManagement.Api.Validation;

public static class SkillValidationExtensions
{
    private const int MaxLevels = 10;
    private const int MaxRoles = 50;

    public static Dictionary<string, string[]> Validate(
        this CreateSkillRequest request)
    {
        return request.CheckScreen(ValidateFields(
            request.SkillName, request.Code, request.Category, request.Type, request.Description, request.Icon,
            request.Status, request.ProficiencyLevels, request.RelatedRoles, request.Settings));
    }

    public static Dictionary<string, string[]> Validate(
        this UpdateSkillRequest request)
    {
        return request.CheckScreen(ValidateFields(
            request.SkillName, request.Code, request.Category, request.Type, request.Description, request.Icon,
            request.Status, request.ProficiencyLevels, request.RelatedRoles, request.Settings));
    }

    public static Dictionary<string, string[]> Validate(
        this UpdateSkillStatusRequest request)
    {
        var errors = new Dictionary<string, string[]>();
        AssetMasterSectionValidation.Status(errors, request.Status, required: true);
        return errors;
    }

    private static Dictionary<string, string[]> ValidateFields(
        string? skillName,
        string? code,
        string? category,
        string? type,
        string? description,
        string? icon,
        string? status,
        List<SkillProficiencyLevelDto>? levels,
        List<MasterDataReferenceDto>? relatedRoles,
        SkillSettingsDto? settings)
    {
        var errors = new Dictionary<string, string[]>();

        // Basic Information
        AssetMasterSectionValidation.Required(errors, "SkillName", skillName, "Skill name", AssetMasterSectionValidation.NameMaxLength);
        AssetMasterSectionValidation.Required(errors, "Code", code, "Code", AssetMasterSectionValidation.CodeMaxLength);
        AssetMasterSectionValidation.Required(errors, "Category", category, "Category", 100);

        if (string.IsNullOrWhiteSpace(type))
        {
            errors["Type"] = ["Type is required"];
        }
        else if (PeopleOptions.Match(SkillOptions.Types, type) is null)
        {
            errors["Type"] = [$"Type must be one of: {string.Join(", ", SkillOptions.Types)}"];
        }

        AssetMasterSectionValidation.Description(errors, description);
        AssetMasterSectionValidation.Icon(errors, icon);
        AssetMasterSectionValidation.Status(errors, status);

        // Proficiency Levels
        if (levels is not null)
        {
            if (levels.Count > MaxLevels)
            {
                errors["ProficiencyLevels"] = [$"A skill can have at most {MaxLevels} proficiency levels"];
            }
            else
            {
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                for (var i = 0; i < levels.Count; i++)
                {
                    var level = levels[i];
                    var prefix = $"ProficiencyLevels[{i}]";

                    if (level is null || string.IsNullOrWhiteSpace(level.Level))
                    {
                        errors[$"{prefix}.Level"] = ["Level name is required"];
                        continue;
                    }

                    PeopleValidation.MaxLength(errors, $"{prefix}.Level", level.Level, "Level name", 50);
                    PeopleValidation.MaxLength(errors, $"{prefix}.Description", level.Description, "Description", 500);
                    AssetMasterSectionValidation.Range(errors, $"{prefix}.MinExperienceYears", level.MinExperienceYears, 0, 60, "Minimum experience");

                    if (!seen.Add(level.Level.Trim()))
                    {
                        errors[$"{prefix}.Level"] = [$"Level '{level.Level.Trim()}' is listed more than once"];
                    }
                }

                // Higher levels should not ask for less experience than lower ones.
                var ordered = levels
                    .Select((level, index) => (level, order: level?.Rank ?? index + 1))
                    .Where(item => item.level?.MinExperienceYears is not null)
                    .OrderBy(item => item.order)
                    .ToList();

                for (var i = 1; i < ordered.Count; i++)
                {
                    if (ordered[i].level.MinExperienceYears < ordered[i - 1].level.MinExperienceYears)
                    {
                        errors["ProficiencyLevels"] = ["A higher level cannot need less experience than a lower one"];
                        break;
                    }
                }
            }
        }

        // Related Roles: picked from Role (with id) or typed job titles (name only).
        if (relatedRoles is not null)
        {
            if (relatedRoles.Count > MaxRoles)
            {
                errors["RelatedRoles"] = [$"A skill can have at most {MaxRoles} related roles"];
            }
            else if (relatedRoles.Any(role => role is null || (string.IsNullOrWhiteSpace(role.Id) && string.IsNullOrWhiteSpace(role.Name))))
            {
                errors["RelatedRoles"] = ["Every related role needs a role id or a name"];
            }
        }

        // Settings
        if (settings is not null)
        {
            AssetMasterSectionValidation.Reference(errors, "Settings.CertificationType", settings.CertificationType, "Certification type", required: settings.RequiresCertification);

            if (settings.AssessmentRequired && settings.ReassessmentMonths is < 1 or > 120)
            {
                errors["Settings.ReassessmentMonths"] = ["Re-assessment must be every 1 to 120 months"];
            }
        }

        return errors;
    }
}
