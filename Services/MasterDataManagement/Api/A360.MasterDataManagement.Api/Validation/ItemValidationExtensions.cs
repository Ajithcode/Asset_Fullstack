using A360.MasterDataManagement.Api.Contracts;

namespace A360.MasterDataManagement.Api.Validation;

public static class ItemValidationExtensions
{
    public static Dictionary<string, string[]> Validate(
        this CreateItemRequest request)
    {
        return request.CheckScreen(ValidateFields(request.ItemName, request.ItemCode, request.PartNumber, request.Category, request.Uom, request.Description, request.ImageUrl, request.CurrentStock, request.ReorderLevel, request.Status, request.Inventory, request.Financial, request.Additional, request.Settings));
    }

    public static Dictionary<string, string[]> Validate(
        this UpdateItemRequest request)
    {
        return request.CheckScreen(ValidateFields(request.ItemName, request.ItemCode, request.PartNumber, request.Category, request.Uom, request.Description, request.ImageUrl, request.CurrentStock, request.ReorderLevel, request.Status, request.Inventory, request.Financial, request.Additional, request.Settings));
    }

    public static Dictionary<string, string[]> Validate(
        this UpdateItemStatusRequest request)
    {
        var errors = new Dictionary<string, string[]>();
        AssetMasterSectionValidation.Status(errors, request.Status, required: true);
        return errors;
    }

