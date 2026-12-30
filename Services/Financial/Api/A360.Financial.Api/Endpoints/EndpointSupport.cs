using System.Globalization;
using A360.Financial.Api.Ledger;
using A360.Financial.Api.Registers;
using A360.Repository.Activity;

namespace A360.Financial.Api.Endpoints;

internal static class EndpointSupport
{
    public static readonly IResult AccessUnknown = Results.Json(new { message = "Your permissions could not be checked. Try again in a moment." }, statusCode: StatusCodes.Status503ServiceUnavailable);

    /// <summary>
    /// The period asked for: from / to (both included), or period=all. Without either, running costs are this year's up to today, while
    /// purchases, installations, valuations and disposals are all of them. A single open end stays open.
    /// </summary>
    public static (LedgerPeriod? Period, Dictionary<string, string[]>? Errors) Period(string slug, string? from, string? to, string? period)
    {
        if ("all".Equals(period, StringComparison.OrdinalIgnoreCase)) return (LedgerLoader.AllTime, null);
        if (string.IsNullOrWhiteSpace(from) && string.IsNullOrWhiteSpace(to))
        {
            return (slug is RegisterCatalog.AcquisitionCost or RegisterCatalog.InstallationCost or RegisterCatalog.Capitalization or RegisterCatalog.DisposalValue
                    or RegisterCatalog.DisposalGainLoss or RegisterCatalog.Revaluation or RegisterCatalog.Impairment
                ? LedgerLoader.AllTime : LedgerLoader.ThisYear(DateTime.UtcNow), null);
        }

        var errors = new Dictionary<string, string[]>();
        var (start, end) = (Date(from, "from", errors), Date(to, "to", errors));
        if (start > end) errors["to"] = ["The end is before the start"];
        return errors.Count > 0 ? (null, errors) : (new LedgerPeriod(start, end?.AddDays(1), $"{start:yyyy-MM-dd} to {end:yyyy-MM-dd}".Trim()), null);
    }

    public static DateTime? Date(string? text, string name, Dictionary<string, string[]> errors)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        if (DateTime.TryParseExact(text.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var date)
            && date.Year is >= 1900 and <= 2200) return date;
        errors[name] = ["Give a date as yyyy-MM-dd"];
        return null;
    }

    /// <summary>The end of the as-of day, or now for today and later.</summary>
    public static DateTime? AsOf(string? text, Dictionary<string, string[]> errors) =>
        Date(text, "asOf", errors) is { } date && date.AddDays(1) <= DateTime.UtcNow ? date.AddDays(1).AddTicks(-1) : null;

    public static object? Out(Field? field, object? value) =>
        value is DateTime date ? field?.Type == FieldType.DateTime ? date.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture) : date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : value;

    /// <summary>A row under the screen's column keys, plus where it comes from.</summary>
    public static Dictionary<string, object?> Row(RegisterDefinition definition, FinancialRow row)
    {
        var result = definition.Fields.ToDictionary(f => f.Key, f => Out(f, row[f.Key]));
        result["key"] = row.Key;
        result["assetRegistrationId"] = row.Asset?.Source.RegistrationId;
        result["origin"] = row.Origin;
        result["adjustedFields"] = row.Origin == RowOrigins.Adjusted ? row.Entry?.Values.Names.ToList() ?? [] : [];
        result["sourceChanged"] = row.SourceChanged;
        result["updatedBy"] = row.Entry?.UpdatedBy ?? row.Entry?.CreatedBy;
        result["updatedAt"] = row.Entry?.UpdatedAt ?? row.Entry?.CreatedAt;
        if (definition.Slug == RegisterCatalog.AcquisitionCost) result["documents"] = row.Asset?.Source.Documents ?? [];
        return result;
    }

    /// <summary>Row keys such as "WO-1/2" arrive with their slash still encoded.</summary>
    public static string Key(string key) => key.Replace("%2F", "/", StringComparison.OrdinalIgnoreCase);

    /// <summary>Why the change is made: ?reason= or the X-A360-Reason header.</summary>
    public static string? Reason(HttpContext context)
    {
        var text = context.Request.Query["reason"].FirstOrDefault() ?? context.Request.Headers[EventReason.Header].FirstOrDefault();
        return string.IsNullOrWhiteSpace(text) ? null : text.Trim()[..Math.Min(text.Trim().Length, EventReason.MaxLength)];
    }
}
