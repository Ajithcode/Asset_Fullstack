using A360.MasterDataManagement.Api.Contracts;
using V = A360.MasterDataManagement.Api.Validation.AssetMasterSectionValidation;

namespace A360.MasterDataManagement.Api.Validation;

public static class AssetSubTypeValidationExtensions
{
    public static Dictionary<string, string[]> Validate(this CreateAssetSubTypeRequest request)
    {
        var errors = ValidateFields(request.SubTypeName, request.Code, request.AssetType, request.SubCategory, request.TaggingFormat, request.Description, request.Status);
        ValidateTabs(errors, request.ImageUrl, request.Icon, request.Specifications, request.Lifecycle, request.Defaults, request.CustomFields);
        return request.CheckScreen(errors);
    }

    public static Dictionary<string, string[]> Validate(this UpdateAssetSubTypeRequest request)
    {
        var errors = ValidateFields(request.SubTypeName, request.Code, request.AssetType, request.SubCategory, request.TaggingFormat, request.Description, request.Status);
        ValidateTabs(errors, request.ImageUrl, request.Icon, request.Specifications, request.Lifecycle, request.Defaults, request.CustomFields);
        return request.CheckScreen(errors);
    }

    public static Dictionary<string, string[]> Validate(this UpdateAssetSubTypeStatusRequest request)
    {
        var errors = new Dictionary<string, string[]>();
        V.Status(errors, request.Status, required: true);
        return errors;
    }

    public static Dictionary<string, string[]> Validate(this DuplicateAssetSubTypeRequest request)
    {
        var errors = new Dictionary<string, string[]>();

        if (request.SubTypeName?.Trim().Length > V.NameMaxLength)
        {
            errors["SubTypeName"] = [$"Sub type name cannot be longer than {V.NameMaxLength} characters"];
        }

        if (request.Code?.Trim().Length > V.CodeMaxLength)
        {
            errors["Code"] = [$"Code cannot be longer than {V.CodeMaxLength} characters"];
        }

        return errors;
    }

    private static Dictionary<string, string[]> ValidateFields(
        string? subTypeName,
        string? code,
        MasterDataReferenceDto? assetType,
        MasterDataReferenceDto? subCategory,
        string? taggingFormat,
        string? description,
        string? status)
    {
        var errors = new Dictionary<string, string[]>();

        V.Required(errors, "SubTypeName", subTypeName, "Sub type name", V.NameMaxLength);
        V.Required(errors, "Code", code, "Code", V.CodeMaxLength);
        V.Reference(errors, "AssetType", assetType, "Asset type", required: true);
        V.Reference(errors, "SubCategory", subCategory, "Sub category", required: false);

        if (AssetTagFormat.Problem(taggingFormat) is { } problem)
        {
            errors["TaggingFormat"] = [problem];
        }

        V.Description(errors, description);
        V.Status(errors, status);

        return errors;
    }

    private static void ValidateTabs(
        Dictionary<string, string[]> errors,
        string? imageUrl,
        string? icon,
        List<AssetSpecificationDto>? specifications,
        AssetLifecycleSettingsDto? lifecycle,
        AssetDefaultSettingsDto? defaults,
        List<AssetCustomFieldDto>? customFields)
    {
        V.Image(errors, "ImageUrl", imageUrl);
        V.Icon(errors, icon);
        V.Specifications(errors, specifications);
        V.Lifecycle(errors, "Lifecycle", lifecycle);
        V.Defaults(errors, "Defaults", defaults);
        V.CustomFields(errors, customFields);
    }
}