    private static Dictionary<string, string[]> ValidateFields(
        string? name,
        string? itemCode,
        string? partNumber,
        MasterDataReferenceDto? category,
        MasterDataReferenceDto? uom,
        string? description,
        string? imageUrl,
        double? currentStock,
        double? reorderLevel,
        string? status,
        ItemInventoryDto? inventory,
        ItemFinancialDto? financial,
        ItemAdditionalDto? additional,
        ItemSettingsDto? settings)
    {
        var errors = new Dictionary<string, string[]>();

        // Basic Information
        AssetMasterSectionValidation.Required(errors, "ItemName", name, "Item name", AssetMasterSectionValidation.NameMaxLength);
        AssetMasterSectionValidation.Required(errors, "ItemCode", itemCode, "Item code", AssetMasterSectionValidation.CodeMaxLength);
        PeopleValidation.MaxLength(errors, "PartNumber", partNumber, "Part number", 100);
        AssetMasterSectionValidation.Reference(errors, "Category", category, "Category", required: true);
        AssetMasterSectionValidation.Reference(errors, "Uom", uom, "UOM", required: true);
        AssetMasterSectionValidation.Description(errors, description);
        AssetMasterSectionValidation.Image(errors, "ImageUrl", imageUrl);
        AssetMasterSectionValidation.Status(errors, status);

        if (currentStock is < 0 && settings?.AllowNegativeStock != true)
        {
            errors["CurrentStock"] = ["Current stock cannot be negative unless the item allows negative stock"];
        }

        if (reorderLevel is < 0)
        {
            errors["ReorderLevel"] = ["Reorder level cannot be negative"];
        }

        // Inventory
        if (inventory is not null)
        {
            AssetMasterSectionValidation.Reference(errors, "Inventory.DefaultWarehouse", inventory.DefaultWarehouse, "Warehouse", required: false);
            AssetMasterSectionValidation.Reference(errors, "Inventory.DefaultStore", inventory.DefaultStore, "Store", required: false);
            AssetMasterSectionValidation.Reference(errors, "Inventory.DefaultBin", inventory.DefaultBin, "Bin", required: false);
            InventoryValidation.NotNegative(errors, "Inventory.MinimumStock", inventory.MinimumStock, "Minimum stock");
            InventoryValidation.NotNegative(errors, "Inventory.MaximumStock", inventory.MaximumStock, "Maximum stock");
            InventoryValidation.NotNegative(errors, "Inventory.SafetyStock", inventory.SafetyStock, "Safety stock");
            InventoryValidation.NotNegative(errors, "Inventory.ReorderQuantity", inventory.ReorderQuantity, "Reorder quantity");

            if (inventory.DefaultStore?.Id is { Length: > 0 } && string.IsNullOrWhiteSpace(inventory.DefaultWarehouse?.Id))
            {
                errors["Inventory.DefaultWarehouse"] = ["Pick the warehouse before the store"];
            }

            if (inventory.DefaultBin?.Id is { Length: > 0 } && string.IsNullOrWhiteSpace(inventory.DefaultStore?.Id))
            {
                errors["Inventory.DefaultStore"] = ["Pick the store before the bin"];
            }

            if (inventory.MinimumStock is { } minimum && inventory.MaximumStock is { } maximum && maximum < minimum)
            {
                errors["Inventory.MaximumStock"] = ["Maximum stock cannot be below the minimum stock"];
            }

            if (inventory.MinimumStock is { } min && reorderLevel is { } level && level < min)
            {
                errors["ReorderLevel"] = ["Reorder level cannot be below the minimum stock"];
            }

            if (inventory.LeadTimeDays is < 0 or > 3650)
            {
                errors["Inventory.LeadTimeDays"] = ["Lead time must be between 0 and 3650 days"];
            }

            InventoryValidation.Choice(errors, "Inventory.Tracking", inventory.Tracking, InventoryChoices.Tracking, "Tracking");
        }

        // Financial
        if (financial is not null)
        {
            InventoryValidation.NotNegative(errors, "Financial.UnitCost", (double?)financial.UnitCost, "Unit cost");
            InventoryValidation.NotNegative(errors, "Financial.LastPurchasePrice", (double?)financial.LastPurchasePrice, "Last purchase price");
            AssetMasterSectionValidation.Range(errors, "Financial.TaxRatePercent", financial.TaxRatePercent, 0, 100, "Tax rate");
            InventoryValidation.Choice(errors, "Financial.ValuationMethod", financial.ValuationMethod, InventoryChoices.ValuationMethods, "Valuation method");
            InventoryValidation.Currency(errors, "Financial.Currency", financial.Currency);
            AssetMasterSectionValidation.Reference(errors, "Financial.PreferredSupplier", financial.PreferredSupplier, "Supplier", required: false);
            PeopleValidation.MaxLength(errors, "Financial.GlAccount", financial.GlAccount, "GL account", 50);
            PeopleValidation.MaxLength(errors, "Financial.CostCenter", financial.CostCenter, "Cost center", 50);
        }

        // Additional
        if (additional is not null)
        {
            AssetMasterSectionValidation.Reference(errors, "Additional.Manufacturer", additional.Manufacturer, "Manufacturer", required: false);
            PeopleValidation.MaxLength(errors, "Additional.Brand", additional.Brand, "Brand", 100);
            PeopleValidation.MaxLength(errors, "Additional.ModelNumber", additional.ModelNumber, "Model number", 100);
            PeopleValidation.MaxLength(errors, "Additional.Barcode", additional.Barcode, "Barcode", 100);
            PeopleValidation.MaxLength(errors, "Additional.Dimensions", additional.Dimensions, "Dimensions", 100);
            PeopleValidation.MaxLength(errors, "Additional.StorageConditions", additional.StorageConditions, "Storage conditions", 500);
            InventoryValidation.NotNegative(errors, "Additional.WeightKg", additional.WeightKg, "Weight");
            MaintenanceValidation.PickedList(errors, "Additional.CompatibleAssetTypes", additional.CompatibleAssetTypes, "asset type");
            MaintenanceValidation.PickedList(errors, "Additional.AlternateItems", additional.AlternateItems, "item");

            if (additional.ShelfLifeDays is < 0)
            {
                errors["Additional.ShelfLifeDays"] = ["Shelf life cannot be negative"];
            }

            if (additional.Specifications?.Count > 100)
            {
                errors["Additional.Specifications"] = ["At most 100 specifications"];
            }
        }

        // Settings
        if (settings is not null)
        {
            PeopleValidation.MaxLength(errors, "Settings.Notes", settings.Notes, "Notes", 2000);
        }

        return errors;
    }
}
