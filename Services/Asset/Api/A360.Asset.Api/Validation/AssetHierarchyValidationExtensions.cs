using A360.Asset.Api.Contracts;

namespace A360.Asset.Api.Validation;

public static class AssetHierarchyValidationExtensions
{
    private const int NameMaxLength = 100;
    private const int CodeMaxLength = 50;
    private const int DescriptionMaxLength = 500;

    public static Dictionary<string, string[]> Validate(this SaveAssetHierarchyItemRequest request)
    {
        var errors = new Dictionary<string, string[]>();

        if (string.IsNullOrWhiteSpace(request.ItemKind))
        {
            errors["ItemKind"] = ["ItemKind is required"];
        }
        else if (request.ItemKind.Trim().Length > CodeMaxLength)
        {
            errors["ItemKind"] = [$"ItemKind cannot be longer than {CodeMaxLength} characters"];
        }

        if (string.IsNullOrWhiteSpace(request.Name))
        {
            errors["Name"] = ["Name is required"];
        }
        else if (request.Name.Trim().Length > NameMaxLength)
        {
            errors["Name"] = [$"Name cannot be longer than {NameMaxLength} characters"];
        }

        if (request.AssetTag?.Trim().Length > CodeMaxLength)
        {
            errors["AssetTag"] = [$"AssetTag cannot be longer than {CodeMaxLength} characters"];
        }

        if (request.ManufacturerName?.Trim().Length > NameMaxLength)
        {
            errors["ManufacturerName"] = [$"ManufacturerName cannot be longer than {NameMaxLength} characters"];
        }

        if (!string.IsNullOrWhiteSpace(request.Status) && !AssetHierarchyStatuses.IsValid(request.Status))
        {
            errors["Status"] = [$"Status must be one of: {string.Join(", ", AssetHierarchyStatuses.All)}"];
        }

        if (!string.IsNullOrWhiteSpace(request.HierarchyType) && !AssetHierarchyTypes.IsValid(request.HierarchyType))
        {
            errors["HierarchyType"] = [$"HierarchyType must be one of: {string.Join(", ", AssetHierarchyTypes.All)}"];
        }

        if (request.Description?.Trim().Length > DescriptionMaxLength)
        {
            errors["Description"] = [$"Description cannot be longer than {DescriptionMaxLength} characters"];
        }

        return errors;
    }
}
