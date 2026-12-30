namespace A360.Financial.Api.Registers;

public enum FieldType { Text, Money, Number, Int, Percent, Date, DateTime }

/// <param name="Options">The only values accepted.</param>
/// <param name="Computed">Worked out here; ignored when sent.</param>
/// <param name="AssetOwned">Kept in the asset register: filled in from there and not changed here.</param>
public sealed record Field(
    string Key, string Label, FieldType Type = FieldType.Text, bool Required = false, string[]? Options = null, bool Computed = false, bool AssetOwned = false,
    decimal Min = 0, decimal? Max = null);

/// <summary>One Financial screen's table. Field keys are the screen's column keys.</summary>
public sealed record RegisterDefinition(string Slug, string Title, string KeyField, IReadOnlyList<Field> Fields)
{
    /// <summary>The date the period applies to; null = the register is a current picture.</summary>
    public string? DateField { get; init; }

    /// <summary>The field that names the asset ("AC-001" or "AC-001 – Chiller").</summary>
    public string? AssetField { get; init; }

    /// <summary>Rows can only be entered for an asset of the register.</summary>
    public bool AssetRequired { get; init; }

    /// <summary>Prefix of generated keys (INS-2026-0001) when none is given.</summary>
    public string? KeyPrefix { get; init; }

    /// <summary>New rows are stored in this register instead (the table shows totals of it).</summary>
    public string? AddsTo { get; init; }

    /// <summary>Changes are stored in this register instead.</summary>
    public string? EditsTo { get; init; }

    /// <summary>Why rows can't be entered / changed here; null = they can.</summary>
    public string? AddRefusal { get; init; }

    public string? EditRefusal { get; init; }

    public string? RemoveRefusal { get; init; }

    /// <summary>The same for every site, e.g. depreciation methods.</summary>
    public bool Shared { get; init; }

    /// <summary>Statuses only someone with the Approve permission may set.</summary>
    public string[] DecisionStatuses { get; init; } = [];

    public IReadOnlyDictionary<string, object?> Defaults { get; init; } = new Dictionary<string, object?>();

    public Field? Find(string key) => Fields.FirstOrDefault(f => f.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
}
