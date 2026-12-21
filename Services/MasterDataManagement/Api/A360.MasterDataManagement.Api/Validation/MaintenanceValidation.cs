using A360.MasterDataManagement.Api.Contracts;

namespace A360.MasterDataManagement.Api.Validation;

/// <summary>Checks shared by the Maintenance masters.</summary>
internal static class MaintenanceValidation
{
    public const int MaxSteps = 500;
    private const int MaxListItems = 200;

    /// <summary>Every entry must be picked from its list (have an id).</summary>
    public static void PickedList(Dictionary<string, string[]> errors, string field, List<MasterDataReferenceDto>? list, string label)
    {
        if (list is null)
        {
            return;
        }

        if (list.Count > MaxListItems)
        {
            errors[field] = [$"At most {MaxListItems} entries"];
        }
        else if (list.Any(entry => entry is null || string.IsNullOrWhiteSpace(entry.Id)))
        {
            errors[field] = [$"Every {label} must be picked from the list (it needs an id)"];
        }
    }

    public static void TextList(Dictionary<string, string[]> errors, string field, List<string>? list, string label)
    {
        if (list?.Count > MaxListItems)
        {
            errors[field] = [$"At most {MaxListItems} {label}"];
        }
        else if (list?.Any(entry => entry?.Length > 500) == true)
        {
            errors[field] = [$"Each of the {label} can be at most 500 characters"];
        }
    }

    /// <summary>Text such as "4 hours" or "1 day" that the API can turn into minutes.</summary>
    public static void TimeText(Dictionary<string, string[]> errors, string field, string? value, string label)
    {
        if (!string.IsNullOrWhiteSpace(value) && MaintenanceChoices.ToMinutes(value) is null)
        {
            errors[field] = [$"{label} must be a number and a unit, e.g. 30 min, 4 hours, 1 day"];
        }
    }
}
