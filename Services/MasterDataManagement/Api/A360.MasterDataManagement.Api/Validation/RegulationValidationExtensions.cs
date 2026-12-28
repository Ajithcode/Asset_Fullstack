using A360.MasterDataManagement.Api.Contracts;

namespace A360.MasterDataManagement.Api.Validation;

public static class RegulationValidationExtensions
{
    public static Dictionary<string, string[]> Validate(
        this CreateRegulationRequest request)
    {
        return request.CheckScreen(ValidateFields(request.RegulationName, request.Code, request.Country, request.Category, request.IssuingAuthority, request.Description, request.Status, request.Scope));
    }

    public static Dictionary<string, string[]> Validate(
        this UpdateRegulationRequest request)
    {
        return request.CheckScreen(ValidateFields(request.RegulationName, request.Code, request.Country, request.Category, request.IssuingAuthority, request.Description, request.Status, request.Scope));
    }

    public static Dictionary<string, string[]> Validate(
        this UpdateRegulationStatusRequest request)
    {
        var errors = new Dictionary<string, string[]>();
        AssetMasterSectionValidation.Status(errors, request.Status, required: true);
        return errors;
    }

    private static Dictionary<string, string[]> ValidateFields(
        string? name,
        string? code,
        string? country,
        string? category,
        string? issuingAuthority,
        string? description,
        string? status,
        RegulationScopeDto? scope)
    {
        var errors = new Dictionary<string, string[]>();

        // Basic Information
        AssetMasterSectionValidation.Required(errors, "RegulationName", name, "Regulation name", AssetMasterSectionValidation.NameMaxLength);
        AssetMasterSectionValidation.Required(errors, "Code", code, "Code", AssetMasterSectionValidation.CodeMaxLength);
        AssetMasterSectionValidation.Required(errors, "Country", country, "Country", 100);
        AssetMasterSectionValidation.Required(errors, "Category", category, "Category", 100);
        PeopleValidation.MaxLength(errors, "IssuingAuthority", issuingAuthority, "Issuing authority", 200);
        AssetMasterSectionValidation.Description(errors, description);
        AssetMasterSectionValidation.Status(errors, status);

        // Scope & Applicability
        if (scope is not null)
        {
            if (scope.AppliesTo?.Any(value => PeopleOptions.Match(ComplianceChoices.AppliesTo, value) is null) == true)
            {
                errors["Scope.AppliesTo"] = [$"Applies to may only contain: {string.Join(", ", ComplianceChoices.AppliesTo)}"];
            }

            MaintenanceValidation.PickedList(errors, "Scope.ApplicableAssetTypes", scope.ApplicableAssetTypes, "asset type");
            MaintenanceValidation.PickedList(errors, "Scope.ApplicableSites", scope.ApplicableSites, "site");
            MaintenanceValidation.PickedList(errors, "Scope.RelatedStandards", scope.RelatedStandards, "standard");
            MaintenanceValidation.PickedList(errors, "Scope.RequiredCertificationTypes", scope.RequiredCertificationTypes, "certification type");
            MaintenanceValidation.PickedList(errors, "Scope.RequiredPermitTypes", scope.RequiredPermitTypes, "permit type");
            PeopleValidation.MaxLength(errors, "Scope.Jurisdiction", scope.Jurisdiction, "Jurisdiction", 100);
            InventoryValidation.Choice(errors, "Scope.ComplianceFrequency", scope.ComplianceFrequency, ComplianceChoices.Frequencies, "Compliance frequency");
            AssetMasterSectionValidation.Url(errors, "Scope.ReferenceUrl", scope.ReferenceUrl, "Reference link");
            PeopleValidation.MaxLength(errors, "Scope.PenaltyNotes", scope.PenaltyNotes, "Penalty notes", 2000);
            PeopleValidation.MaxLength(errors, "Scope.Notes", scope.Notes, "Notes", 2000);

            if (scope.EffectiveDate is { } effective && scope.ReviewDate is { } review && review < effective)
            {
                errors["Scope.ReviewDate"] = ["The review date cannot be before the effective date"];
            }
        }

        return errors;
    }
}
