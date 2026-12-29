using A360.MasterDataManagement.Api.Contracts;

namespace A360.MasterDataManagement.Api.Validation;

/// <summary>Checks for the fields and tabs shared by Asset Type, Asset Sub Type and Asset Model.</summary>
internal static class AssetMasterSectionValidation
{
    public const int NameMaxLength = 150;
    public const int CodeMaxLength = 50;
    public const int DescriptionMaxLength = 1000;
    private const int IconMaxLength = 100;
    private const int MaxListItems = 50;

    public static void Required(Dictionary<string, string[]> errors, string field, string? value, string label, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            errors[field] = [$"{label} is required"];
        }
        else if (value.Trim().Length > maxLength)
        {
            errors[field] = [$"{label} cannot be longer than {maxLength} characters"];
        }
    }

    /// <summary>A record in this service (or the Asset service's catalog), so it is picked by id.</summary>
    public static void Reference(Dictionary<string, string[]> errors, string field, MasterDataReferenceDto? reference, string label, bool required)
    {
        if (reference is null || (string.IsNullOrWhiteSpace(reference.Id) && string.IsNullOrWhiteSpace(reference.Name)))
        {
            if (required)
            {
                errors[field] = [$"{label} is required"];
            }
        }
        else if (string.IsNullOrWhiteSpace(reference.Id))
        {
            errors[field] = [$"{label} must be picked from the list (it needs an id)"];
        }
    }

    public static void Description(Dictionary<string, string[]> errors, string? description)
    {
        if (description?.Trim().Length > DescriptionMaxLength)
        {
            errors["Description"] = [$"Description cannot be longer than {DescriptionMaxLength} characters"];
        }
    }

    public static void Status(Dictionary<string, string[]> errors, string? status, bool required = false)
    {
        if (string.IsNullOrWhiteSpace(status))
        {
            if (required)
            {
                errors["Status"] = ["Status is required"];
            }
        }
        else if (!IsKnownStatus(status))
        {
            errors["Status"] = ["Status must be Active or Inactive"];
        }
    }

    public static bool IsKnownStatus(string status)
    {
        var trimmed = status.Trim();
        return string.Equals(trimmed, MasterDataStatuses.Active, StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, MasterDataStatuses.Inactive, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>"Active" or "Inactive" in their usual spelling.</summary>
    public static string NormalizeStatus(string status) =>
        string.Equals(status.Trim(), MasterDataStatuses.Inactive, StringComparison.OrdinalIgnoreCase)
            ? MasterDataStatuses.Inactive
            : MasterDataStatuses.Active;

    public static void Image(Dictionary<string, string[]> errors, string field, string? imageUrl)
    {
        if (!string.IsNullOrWhiteSpace(imageUrl) && !IsImageReference(imageUrl.Trim()))
        {
            errors[field] = ["Image must be an uploaded file link or a PNG / JPG image"];
        }
    }

    public static void Icon(Dictionary<string, string[]> errors, string? icon)
    {
        if (icon?.Trim().Length > IconMaxLength)
        {
            errors["Icon"] = [$"Icon cannot be longer than {IconMaxLength} characters"];
        }
    }

    public static void Lifecycle(Dictionary<string, string[]> errors, string prefix, AssetLifecycleSettingsDto? lifecycle)
    {
        if (lifecycle is null)
        {
            return;
        }

        if (lifecycle.UsefulLifeYears is < 0 or > 100)
        {
            errors[$"{prefix}.UsefulLifeYears"] = ["Useful life must be between 0 and 100 years"];
        }

        Reference(errors, $"{prefix}.MaintenanceType", lifecycle.MaintenanceType, "Maintenance type", required: false);

        if (lifecycle.MaintenanceIntervalDays is <= 0)
        {
            errors[$"{prefix}.MaintenanceIntervalDays"] = ["Maintenance interval must be at least 1 day"];
        }

        if (lifecycle.WarrantyMonths is < 0)
        {
            errors[$"{prefix}.WarrantyMonths"] = ["Warranty cannot be negative"];
        }
    }

    public static void Financial(Dictionary<string, string[]> errors, string prefix, AssetFinancialSettingsDto? financial)
    {
        if (financial is null)
        {
            return;
        }

        if (financial.SalvageValuePercent is < 0 or > 100)
        {
            errors[$"{prefix}.SalvageValuePercent"] = ["Salvage value must be between 0 and 100 percent"];
        }

        if (financial.DepreciationRatePercent is < 0 or > 100)
        {
            errors[$"{prefix}.DepreciationRatePercent"] = ["Depreciation rate must be between 0 and 100 percent"];
        }

        if (financial.StandardCost is < 0)
        {
            errors[$"{prefix}.StandardCost"] = ["Standard cost cannot be negative"];
        }

        if (financial.CapitalizationThreshold is < 0)
        {
            errors[$"{prefix}.CapitalizationThreshold"] = ["Capitalization threshold cannot be negative"];
        }

        if (!string.IsNullOrWhiteSpace(financial.Currency) && financial.Currency.Trim().Length != 3)
        {
            errors[$"{prefix}.Currency"] = ["Currency must be a 3-letter code such as USD or INR"];
        }
    }

    public static void Defaults(Dictionary<string, string[]> errors, string prefix, AssetDefaultSettingsDto? defaults)
    {
        if (defaults is not null)
        {
            Reference(errors, $"{prefix}.DefaultManufacturer", defaults.DefaultManufacturer, "Default manufacturer", required: false);
        }
    }

    public static void Specifications(Dictionary<string, string[]> errors, List<AssetSpecificationDto>? specifications)
    {
        if (specifications is null || specifications.Count == 0)
        {
            return;
        }

        if (specifications.Count > MaxListItems)
        {
            errors["Specifications"] = [$"At most {MaxListItems} specifications are allowed"];
            return;
        }

        var problems = new List<string>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < specifications.Count; i++)
        {
            var spec = specifications[i];
            var label = string.IsNullOrWhiteSpace(spec.Name) ? $"Specification {i + 1}" : $"'{spec.Name.Trim()}'";

            if (string.IsNullOrWhiteSpace(spec.Name))
            {
                problems.Add($"{label}: name is required");
            }
            else if (!names.Add(spec.Name.Trim()))
            {
                problems.Add($"{label}: name is used more than once");
            }

            if (!string.IsNullOrWhiteSpace(spec.DataType) && AssetFieldTypes.Normalize(spec.DataType) is null)
            {
                problems.Add($"{label}: data type must be one of {string.Join(", ", AssetFieldTypes.All)}");
            }
            else if (AssetFieldTypes.IsDropdown(spec.DataType) && AssetMasterText.CleanOptions(spec.Options).Count == 0)
            {
                problems.Add($"{label}: a Dropdown specification needs at least one option");
            }
        }

        if (problems.Count > 0)
        {
            errors["Specifications"] = problems.ToArray();
        }
    }

    public static void CustomFields(Dictionary<string, string[]> errors, List<AssetCustomFieldDto>? customFields)
    {
        if (customFields is null || customFields.Count == 0)
        {
            return;
        }

        if (customFields.Count > MaxListItems)
        {
            errors["CustomFields"] = [$"At most {MaxListItems} custom fields are allowed"];
            return;
        }

        var problems = new List<string>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < customFields.Count; i++)
        {
            var field = customFields[i];
            var label = string.IsNullOrWhiteSpace(field.FieldName) ? $"Custom field {i + 1}" : $"'{field.FieldName.Trim()}'";

            if (string.IsNullOrWhiteSpace(field.FieldName))
            {
                problems.Add($"{label}: field name is required");
            }
            else if (!names.Add(field.FieldName.Trim()))
            {
                problems.Add($"{label}: field name is used more than once");
            }

            if (AssetFieldTypes.Normalize(field.FieldType) is null)
            {
                problems.Add($"{label}: field type must be one of {string.Join(", ", AssetFieldTypes.All)}");
            }
            else if (!field.FromScreen && AssetFieldTypes.IsDropdown(field.FieldType) && AssetMasterText.CleanOptions(field.Options).Count == 0)
            {
                problems.Add($"{label}: a Dropdown field needs at least one option");
            }
        }

        if (problems.Count > 0)
        {
            errors["CustomFields"] = problems.ToArray();
        }
    }

    private static readonly System.Text.RegularExpressions.Regex HexColorPattern =
        new("^#([0-9a-fA-F]{3}|[0-9a-fA-F]{6})$", System.Text.RegularExpressions.RegexOptions.Compiled);

    public static void HexColor(Dictionary<string, string[]> errors, string field, string? value, string label, bool required = false)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            if (required)
            {
                errors[field] = [$"{label} is required"];
            }
        }
        else if (!HexColorPattern.IsMatch(value.Trim()))
        {
            errors[field] = [$"{label} must be a hex colour such as #4CAF50"];
        }
    }

    public static void Url(Dictionary<string, string[]> errors, string field, string? value, string label)
    {
        if (!string.IsNullOrWhiteSpace(value)
            && !(Uri.TryCreate(value.Trim(), UriKind.Absolute, out var uri)
                && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)))
        {
            errors[field] = [$"{label} must be a full http:// or https:// address"];
        }
    }

    public static void Email(Dictionary<string, string[]> errors, string field, string? value, string label)
    {
        if (!string.IsNullOrWhiteSpace(value)
            && !(System.Net.Mail.MailAddress.TryCreate(value.Trim(), out var address) && address.Address == value.Trim()))
        {
            errors[field] = [$"{label} is not a valid email address"];
        }
    }

    public static void Phone(Dictionary<string, string[]> errors, string field, string? value) =>
        ContactValidation.ValidateEmailAndPhone(errors, null, value, field);

    public static void Range(Dictionary<string, string[]> errors, string field, double? value, double min, double max, string label)
    {
        if (value is { } number && (number < min || number > max))
        {
            errors[field] = [$"{label} must be between {min} and {max}"];
        }
    }

    // A link from /api/media/upload (absolute or site-relative) or an inline PNG / JPG data URL.
    private static bool IsImageReference(string value)
    {
        return value.StartsWith("data:image/png", StringComparison.OrdinalIgnoreCase)
            || value.StartsWith("data:image/jpeg", StringComparison.OrdinalIgnoreCase)
            || value.StartsWith("data:image/jpg", StringComparison.OrdinalIgnoreCase)
            || value.StartsWith('/')
            || (Uri.TryCreate(value, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps));
    }
}
