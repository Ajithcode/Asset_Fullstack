using A360.MasterDataManagement.Api.Contracts;

namespace A360.MasterDataManagement.Api.Validation;

public static class PermissionValidationExtensions
{
    public static Dictionary<string, string[]> Validate(
        this CreatePermissionRequest request)
    {
        return ValidateFields(request.PermissionName, request.Code, request.Module, request.Type, request.Description, request.Status);
    }

    public static Dictionary<string, string[]> Validate(
        this UpdatePermissionRequest request)
    {
        return ValidateFields(request.PermissionName, request.Code, request.Module, request.Type, request.Description, request.Status);
    }

    public static Dictionary<string, string[]> Validate(
        this UpdatePermissionStatusRequest request)
    {
        var errors = new Dictionary<string, string[]>();
        AssetMasterSectionValidation.Status(errors, request.Status, required: true);
        return errors;
    }

    private static Dictionary<string, string[]> ValidateFields(
        string? name,
        string? code,
        MasterDataReferenceDto? module,
        string? type,
        string? description,
        string? status)
    {
        var errors = new Dictionary<string, string[]>();

        AssetMasterSectionValidation.Required(errors, "PermissionName", name, "Permission name", AssetMasterSectionValidation.NameMaxLength);
        AssetMasterSectionValidation.Required(errors, "Code", code, "Code", AssetMasterSectionValidation.CodeMaxLength);
        AssetMasterSectionValidation.Reference(errors, "Module", module, "Module", required: true);
        AssetMasterSectionValidation.Required(errors, "Type", type, "Type", 50);
        AssetMasterSectionValidation.Description(errors, description);
        AssetMasterSectionValidation.Status(errors, status);

        return errors;
    }
}
