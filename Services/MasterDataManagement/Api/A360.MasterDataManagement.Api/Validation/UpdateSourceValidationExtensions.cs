using A360.MasterDataManagement.Api.Contracts;

namespace A360.MasterDataManagement.Api.Validation;

public static class UpdateSourceValidationExtensions
{
    public static Dictionary<string, string[]> Validate(
        this CreateUpdateSourceRequest request)
    {
        return ValidateFields(request.SourceName, request.Code, request.Type, request.Description, request.Status);
    }

    public static Dictionary<string, string[]> Validate(
        this UpdateUpdateSourceRequest request)
    {
        return ValidateFields(request.SourceName, request.Code, request.Type, request.Description, request.Status);
    }

    public static Dictionary<string, string[]> Validate(
        this UpdateUpdateSourceStatusRequest request)
    {
        var errors = new Dictionary<string, string[]>();
        AssetMasterSectionValidation.Status(errors, request.Status, required: true);
        return errors;
    }

    private static Dictionary<string, string[]> ValidateFields(
        string? name,
        string? code,
        string? type,
        string? description,
        string? status)
    {
        var errors = new Dictionary<string, string[]>();

        AssetMasterSectionValidation.Required(errors, "SourceName", name, "Source name", AssetMasterSectionValidation.NameMaxLength);
        AssetMasterSectionValidation.Required(errors, "Code", code, "Code", AssetMasterSectionValidation.CodeMaxLength);
        AssetMasterSectionValidation.Required(errors, "Type", type, "Type", 50);
        AssetMasterSectionValidation.Description(errors, description);
        AssetMasterSectionValidation.Status(errors, status);

        return errors;
    }
}
