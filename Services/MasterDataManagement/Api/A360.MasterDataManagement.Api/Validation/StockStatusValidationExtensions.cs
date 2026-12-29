using A360.MasterDataManagement.Api.Contracts;

namespace A360.MasterDataManagement.Api.Validation;

public static class StockStatusValidationExtensions
{
    public static Dictionary<string, string[]> Validate(
        this CreateStockStatusRequest request)
    {
        return request.CheckScreen(ValidateFields(request.StatusName, request.Code, request.Type, request.Color, request.Description, request.Usage, request.Status, request.Rules, request.Settings));
    }

    public static Dictionary<string, string[]> Validate(
        this UpdateStockStatusRequest request)
    {
        return request.CheckScreen(ValidateFields(request.StatusName, request.Code, request.Type, request.Color, request.Description, request.Usage, request.Status, request.Rules, request.Settings));
    }

    public static Dictionary<string, string[]> Validate(
        this UpdateStockStatusStatusRequest request)
    {
        var errors = new Dictionary<string, string[]>();
        AssetMasterSectionValidation.Status(errors, request.Status, required: true);
        return errors;
    }

    private static Dictionary<string, string[]> ValidateFields(
        string? name,
        string? code,
        string? type,
        string? color,
        string? description,
        string? usage,
        string? status,
        StockStatusRulesDto? rules,
        StockStatusSettingsDto? settings)
    {
        var errors = new Dictionary<string, string[]>();

        AssetMasterSectionValidation.Required(errors, "StatusName", name, "Status name", AssetMasterSectionValidation.NameMaxLength);
        AssetMasterSectionValidation.Required(errors, "Code", code, "Code", AssetMasterSectionValidation.CodeMaxLength);
        AssetMasterSectionValidation.Required(errors, "Type", type, "Type", 50);
        AssetMasterSectionValidation.HexColor(errors, "Color", color, "Colour");
        AssetMasterSectionValidation.Description(errors, description);
        PeopleValidation.MaxLength(errors, "Usage", usage, "Usage", 200);
        AssetMasterSectionValidation.Status(errors, status);

        // Usage & Rules
        if (rules is not null)
        {
            InventoryValidation.Choice(errors, "Rules.AutoApplyWhen", rules.AutoApplyWhen, InventoryChoices.AutoApplyRules, "Apply automatically");
        }

        // Settings
        if (settings is not null)
        {
            if (settings.DisplayOrder is < 0 or > 9999)
            {
                errors["Settings.DisplayOrder"] = ["Display order must be between 0 and 9999"];
            }

            PeopleValidation.MaxLength(errors, "Settings.Notes", settings.Notes, "Notes", 2000);
        }

        return errors;
    }
}
