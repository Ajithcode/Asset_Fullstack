using A360.MasterDataManagement.Api.Contracts;

namespace A360.MasterDataManagement.Api.Validation;

public static class MaintenanceTypeValidationExtensions
{
    public static Dictionary<string, string[]> Validate(
        this CreateMaintenanceTypeRequest request)
    {
        return request.CheckScreen(ValidateFields(request.MaintenanceTypeName, request.Code, request.Description, request.Color, request.Status, request.Settings));
    }

    public static Dictionary<string, string[]> Validate(
        this UpdateMaintenanceTypeRequest request)
    {
        return request.CheckScreen(ValidateFields(request.MaintenanceTypeName, request.Code, request.Description, request.Color, request.Status, request.Settings));
    }

    public static Dictionary<string, string[]> Validate(
        this UpdateMaintenanceTypeStatusRequest request)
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
        string? status,
        MaintenanceTypeSettingsDto? settings)
    {
        var errors = new Dictionary<string, string[]>();

        AssetMasterSectionValidation.Required(errors, "MaintenanceTypeName", name, "Maintenance type name", AssetMasterSectionValidation.NameMaxLength);
        AssetMasterSectionValidation.Required(errors, "Code", code, "Code", AssetMasterSectionValidation.CodeMaxLength);
        AssetMasterSectionValidation.Required(errors, "Description", description, "Description", AssetMasterSectionValidation.DescriptionMaxLength);
        AssetMasterSectionValidation.HexColor(errors, "Color", color, "Colour");
        AssetMasterSectionValidation.Status(errors, status);

        // Settings
        if (settings is not null)
        {
            if (!string.IsNullOrWhiteSpace(settings.Planning) && PeopleOptions.Match(MaintenanceChoices.Planning, settings.Planning) is null)
            {
                errors["Settings.Planning"] = [$"Planning must be one of: {string.Join(", ", MaintenanceChoices.Planning)}"];
            }

            AssetMasterSectionValidation.Reference(errors, "Settings.DefaultPriority", settings.DefaultPriority, "Default priority", required: false);

            if (settings.DisplayOrder is < 0 or > 9999)
            {
                errors["Settings.DisplayOrder"] = ["Display order must be between 0 and 9999"];
            }
        }

        return errors;
    }
}
