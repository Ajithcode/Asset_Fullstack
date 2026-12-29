using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using A360.MasterDataManagement.Api.Validation;
using A360.MasterDataManagement.Domain.ValueObjects;

namespace A360.MasterDataManagement.Api.Contracts;

/// <summary>
/// The flat fields a Master Data screen sends and reads, next to the nested sections of the same record.
/// Each one is stored in the section it belongs to, or in a field of its own when no section has it.
/// A field that is sent as null is cleared; a field that is left out keeps its stored value, so clients
/// that only know the sections cannot wipe it.
/// </summary>
public abstract record ScreenFields
{
    private readonly Dictionary<string, object?> _values = new(StringComparer.Ordinal);

    protected T? Get<T>([CallerMemberName] string name = "") =>
        _values.TryGetValue(name, out var value) ? (T?)value : default;

    protected void Set(object? value, [CallerMemberName] string name = "") => _values[name] = value;

    /// <summary>Whether the field was in the request, even as null.</summary>
    internal bool Has(string name) => _values.ContainsKey(name);

    /// <summary>Whether the request came in the screens' flat form.</summary>
    internal bool Sent => _values.Count > 0;

    /// <summary>Adds the checks of the flat fields to those of the rest of the request.</summary>
    internal Dictionary<string, string[]> CheckScreen(Dictionary<string, string[]> errors)
    {
        if (Sent)
        {
            Check(errors);
        }

        return errors;
    }

    protected virtual void Check(Dictionary<string, string[]> errors)
    {
    }

    protected static void Text(Dictionary<string, string[]> errors, string field, string? value, string label, int maxLength = 200) =>
        PeopleValidation.MaxLength(errors, field, value, label, maxLength);

    protected static void Texts(Dictionary<string, string[]> errors, string field, List<string>? values, string label) =>
        MaintenanceValidation.TextList(errors, field, values, label);

    protected static void NotNegative(Dictionary<string, string[]> errors, string field, double? value, string label) =>
        InventoryValidation.NotNegative(errors, field, value, label);

    protected static void Percent(Dictionary<string, string[]> errors, string field, double? value, string label) =>
        AssetMasterSectionValidation.Range(errors, field, value, 0, 100, label);
}

internal static class ScreenText
{
    /// <summary>A reference that only has a name; the id is looked up when the record is saved.</summary>
    public static MasterDataReference? Named(string? name, MasterDataReference? stored = null)
    {
        var text = AssetMasterText.TrimOrNull(name);

        return text is null ? null
            : stored is not null && Same(stored.Name, text) ? stored
            : new MasterDataReference { Name = text };
    }

    public static List<MasterDataReference> AllNamed(IEnumerable<string>? names, IEnumerable<MasterDataReference>? stored) =>
        AssetMasterText.CleanOptions(names)
            .Select(name => Named(name, stored?.FirstOrDefault(reference => Same(reference.Name, name)))!)
            .ToList();

    /// <summary>
    /// Takes the stored entry with this name out of the list. The screens send list rows without an id, so a row
    /// that is still there is recognised by its name and keeps its id and the details the screen does not show.
    /// </summary>
    public static T? Take<T>(List<T> stored, string? name, Func<T, string?> nameOf) where T : class
    {
        var match = stored.FirstOrDefault(entry => Same(nameOf(entry), name));

        if (match is not null)
        {
            stored.Remove(match);
        }

        return match;
    }

    public static bool Same(string? a, string? b) =>
        string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>The screens pick colours from lower-case swatches; the service stores them in upper case.</summary>
    public static string? Colour(string? stored) => stored?.ToLowerInvariant();

    public static string? StoredColour(string? value) => AssetMasterText.TrimOrNull(value)?.ToUpperInvariant();
}

/// <summary>
/// A calendar date: read from "2026-01-31" or a full date-time, written as "2026-01-31" (what a date input needs).
/// Kept at midnight UTC so storing it cannot move it to another day.
/// </summary>
public sealed class CalendarDateConverter : JsonConverter<DateTime?>
{
    public override bool HandleNull => true;

    public override DateTime? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            return null;
        }

        var text = reader.TokenType == JsonTokenType.String ? reader.GetString() : throw new JsonException("Expected a date.");

        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        return DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var date)
            ? DateTime.SpecifyKind(date.Date, DateTimeKind.Utc)
            : throw new JsonException($"'{text}' is not a date.");
    }

    public override void Write(Utf8JsonWriter writer, DateTime? value, JsonSerializerOptions options)
    {
        if (value is not { } date)
        {
            writer.WriteNullValue();
            return;
        }

        // Dates saved before were midnight local time, which is stored as a moment of the UTC day before or after.
        if (date.Kind == DateTimeKind.Utc && date.TimeOfDay != TimeSpan.Zero)
        {
            date = date.ToLocalTime();
        }

        writer.WriteStringValue(date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
    }
}

/// <summary>A list whose entries may be plain names (as the screens send them) or full objects.</summary>
public abstract class NameOrObjectListConverter<T> : JsonConverter<List<T>>
{
    protected abstract T FromName(string name);

    public override List<T> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartArray)
        {
            throw new JsonException("Expected a list.");
        }

        var list = new List<T>();

        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            if (reader.TokenType == JsonTokenType.String)
            {
                var name = reader.GetString();

                if (!string.IsNullOrWhiteSpace(name))
                {
                    list.Add(FromName(name.Trim()));
                }
            }
            else
            {
                list.Add(JsonSerializer.Deserialize<T>(ref reader, options)!);
            }
        }

        return list;
    }

    public override void Write(Utf8JsonWriter writer, List<T> value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();

        foreach (var entry in value)
        {
            JsonSerializer.Serialize(writer, entry, options);
        }

        writer.WriteEndArray();
    }
}

public sealed class SkillListConverter : NameOrObjectListConverter<PersonSkillDto>
{
    protected override PersonSkillDto FromName(string name) => new(new MasterDataReferenceDto(null, name), null, null);
}

public sealed class ReferenceListConverter : NameOrObjectListConverter<MasterDataReferenceDto>
{
    protected override MasterDataReferenceDto FromName(string name) => new(null, name);
}

public sealed class SupplierProductListConverter : NameOrObjectListConverter<SupplierProductDto>
{
    protected override SupplierProductDto FromName(string name) => new(null, null, name, null, null, null, null);
}
