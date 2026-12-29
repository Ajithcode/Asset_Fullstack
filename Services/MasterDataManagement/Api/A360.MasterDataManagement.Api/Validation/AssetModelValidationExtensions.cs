using A360.MasterDataManagement.Api.Contracts;
using V = A360.MasterDataManagement.Api.Validation.AssetMasterSectionValidation;

namespace A360.MasterDataManagement.Api.Validation;

public static class AssetModelValidationExtensions
{
    public static Dictionary<string, string[]> Validate(
        this CreateAssetModelRequest request)
    {
        var errors = ValidateFields(request.ModelName, request.ModelCode, request.Manufacturer, request.AssetType, request.Category, request.SubCategory, request.Lifecycle, request.Description, request.Status);
        ValidateTabs(errors, request.ImageUrl, request.Specifications, request.LifecycleSettings, request.Financial, request.Defaults);
        return request.CheckScreen(errors);
    }

    public static Dictionary<string, string[]> Validate(
        this UpdateAssetModelRequest request)
    {
        var errors = ValidateFields(request.ModelName, request.ModelCode, request.Manufacturer, request.AssetType, request.Category, request.SubCategory, request.Lifecycle, request.Description, request.Status);
        ValidateTabs(errors, request.ImageUrl, request.Specifications, request.LifecycleSettings, request.Financial, request.Defaults);
        return request.CheckScreen(errors);
    }

    public static Dictionary<string, string[]> Validate(
        this UpdateAssetModelStatusRequest request)
    {
        var errors = new Dictionary<string, string[]>();
        V.Status(errors, request.Status, required: true);
        return errors;
    }

    public static Dictionary<string, string[]> Validate(
        this DuplicateAssetModelRequest request)
    {
        var errors = new Dictionary<string, string[]>();

        if (request.ModelName?.Trim().Length > V.NameMaxLength)
        {
            errors["ModelName"] = [$"Model name cannot be longer than {V.NameMaxLength} characters"];
        }

        if (request.ModelCode?.Trim().Length > V.CodeMaxLength)
        {
            errors["ModelCode"] = [$"Model code cannot be longer than {V.CodeMaxLength} characters"];
        }

        return errors;
    }

    private static Dictionary<string, string[]> ValidateFields(
        string? modelName,
        string? modelCode,
        MasterDataReferenceDto? manufacturer,
        MasterDataReferenceDto? assetType,
        MasterDataReferenceDto? category,
        MasterDataReferenceDto? subCategory,
        string? lifecycle,
        string? description,
        string? status)
    {
        var errors = new Dictionary<string, string[]>();

        V.Required(errors, "ModelName", modelName, "Model name", V.NameMaxLength);
        V.Required(errors, "ModelCode", modelCode, "Model code", V.CodeMaxLength);

        // The form marks Manufacturer, Category and Asset Type as required; all are picked by id.
        V.Reference(errors, "Manufacturer", manufacturer, "Manufacturer", required: true);
        V.Reference(errors, "Category", category, "Category", required: true);
        V.Reference(errors, "AssetType", assetType, "Asset type", required: true);
        V.Reference(errors, "SubCategory", subCategory, "Sub category", required: false);

        // Usually years ("15"); older records hold other text, so only the length is checked.
        if (lifecycle?.Trim().Length > 50)
        {
            errors["Lifecycle"] = ["Lifecycle cannot be longer than 50 characters"];
        }

        V.Description(errors, description);
        V.Status(errors, status);

        return errors;
    }

    private static void ValidateTabs(
        Dictionary<string, string[]> errors,
        string? imageUrl,
        List<AssetSpecificationDto>? specifications,
        AssetLifecycleSettingsDto? lifecycleSettings,
        AssetFinancialSettingsDto? financial,
        AssetDefaultSettingsDto? defaults)
    {
        V.Image(errors, "ImageUrl", imageUrl);
        V.Specifications(errors, specifications);
        V.Lifecycle(errors, "LifecycleSettings", lifecycleSettings);
        V.Financial(errors, "Financial", financial);
        V.Defaults(errors, "Defaults", defaults);
    }
}
