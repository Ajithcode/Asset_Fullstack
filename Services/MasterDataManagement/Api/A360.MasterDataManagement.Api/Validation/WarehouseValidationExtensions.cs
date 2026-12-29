using A360.MasterDataManagement.Api.Contracts;

namespace A360.MasterDataManagement.Api.Validation;

public static class WarehouseValidationExtensions
{
    public static Dictionary<string, string[]> Validate(
        this CreateWarehouseRequest request)
    {
        return request.CheckScreen(ValidateFields(request.WarehouseName, request.Code, request.Location, request.Manager, request.Description, request.Status, request.Address, request.Contacts, request.Settings));
    }

    public static Dictionary<string, string[]> Validate(
        this UpdateWarehouseRequest request)
    {
        return request.CheckScreen(ValidateFields(request.WarehouseName, request.Code, request.Location, request.Manager, request.Description, request.Status, request.Address, request.Contacts, request.Settings));
    }

    public static Dictionary<string, string[]> Validate(
        this UpdateWarehouseStatusRequest request)
    {
        var errors = new Dictionary<string, string[]>();
        AssetMasterSectionValidation.Status(errors, request.Status, required: true);
        return errors;
    }

    private static Dictionary<string, string[]> ValidateFields(
        string? name,
        string? code,
        string? location,
        MasterDataReferenceDto? manager,
        string? description,
        string? status,
        VendorAddressDto? address,
        List<VendorContactDto>? contacts,
        WarehouseSettingsDto? settings)
    {
        var errors = new Dictionary<string, string[]>();

        AssetMasterSectionValidation.Required(errors, "WarehouseName", name, "Warehouse name", AssetMasterSectionValidation.NameMaxLength);
        AssetMasterSectionValidation.Required(errors, "Code", code, "Code", AssetMasterSectionValidation.CodeMaxLength);
        PeopleValidation.MaxLength(errors, "Location", location, "Location", 200);
        AssetMasterSectionValidation.Reference(errors, "Manager", manager, "Manager", required: false);
        AssetMasterSectionValidation.Description(errors, description);
        AssetMasterSectionValidation.Status(errors, status);

        // Address, Contact
        VendorValidation.Address(errors, address);
        VendorValidation.Contacts(errors, contacts);

        // Settings
        if (settings is not null)
        {
            PeopleValidation.MaxLength(errors, "Settings.WarehouseType", settings.WarehouseType, "Warehouse type", 50);
            AssetMasterSectionValidation.Reference(errors, "Settings.Site", settings.Site, "Site", required: false);
            AssetMasterSectionValidation.Reference(errors, "Settings.DefaultStockStatus", settings.DefaultStockStatus, "Default stock status", required: false);
            InventoryValidation.NotNegative(errors, "Settings.Capacity", settings.Capacity, "Capacity");
            PeopleValidation.MaxLength(errors, "Settings.CapacityUnit", settings.CapacityUnit, "Capacity unit", 30);
            PeopleValidation.MaxLength(errors, "Settings.OperatingHours", settings.OperatingHours, "Operating hours", 100);
            PeopleValidation.MaxLength(errors, "Settings.Notes", settings.Notes, "Notes", 2000);
        }

        return errors;
    }
}
