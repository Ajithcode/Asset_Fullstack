using A360.MasterDataManagement.Api.Contracts;

namespace A360.MasterDataManagement.Api.Validation;

public static class ItemCategoryValidationExtensions
{
    public static Dictionary<string, string[]> Validate(
        this CreateItemCategoryRequest request)
    {
        return request.CheckScreen(ValidateFields(request.CategoryName, request.Code, request.ParentCategory, request.Description, request.Status, request.Hierarchy, request.Settings));
    }

    public static Dictionary<string, string[]> Validate(
        this UpdateItemCategoryRequest request)
    {
        return request.CheckScreen(ValidateFields(request.CategoryName, request.Code, request.ParentCategory, request.Description, request.Status, request.Hierarchy, request.Settings));
    }

    public static Dictionary<string, string[]> Validate(
        this UpdateItemCategoryStatusRequest request)
    {
        var errors = new Dictionary<string, string[]>();
        AssetMasterSectionValidation.Status(errors, request.Status, required: true);
        return errors;
    }

    private static Dictionary<string, string[]> ValidateFields(
        string? name,
        string? code,
        MasterDataReferenceDto? parentCategory,
        string? description,
        string? status,
        ItemCategoryHierarchyDto? hierarchy,
        ItemCategorySettingsDto? settings)
    {
        var errors = new Dictionary<string, string[]>();

        AssetMasterSectionValidation.Required(errors, "CategoryName", name, "Category name", AssetMasterSectionValidation.NameMaxLength);
        AssetMasterSectionValidation.Required(errors, "Code", code, "Code", AssetMasterSectionValidation.CodeMaxLength);
        AssetMasterSectionValidation.Reference(errors, "ParentCategory", parentCategory, "Parent category", required: false);
        AssetMasterSectionValidation.Description(errors, description);
        AssetMasterSectionValidation.Status(errors, status);

        // Hierarchy
        if (hierarchy?.DisplayOrder is < 0 or > 9999)
        {
            errors["Hierarchy.DisplayOrder"] = ["Display order must be between 0 and 9999"];
        }

        // Settings
        if (settings is not null)
        {
            AssetMasterSectionValidation.Reference(errors, "Settings.DefaultUom", settings.DefaultUom, "Default UOM", required: false);
            InventoryValidation.Choice(errors, "Settings.ValuationMethod", settings.ValuationMethod, InventoryChoices.ValuationMethods, "Valuation method");
            InventoryValidation.Choice(errors, "Settings.Tracking", settings.Tracking, InventoryChoices.Tracking, "Tracking");
            PeopleValidation.MaxLength(errors, "Settings.GlAccount", settings.GlAccount, "GL account", 50);
            PeopleValidation.MaxLength(errors, "Settings.Notes", settings.Notes, "Notes", 2000);
        }

        return errors;
    }
}
