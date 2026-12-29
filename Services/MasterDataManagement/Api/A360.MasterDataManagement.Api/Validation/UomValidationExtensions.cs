using A360.MasterDataManagement.Api.Contracts;

namespace A360.MasterDataManagement.Api.Validation;

public static class UomValidationExtensions
{
    public static Dictionary<string, string[]> Validate(
        this CreateUomRequest request)
    {
        return request.CheckScreen(ValidateFields(request.UomName, request.Code, request.Type, request.Symbol, request.ConversionFactor, request.Description, request.Status, request.Conversion, request.Settings));
    }

    public static Dictionary<string, string[]> Validate(
        this UpdateUomRequest request)
    {
        return request.CheckScreen(ValidateFields(request.UomName, request.Code, request.Type, request.Symbol, request.ConversionFactor, request.Description, request.Status, request.Conversion, request.Settings));
    }

    public static Dictionary<string, string[]> Validate(
        this UpdateUomStatusRequest request)
    {
        var errors = new Dictionary<string, string[]>();
        AssetMasterSectionValidation.Status(errors, request.Status, required: true);
        return errors;
    }

    private static Dictionary<string, string[]> ValidateFields(
        string? name,
        string? code,
        string? type,
        string? symbol,
        double? conversionFactor,
        string? description,
        string? status,
        UomConversionSettingsDto? conversion,
        UomSettingsDto? settings)
    {
        var errors = new Dictionary<string, string[]>();

        AssetMasterSectionValidation.Required(errors, "UomName", name, "UOM name", AssetMasterSectionValidation.NameMaxLength);
        AssetMasterSectionValidation.Required(errors, "Code", code, "Code", AssetMasterSectionValidation.CodeMaxLength);
        AssetMasterSectionValidation.Required(errors, "Type", type, "Type", 50);
        AssetMasterSectionValidation.Required(errors, "Symbol", symbol, "Symbol", 20);
        AssetMasterSectionValidation.Description(errors, description);
        AssetMasterSectionValidation.Status(errors, status);

        if (conversionFactor is <= 0)
        {
            errors["ConversionFactor"] = ["Conversion factor must be greater than 0"];
        }

        // Conversion
        if (conversion is not null)
        {
            AssetMasterSectionValidation.Reference(errors, "Conversion.BaseUom", conversion.BaseUom, "Base UOM", required: false);

            if (conversion.IsBaseUnit && conversionFactor is { } factor && factor != 1)
            {
                errors["ConversionFactor"] = ["A base unit has a conversion factor of 1"];
            }

            if (conversion.Conversions?.Count > 50)
            {
                errors["Conversion.Conversions"] = ["At most 50 conversions"];
            }
            else if (conversion.Conversions?.Any(entry => entry is null || string.IsNullOrWhiteSpace(entry.ToUom?.Id) || entry.Factor is not > 0) == true)
            {
                errors["Conversion.Conversions"] = ["Every conversion needs a UOM picked from the list and a factor above 0"];
            }
        }

        // Settings
        if (settings is not null)
        {
            if (settings.DecimalPlaces is < 0 or > 6)
            {
                errors["Settings.DecimalPlaces"] = ["Decimal places must be between 0 and 6"];
            }

            InventoryValidation.Choice(errors, "Settings.Rounding", settings.Rounding, InventoryChoices.Rounding, "Rounding");
            PeopleValidation.MaxLength(errors, "Settings.Notes", settings.Notes, "Notes", 2000);
        }

        return errors;
    }
}
