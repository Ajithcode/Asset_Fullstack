using A360.MasterDataManagement.Api.Contracts;

namespace A360.MasterDataManagement.Api.Validation;

public static class ApiSyncStatusValidationExtensions
{
    public static Dictionary<string, string[]> Validate(
        this CreateApiSyncStatusRequest request)
    {
        return ValidateFields(request.StatusName, request.Code, request.Description, request.Color, request.Status);
    }

    public static Dictionary<string, string[]> Validate(
        this UpdateApiSyncStatusRequest request)
    {
        return ValidateFields(request.StatusName, request.Code, request.Description, request.Color, request.Status);
    }

    public static Dictionary<string, string[]> Validate(
        this UpdateApiSyncStatusStatusRequest request)
    {
        var errors = new Dictionary<string, string[]>();
        AssetMasterSectionValidation.Status(errors, request.Status, required: true);
        return errors;
    }

    private static Dictionary<string, string[]> ValidateFields(
        string? name,
        string? code,
        string? description,
        string? color,
        string? status)
    {
        var errors = new Dictionary<string, string[]>();

        AssetMasterSectionValidation.Required(errors, "StatusName", name, "Status name", AssetMasterSectionValidation.NameMaxLength);
        AssetMasterSectionValidation.Required(errors, "Code", code, "Code", AssetMasterSectionValidation.CodeMaxLength);
        AssetMasterSectionValidation.Description(errors, description);
        AssetMasterSectionValidation.HexColor(errors, "Color", color, "Colour");
        AssetMasterSectionValidation.Status(errors, status);

        return errors;
    }
}
