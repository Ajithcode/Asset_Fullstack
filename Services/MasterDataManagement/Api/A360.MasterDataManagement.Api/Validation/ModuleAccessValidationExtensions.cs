using A360.MasterDataManagement.Api.Contracts;

namespace A360.MasterDataManagement.Api.Validation;

public static class ModuleAccessValidationExtensions
{
    public static Dictionary<string, string[]> Validate(
        this CreateModuleAccessRequest request)
    {
        return ValidateFields(request.ModuleName, request.Code, request.Category, request.AvailableActions, request.Description, request.Icon, request.SortOrder, request.Status);
    }

    public static Dictionary<string, string[]> Validate(
        this UpdateModuleAccessRequest request)
    {
        return ValidateFields(request.ModuleName, request.Code, request.Category, request.AvailableActions, request.Description, request.Icon, request.SortOrder, request.Status);
    }

    public static Dictionary<string, string[]> Validate(
        this UpdateModuleAccessStatusRequest request)
    {
        var errors = new Dictionary<string, string[]>();

        AssetMasterSectionValidation.Status(errors, request.Status, required: true);

        return errors;
    }

    private static Dictionary<string, string[]> ValidateFields(
        string? moduleName,
        string? code,
        string? category,
        List<string>? availableActions,
        string? description,
        string? icon,
        int? sortOrder,
        string? status)
    {
        var errors = new Dictionary<string, string[]>();

        AssetMasterSectionValidation.Required(errors, "ModuleName", moduleName, "Module name", AssetMasterSectionValidation.NameMaxLength);
        AssetMasterSectionValidation.Required(errors, "Code", code, "Code", AssetMasterSectionValidation.CodeMaxLength);
        AssetMasterSectionValidation.Required(errors, "Category", category, "Category", 50);
        AssetMasterSectionValidation.Description(errors, description);
        AssetMasterSectionValidation.Icon(errors, icon);
        AssetMasterSectionValidation.Status(errors, status);

        if (sortOrder is < 0)
        {
            errors["SortOrder"] = ["Sort order cannot be negative"];
        }

        var unknownActions = ModuleActionList.Unknown(availableActions);

        if (unknownActions.Count > 0)
        {
            errors["AvailableActions"] =
                [$"Unknown actions: {string.Join(", ", unknownActions)}. Allowed: View, Create, Edit, Delete, Approve, Export"];
        }

        return errors;
    }
}
