using A360.MasterDataManagement.Api.Contracts;

namespace A360.MasterDataManagement.Api.Validation;

public static class StandardValidationExtensions
{
    public static Dictionary<string, string[]> Validate(
        this CreateStandardRequest request)
    {
        return request.CheckScreen(ValidateFields(request.StandardName, request.Code, request.Organization, request.Category, request.Version, request.Description, request.Status, request.Details));
    }

    public static Dictionary<string, string[]> Validate(
        this UpdateStandardRequest request)
    {
        return request.CheckScreen(ValidateFields(request.StandardName, request.Code, request.Organization, request.Category, request.Version, request.Description, request.Status, request.Details));
    }

    public static Dictionary<string, string[]> Validate(
        this UpdateStandardStatusRequest request)
    {
        var errors = new Dictionary<string, string[]>();
        AssetMasterSectionValidation.Status(errors, request.Status, required: true);
        return errors;
    }

    private static Dictionary<string, string[]> ValidateFields(
        string? name,
        string? code,
        string? organization,
        string? category,
        string? version,
        string? description,
        string? status,
        StandardDetailsDto? details)
    {
        var errors = new Dictionary<string, string[]>();

        // Basic Information
        AssetMasterSectionValidation.Required(errors, "StandardName", name, "Standard name", AssetMasterSectionValidation.NameMaxLength);
        AssetMasterSectionValidation.Required(errors, "Code", code, "Code", AssetMasterSectionValidation.CodeMaxLength);
        AssetMasterSectionValidation.Required(errors, "Organization", organization, "Organization", 100);
        AssetMasterSectionValidation.Required(errors, "Category", category, "Category", 100);
        PeopleValidation.MaxLength(errors, "Version", version, "Version", 30);
        AssetMasterSectionValidation.Description(errors, description);
        AssetMasterSectionValidation.Status(errors, status);

        // Details
        if (details is not null)
        {
            AssetMasterSectionValidation.Reference(errors, "Details.Supersedes", details.Supersedes, "Superseded standard", required: false);
            MaintenanceValidation.PickedList(errors, "Details.ApplicableAssetTypes", details.ApplicableAssetTypes, "asset type");
            MaintenanceValidation.PickedList(errors, "Details.RelatedRegulations", details.RelatedRegulations, "regulation");
            MaintenanceValidation.PickedList(errors, "Details.RelatedCertificationTypes", details.RelatedCertificationTypes, "certification type");
            PeopleValidation.MaxLength(errors, "Details.Scope", details.Scope, "Scope", 2000);
            AssetMasterSectionValidation.Url(errors, "Details.ReferenceUrl", details.ReferenceUrl, "Reference link");
            AssetMasterSectionValidation.Url(errors, "Details.DocumentUrl", details.DocumentUrl, "Document");
            PeopleValidation.MaxLength(errors, "Details.Notes", details.Notes, "Notes", 2000);

            if (details.PublishedDate is { } published && details.EffectiveDate is { } effective && effective < published)
            {
                errors["Details.EffectiveDate"] = ["The effective date cannot be before the published date"];
            }

            if ((details.EffectiveDate ?? details.PublishedDate) is { } start && details.ReviewDate is { } review && review < start)
            {
                errors["Details.ReviewDate"] = ["The review date cannot be before the effective date"];
            }
        }

        return errors;
    }
}
