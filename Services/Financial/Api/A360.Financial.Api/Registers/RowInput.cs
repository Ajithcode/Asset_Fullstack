using System.Globalization;
using System.Text.Json;

namespace A360.Financial.Api.Registers;

/// <summary>Reads the values sent for a row and checks them against the register's fields. Fields it doesn't know are ignored.</summary>
public static class RowInput
{
    private const int MaxText = 500;
    private const decimal MaxNumber = 1_000_000_000_000_000m;
    private static readonly string[] DateFormats = ["yyyy-MM-dd", "dd MMM yyyy", "d MMM yyyy", "dd MMM yyyy HH:mm", "d MMM yyyy HH:mm"];

    /// <summary>The values by field key; the errors by field key.</summary>
    public static (Dictionary<string, object?> Values, Dictionary<string, string[]> Errors) Read(RegisterDefinition definition, IReadOnlyDictionary<string, JsonElement> body)
    {
        var values = new Dictionary<string, object?>();
        var errors = new Dictionary<string, string[]>();
        foreach (var (key, element) in body)
        {
            if (definition.Find(key) is not { Computed: false } field) continue;
            if (Parse(field, element, out var value) is { } error) errors[field.Key] = [error];
            else values[field.Key] = value;
        }

        return (values, errors);
    }

    /// <summary>Rules that need more than one field, on the row as it will be.</summary>
    public static void CheckTogether(RegisterDefinition definition, Func<string, object?> value, Dictionary<string, string[]> errors)
    {
        void Order(string start, string end)
        {
            if (value(start) is DateTime from && value(end) is DateTime to && to < from) errors[end] = [$"{definition.Find(end)!.Label} is before {definition.Find(start)!.Label}"];
        }

        Order("startDate", "endDate");
        Order("startTime", "endTime");
        void Within(params string[] parts)
        {
            if (value("cost") is decimal whole && parts.Sum(p => value(p) as decimal? ?? 0) > whole) errors.TryAdd("cost", ["The parts of the cost add up to more than the cost"]);
        }

        if (definition.Slug == RegisterCatalog.AcquisitionCost) Within("deliveryCost", "commissioningCost", "otherCharges");
        if (definition.Slug == RegisterCatalog.InstallationCost) Within("sitePreparation", "laborComponent", "testing", "misc");
        if (definition.Slug == RegisterCatalog.DowntimeCost && value("status") is "Closed" && value("endTime") is null)
        {
            errors.TryAdd("endTime", ["Give the end time of a closed event"]);
        }

        if (definition.Slug is RegisterCatalog.Budget && value("plannedDate") is string planned && !IsPlannedDate(planned))
        {
            errors["plannedDate"] = ["Give a quarter or a year, e.g. Q1 2027 or FY 2027"];
        }

        if (definition.Slug is RegisterCatalog.ReplacementPlanning && value("replacementYear") is string year && !(year.StartsWith("FY ") && IsPlannedDate(year)))
        {
            errors["replacementYear"] = ["Give a year, e.g. FY 2027"];
        }
    }

    private static bool IsPlannedDate(string text) => System.Text.RegularExpressions.Regex.IsMatch(text, @"^(Q[1-4]|FY) 2\d{3}$");

    private static string? Parse(Field field, JsonElement element, out object? value)
    {
        value = null;
        var text = element.ValueKind switch
        {
            JsonValueKind.Null or JsonValueKind.Undefined => null,
            JsonValueKind.String => element.GetString()?.Trim(),
            JsonValueKind.Number => element.GetRawText(),
            _ => "\0"
        };
        if (text == "\0") return $"{field.Label} must be a single value";
        if (string.IsNullOrEmpty(text)) return null;

        switch (field.Type)
        {
            case FieldType.Text:
                if (text.Length > MaxText) return $"{field.Label} can have at most {MaxText} characters";
                if (field.Options is { } options)
                {
                    if (options.FirstOrDefault(o => o.Equals(text, StringComparison.OrdinalIgnoreCase)) is not { } option) return $"{field.Label} must be one of: {string.Join(", ", options)}";
                    text = option;
                }

                value = text;
                return null;

            case FieldType.Date or FieldType.DateTime:
                if (!TryDate(text, out var date) || date.Year is < 1900 or > 2200) return $"{field.Label} must be a date, e.g. 2026-12-31";
                value = field.Type == FieldType.Date ? DateTime.SpecifyKind(date.Date, DateTimeKind.Utc) : date;
                return null;

            default:
                if (!decimal.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowThousands | NumberStyles.AllowExponent, CultureInfo.InvariantCulture, out var number)
                    || Math.Abs(number) > MaxNumber)
                {
                    return $"{field.Label} must be a number";
                }

                if (number < field.Min) return $"{field.Label} must be at least {field.Min.ToString(CultureInfo.InvariantCulture)}";
                if (number > field.Max) return $"{field.Label} must be at most {field.Max.Value.ToString(CultureInfo.InvariantCulture)}";
                if (field.Type == FieldType.Int && number != Math.Truncate(number)) return $"{field.Label} must be a whole number";
                value = number;
                return null;
        }
    }

    /// <summary>ISO dates, and the way the screens show them (31 Dec 2026 08:30). Times without an offset are UTC.</summary>
    private static bool TryDate(string text, out DateTime date)
    {
        const DateTimeStyles utc = DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal;
        return DateTime.TryParseExact(text, DateFormats, CultureInfo.InvariantCulture, utc, out date)
            || (text.Length >= 16 && text[4] == '-' && DateTime.TryParse(text, CultureInfo.InvariantCulture, utc, out date));
    }
}
