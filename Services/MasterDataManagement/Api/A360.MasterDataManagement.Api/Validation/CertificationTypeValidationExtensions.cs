using A360.MasterDataManagement.Api.Contracts;

namespace A360.MasterDataManagement.Api.Validation;

public static class CertificationTypeValidationExtensions
{
    public static Dictionary<string, string[]> Validate(
        this CreateCertificationTypeRequest request)
    {
        return request.CheckScreen(ValidateFields(request.CertificationTypeName, request.Code, request.Category, request.ApplicableTo, request.ValidityMonths, request.RenewalReminderDays, request.Description, request.Status, request.Requirements, request.Settings));
    }

    public static Dictionary<string, string[]> Validate(
        this UpdateCertificationTypeRequest request)
    {
        return request.CheckScreen(ValidateFields(request.CertificationTypeName, request.Code, request.Category, request.ApplicableTo, request.ValidityMonths, request.RenewalReminderDays, request.Description, request.Status, request.Requirements, request.Settings));
    }

    public static Dictionary<string, string[]> Validate(
        this UpdateCertificationTypeStatusRequest request)
    {
        var errors = new Dictionary<string, string[]>();
        AssetMasterSectionValidation.Status(errors, request.Status, required: true);
        return errors;
    }

    private static Dictionary<string, string[]> ValidateFields(
        string? name,
        string? code,
        string? category,
        List<string>? applicableTo,
        int? validityMonths,
        int? renewalReminderDays,
        string? description,
        string? status,
        CertificationTypeRequirementsDto? requirements,
        CertificationTypeSettingsDto? settings)
    {
        var errors = new Dictionary<string, string[]>();

        // Basic Information
        AssetMasterSectionValidation.Required(errors, "CertificationTypeName", name, "Certification type name", AssetMasterSectionValidation.NameMaxLength);
        AssetMasterSectionValidation.Required(errors, "Code", code, "Code", AssetMasterSectionValidation.CodeMaxLength);
        AssetMasterSectionValidation.Required(errors, "Category", category, "Category", 100);
        AssetMasterSectionValidation.Description(errors, description);
        AssetMasterSectionValidation.Status(errors, status);

        if (applicableTo?.Any(x => CertificationApplicability.Normalize(x) is null) == true)
        {
            errors["ApplicableTo"] = [$"Applicable to may only contain: {string.Join(", ", CertificationApplicability.All)}"];
        }
        else if (CertificationApplicability.NormalizeAll(applicableTo).Count == 0)
        {
            errors["ApplicableTo"] = ["Pick at least one of: Asset, Vendor, People"];
        }

        if (validityMonths is < 1 or > 600)
        {
            errors["ValidityMonths"] = ["Validity must be between 1 and 600 months"];
        }

        if (renewalReminderDays is < 0 or > 730)
        {
            errors["RenewalReminderDays"] = ["Renewal reminder must be between 0 and 730 days"];
        }
        else if (renewalReminderDays is { } days && validityMonths is { } months && days > months * 31)
        {
            errors["RenewalReminderDays"] = ["The renewal reminder cannot be longer than the validity"];
        }

        // Requirements
        if (requirements is not null)
        {
            PeopleValidation.MaxLength(errors, "Requirements.IssuingAuthority", requirements.IssuingAuthority, "Issuing authority", 200);
            PeopleValidation.MaxLength(errors, "Requirements.VerificationMethod", requirements.VerificationMethod, "Verification method", 50);
            PeopleValidation.MaxLength(errors, "Requirements.RequirementNotes", requirements.RequirementNotes, "Requirement notes", 2000);
            MaintenanceValidation.PickedList(errors, "Requirements.Prerequisites", requirements.Prerequisites, "certification type");
            InventoryValidation.NotNegative(errors, "Requirements.TrainingHours", requirements.TrainingHours, "Training hours");
            InventoryValidation.NotNegative(errors, "Requirements.MinimumExperienceYears", requirements.MinimumExperienceYears, "Minimum experience");

            if (requirements.RequiredDocuments?.Count > 20 || requirements.RequiredDocuments?.Any(d => d?.Length > 100) == true)
            {
                errors["Requirements.RequiredDocuments"] = ["At most 20 required documents of up to 100 characters each"];
            }
        }

        // Settings
        if (settings is not null)
        {
            if (settings.GracePeriodDays is < 0 or > 365)
            {
                errors["Settings.GracePeriodDays"] = ["Grace period must be between 0 and 365 days"];
            }

            if (settings.DisplayOrder is < 0 or > 9999)
            {
                errors["Settings.DisplayOrder"] = ["Display order must be between 0 and 9999"];
            }

            if (settings.Notify?.Any(role => PeopleOptions.Match(CertificationTypeChoices.NotifyRoles, role) is null) == true)
            {
                errors["Settings.Notify"] = [$"Notify may only contain: {string.Join(", ", CertificationTypeChoices.NotifyRoles)}"];
            }

            PeopleValidation.MaxLength(errors, "Settings.Notes", settings.Notes, "Notes", 2000);
        }

        return errors;
    }
}
