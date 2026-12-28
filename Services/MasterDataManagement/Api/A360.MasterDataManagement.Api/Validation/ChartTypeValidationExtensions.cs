using A360.MasterDataManagement.Api.Contracts;

namespace A360.MasterDataManagement.Api.Validation;

public static class ChartTypeValidationExtensions
{
    public static Dictionary<string, string[]> Validate(
        this CreateChartTypeRequest request)
    {
        return request.CheckScreen(ValidateFields(request.ChartTypeName, request.Code, request.Category, request.Description, request.IconUrl, request.PreviewIcon, request.Status));
    }

    public static Dictionary<string, string[]> Validate(
        this UpdateChartTypeRequest request)
    {
        return request.CheckScreen(ValidateFields(request.ChartTypeName, request.Code, request.Category, request.Description, request.IconUrl, request.PreviewIcon, request.Status));
    }

    public static Dictionary<string, string[]> Validate(
        this UpdateChartTypeStatusRequest request)
    {
        var errors = new Dictionary<string, string[]>();
        AssetMasterSectionValidation.Status(errors, request.Status, required: true);
        return errors;
    }

    private static Dictionary<string, string[]> ValidateFields(
        string? name,
        string? code,
        string? category,
        string? description,
        string? iconUrl,
        string? previewIcon,
        string? status)
    {
        var errors = new Dictionary<string, string[]>();

        AssetMasterSectionValidation.Required(errors, "ChartTypeName", name, "Chart type name", AssetMasterSectionValidation.NameMaxLength);
        AssetMasterSectionValidation.Required(errors, "Code", code, "Code", AssetMasterSectionValidation.CodeMaxLength);
        AssetMasterSectionValidation.Required(errors, "Category", category, "Category", 50);
        AssetMasterSectionValidation.Description(errors, description);
        AssetMasterSectionValidation.Image(errors, "IconUrl", iconUrl);
        InventoryValidation.Choice(errors, "PreviewIcon", previewIcon, ChartTypeChoices.PreviewIcons, "Built-in preview");
        AssetMasterSectionValidation.Status(errors, status);

        return errors;
    }
}
