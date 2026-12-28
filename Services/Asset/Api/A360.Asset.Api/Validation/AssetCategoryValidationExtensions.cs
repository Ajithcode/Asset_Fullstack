using A360.Asset.Api.Contracts;

namespace A360.Asset.Api.Validation;

public static class AssetCategoryValidationExtensions
{
    private const int NameMaxLength = 100;
    private const int CodeMaxLength = 50;
    private const int DescriptionMaxLength = 500;

    public static Dictionary<string, string[]> Validate(this CreateAssetCategoryRequest request)
    {
        var errors = ValidateDetails(ValidateFields(request.Name, request.Code, request.Description, request.Status), request.Details);
        ValidateNumberingRule(errors, request.NumberingRule);
        return errors;
    }

    public static Dictionary<string, string[]> Validate(this UpdateAssetCategoryRequest request)
    {
        var errors = ValidateDetails(ValidateFields(request.Name, request.Code, request.Description, request.Status), request.Details);
        ValidateNumberingRule(errors, request.NumberingRule);
        return errors;
    }

    // Empty is allowed: the category then inherits its ancestor's rule.
    private static void ValidateNumberingRule(Dictionary<string, string[]> errors, string? numberingRule)
    {
        var rule = numberingRule?.Trim();
        if (string.IsNullOrEmpty(rule))
        {
            return;
        }

        if (!rule.Contains('#'))
        {
            errors["NumberingRule"] = ["A numbering rule needs a running number, e.g. {TYPE}-#####"];
        }
        else if (rule.Length > AssetCategoryNumberingRule.MaxLength)
        {
            errors["NumberingRule"] = [$"NumberingRule cannot be longer than {AssetCategoryNumberingRule.MaxLength} characters"];
        }
    }

    public static Dictionary<string, string[]> Validate(this DuplicateAssetCategoryRequest request)
    {
        var errors = new Dictionary<string, string[]>();

        if (request.Name?.Trim().Length > NameMaxLength)
        {
            errors["Name"] = [$"Name cannot be longer than {NameMaxLength} characters"];
        }

        if (request.Code?.Trim().Length > CodeMaxLength)
        {
            errors["Code"] = [$"Code cannot be longer than {CodeMaxLength} characters"];
        }

        return errors;
    }

    // Only Master Data sends details (the Assets page does not), and its form marks Asset Type as required.
    private static Dictionary<string, string[]> ValidateDetails(Dictionary<string, string[]> errors, AssetCategoryDetailsDto? details)
    {
        if (details is null)
        {
            return errors;
        }

        if (string.IsNullOrWhiteSpace(details.AssetType))
        {
            errors["Details.AssetType"] = ["Asset Type is required"];
        }

        if (!string.IsNullOrWhiteSpace(details.Color) && !HexColor.IsMatch(details.Color.Trim()))
        {
            errors["Details.Color"] = ["Icon Color must be a hex color such as #1D4ED8"];
        }

        if (details.UsefulLifeYears is < 0)
        {
            errors["Details.UsefulLifeYears"] = ["Useful life cannot be negative"];
        }

        var subcategories = details.Subcategories ?? [];
        if (subcategories.Any(sub => string.IsNullOrWhiteSpace(sub.Name) && !string.IsNullOrWhiteSpace(sub.Code)))
        {
            errors["Details.Subcategories"] = ["Every subcategory needs a name"];
        }
        else
        {
            var duplicateCode = subcategories
                .Where(sub => !string.IsNullOrWhiteSpace(sub.Code))
                .GroupBy(sub => sub.Code!.Trim(), StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault(group => group.Count() > 1);
            if (duplicateCode is not null)
            {
                errors["Details.Subcategories"] = [$"Subcategory code '{duplicateCode.Key}' is used more than once"];
            }
        }

        return errors;
    }

    private static readonly System.Text.RegularExpressions.Regex HexColor =
        new("^#([0-9a-fA-F]{3}|[0-9a-fA-F]{6}|[0-9a-fA-F]{8})$", System.Text.RegularExpressions.RegexOptions.Compiled);

    public static Dictionary<string, string[]> Validate(this CreateAssetCategoryCustomFieldRequest request)
    {
        var errors = new Dictionary<string, string[]>();

        if (string.IsNullOrWhiteSpace(request.FieldName))
        {
            errors["FieldName"] = ["FieldName is required"];
        }
        else if (request.FieldName.Trim().Length > NameMaxLength)
        {
            errors["FieldName"] = [$"FieldName cannot be longer than {NameMaxLength} characters"];
        }

        if (string.IsNullOrWhiteSpace(request.Type))
        {
            errors["Type"] = ["Type is required"];
        }
        else if (AssetCategoryCustomFieldTypes.Normalize(request.Type) is null)
        {
            errors["Type"] = [$"Type must be one of: {string.Join(", ", AssetCategoryCustomFieldTypes.All)}"];
        }

        return errors;
    }

    public static Dictionary<string, string[]> Validate(this CreateAssetCategoryAttributeRequest request)
    {
        var errors = new Dictionary<string, string[]>();

        if (string.IsNullOrWhiteSpace(request.Attribute))
        {
            errors["Attribute"] = ["Attribute is required"];
        }
        else if (request.Attribute.Trim().Length > NameMaxLength)
        {
            errors["Attribute"] = [$"Attribute cannot be longer than {NameMaxLength} characters"];
        }

        if (request.Unit?.Trim().Length > CodeMaxLength)
        {
            errors["Unit"] = [$"Unit cannot be longer than {CodeMaxLength} characters"];
        }

        if (request.ExampleValue?.Trim().Length > NameMaxLength)
        {
            errors["ExampleValue"] = [$"ExampleValue cannot be longer than {NameMaxLength} characters"];
        }

        return errors;
    }

    private static Dictionary<string, string[]> ValidateFields(string? name, string? code, string? description, string? status)
    {
        var errors = new Dictionary<string, string[]>();

        if (string.IsNullOrWhiteSpace(name))
        {
            errors["Name"] = ["Name is required"];
        }
        else if (name.Trim().Length > NameMaxLength)
        {
            errors["Name"] = [$"Name cannot be longer than {NameMaxLength} characters"];
        }

        if (string.IsNullOrWhiteSpace(code))
        {
            errors["Code"] = ["Code is required"];
        }
        else if (code.Trim().Length > CodeMaxLength)
        {
            errors["Code"] = [$"Code cannot be longer than {CodeMaxLength} characters"];
        }

        if (description?.Trim().Length > DescriptionMaxLength)
        {
            errors["Description"] = [$"Description cannot be longer than {DescriptionMaxLength} characters"];
        }

        if (!string.IsNullOrWhiteSpace(status) && !ActiveInactiveStatuses.IsValid(status))
        {
            errors["Status"] = [$"Status must be one of: {string.Join(", ", ActiveInactiveStatuses.All)}"];
        }

        return errors;
    }
}
