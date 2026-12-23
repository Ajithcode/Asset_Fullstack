using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.IntegrationEngine.Apis;

/// <summary>
/// One field copied from a source record to a target record: paths are dotted (customer.address.city; a number picks a
/// list item: lines.0.amount), with an optional transform. Used by ERP documents (platform record → ERP request) and data
/// sync jobs (system record → synced record, or synced record → system request).
/// </summary>
public sealed class IntegrationFieldMapping
{
    /// <summary>Where the value is read (not needed for <see cref="IntegrationTransforms.Constant"/>).</summary>
    [BsonElement("source")]
    public string? Source { get; set; }

    [BsonElement("target")]
    public string Target { get; set; } = null!;

    /// <summary>See <see cref="IntegrationTransforms"/>.</summary>
    [BsonElement("transform")]
    public string Transform { get; set; } = IntegrationTransforms.None;

    /// <summary>
    /// Constant: the value. Default: used when the source is empty. Date: the output format (default ISO 8601). ValueMap / CodeMap:
    /// the pairs, "In Service=ACTIVE; Retired=INACTIVE" (outside value = Asset360 value for inbound jobs; "*=…" for anything else).
    /// Formula: text with {field} in it, or a sum when it starts with "=" ("={qty} * {price}"). Lookup: another sync job's
    /// record with this key, and the field to take from it ("VENDORS.name").
    /// </summary>
    [BsonElement("value")]
    public string? Value { get; set; }

    /// <summary>An empty result makes the record fail.</summary>
    [BsonElement("required")]
    public bool Required { get; set; }
}

public static class IntegrationTransforms
{
    public const string None = "None";
    public const string Trim = "Trim";
    public const string Upper = "Upper";
    public const string Lower = "Lower";
    public const string Number = "Number";
    public const string Integer = "Integer";
    public const string Boolean = "Boolean";
    public const string Date = "Date";
    public const string Text = "Text";
    public const string Constant = "Constant";
    public const string Default = "Default";

    /// <summary>Swaps listed values; others pass as they are.</summary>
    public const string ValueMap = "ValueMap";

    /// <summary>Swaps listed codes; a code that isn't listed makes the record fail.</summary>
    public const string CodeMap = "CodeMap";

    public const string Formula = "Formula";

    public const string Lookup = "Lookup";

    public static readonly string[] All = [None, Trim, Upper, Lower, Number, Integer, Boolean, Date, Text, Constant, Default, ValueMap, CodeMap, Formula, Lookup];
}
