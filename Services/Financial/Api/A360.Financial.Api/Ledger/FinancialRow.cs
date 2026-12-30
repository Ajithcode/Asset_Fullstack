using A360.Financial.Domain.Entities;
using A360.Financial.Repository.Sources;

namespace A360.Financial.Api.Ledger;

/// <summary>An asset with the labels the screens show.</summary>
/// <param name="Key">The tag; the registration id when there is no tag or several assets share it.</param>
public sealed record LedgerAsset(SourceAsset Source, string Key, string StatusLabel, string? Location, bool InScope)
{
    public bool Disposed => StatusLabel == "Disposed";
}

public static class RowOrigins
{
    public const string Source = "Source";
    public const string Adjusted = "Adjusted";
    public const string Manual = "Manual";
}

/// <summary>A register row. Amounts are in the reporting currency; null = not known.</summary>
public sealed class FinancialRow(string key, LedgerAsset? asset, Dictionary<string, object?> values)
{
    public string Key { get; } = key;

    public LedgerAsset? Asset { get; set; } = asset;

    public Dictionary<string, object?> Values { get; } = values;

    /// <summary>What the source says; null for rows entered in Financial.</summary>
    public Dictionary<string, object?>? SourceValues { get; set; }

    public string Origin { get; set; } = RowOrigins.Source;

    public FinancialEntry? Entry { get; set; }

    /// <summary>The source changed after a value was adjusted here.</summary>
    public bool SourceChanged { get; set; }

    /// <summary>Site text of a source record without a known asset.</summary>
    public string? Site { get; init; }

    public object? this[string field]
    {
        get => Values.GetValueOrDefault(field);
        set => Values[field] = value;
    }

    public decimal? Number(string field) => Values.GetValueOrDefault(field) as decimal?;

    public string? Text(string field) => Values.GetValueOrDefault(field) as string;

    public DateTime? Date(string field) => Values.GetValueOrDefault(field) as DateTime?;
}
