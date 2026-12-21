namespace A360.MasterDataManagement.Api.Validation;

/// <summary>Checks shared by the Inventory masters.</summary>
internal static class InventoryValidation
{
    public static void NotNegative(Dictionary<string, string[]> errors, string field, double? value, string label)
    {
        if (value is < 0)
        {
            errors[field] = [$"{label} cannot be negative"];
        }
    }

    /// <summary>When given, the value must be one of the choices (any case).</summary>
    public static void Choice(Dictionary<string, string[]> errors, string field, string? value, string[] choices, string label)
    {
        if (!string.IsNullOrWhiteSpace(value) && Contracts.PeopleOptions.Match(choices, value) is null)
        {
            errors[field] = [$"{label} must be one of: {string.Join(", ", choices)}"];
        }
    }

    public static void Currency(Dictionary<string, string[]> errors, string field, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value) && value.Trim().Length != 3)
        {
            errors[field] = ["Currency must be a 3-letter code such as INR"];
        }
    }
}
