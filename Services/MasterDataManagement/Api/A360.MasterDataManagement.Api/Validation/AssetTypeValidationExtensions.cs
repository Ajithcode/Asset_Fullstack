using A360.MasterDataManagement.Api.Contracts;
using V = A360.MasterDataManagement.Api.Validation.AssetMasterSectionValidation;

namespace A360.MasterDataManagement.Api.Validation;

public static class AssetTypeValidationExtensions
{
    public static Dictionary<string, string[]> Validate(
        this CreateAssetTypeRequest request)
    {
        var errors = ValidateFields(request.AssetTypeName, request.Code, request.Category, request.DefaultLifetime, request.Description, request.Status);
        ValidateTabs(errors, request.ImageUrl, request.Icon, request.Classification, request.Lifecycle, request.Financial, request.Defaults, request.CustomFields);
        return request.CheckScreen(errors);
    }

    public static Dictionary<string, string[]> Validate(
        this UpdateAssetTypeRequest request)
    {
        var errors = ValidateFields(request.AssetTypeName, request.Code, request.Category, request.DefaultLifetime, request.Description, request.Status);
        ValidateTabs(errors, request.ImageUrl, request.Icon, request.Classification, request.Lifecycle, request.Financial, request.Defaults, request.CustomFields);
        return request.CheckScreen(errors);
    }

    public static Dictionary<string, string[]> Validate(
        this UpdateAssetTypeStatusRequest request)
    {
        var errors = new Dictionary<string, string[]>();
        V.Status(errors, request.Status, required: true);
        return errors;
    }

    private static Dictionary<string, string[]> ValidateFields(
        string? assetTypeName,
        string? code,
        MasterDataReferenceDto? category,
        int? defaultLifetime,
        string? description,
        string? status)
    {
        var errors = new Dictionary<string, string[]>();

        V.Required(errors, "AssetTypeName", assetTypeName, "Asset type name", V.NameMaxLength);
        V.Required(errors, "Code", code, "Code", V.CodeMaxLength);

        // The form marks Category as required.
        V.Reference(errors, "Category", category, "Category", required: true);

        if (defaultLifetime is < 0 or > 100)
        {
            errors["DefaultLifetime"] =
                ["Default lifecycle must be between 0 and 100 years"];
        }

        V.Description(errors, description);
        V.Status(errors, status);

        return errors;
    }

    private static void ValidateTabs(
        Dictionary<string, string[]> errors,
        string? imageUrl,
        string? icon,
        AssetTypeClassificationDto? classification,
        AssetLifecycleSettingsDto? lifecycle,
        AssetFinancialSettingsDto? financial,
        AssetDefaultSettingsDto? defaults,
        List<AssetCustomFieldDto>? customFields)
    {
        V.Image(errors, "ImageUrl", imageUrl);
        V.Icon(errors, icon);

        if (classification is not null)
        {
            V.Reference(errors, "Classification.SubCategory", classification.SubCategory, "Sub category", required: false);

            if (classification.TagPrefix?.Trim().Length > 10)
            {
                errors["Classification.TagPrefix"] =
                    ["Tag prefix cannot be longer than 10 characters"];
            }
        }

        V.Lifecycle(errors, "Lifecycle", lifecycle);
        V.Financial(errors, "Financial", financial);
        V.Defaults(errors, "Defaults", defaults);
        V.CustomFields(errors, customFields);
    }
}
