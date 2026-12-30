using A360.Financial.Domain.Entities;

namespace A360.Financial.Api.Ledger;

/// <summary>Which records a request may use.</summary>
/// <param name="Site">Id or name of the site chosen on the screen.</param>
/// <param name="AllowedSites">The caller's sites; null = no limit.</param>
public sealed record LedgerScope(string? ClientId, string? Site = null, IReadOnlyList<string>? AllowedSites = null, IReadOnlyList<string>? AllowedCategories = null)
{
    public bool IsLimited => Site is not null || AllowedSites is not null || AllowedCategories is not null;

    public bool Covers(string? siteId, string? siteName, string? category) =>
        (Site is null || Same(Site, siteId) || Same(Site, siteName))
        && (AllowedSites is null || AllowedSites.Any(s => Same(s, siteId) || Same(s, siteName)))
        && (AllowedCategories is null || AllowedCategories.Any(c => Same(c, category)));

    private static bool Same(string a, string? b) => b is not null && a.Trim().Equals(b.Trim(), StringComparison.OrdinalIgnoreCase);
}

/// <summary>From (included) to Before (excluded), UTC. Null = open.</summary>
public sealed record LedgerPeriod(DateTime? From, DateTime? Before, string Label)
{
    public bool Contains(DateTime? date) => date is { } at ? (From is null || at >= From) && (Before is null || at < Before) : From is null && Before is null;
}

public sealed record Unconverted(string Currency, int Count);

/// <summary>Currency, exchange rates and the other rates in force.</summary>
public sealed class LedgerRates(FinancialSettings settings, string defaultCurrency)
{
    private readonly Dictionary<string, int> _unconverted = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, decimal> _exchange = new(settings.ExchangeRates, StringComparer.OrdinalIgnoreCase);

    public string Currency { get; } = (string.IsNullOrWhiteSpace(settings.Currency) ? defaultCurrency : settings.Currency).Trim().ToUpperInvariant();

    public IReadOnlyDictionary<string, decimal> Energy { get; } = new Dictionary<string, decimal>(settings.EnergyRates, StringComparer.OrdinalIgnoreCase);

    public IReadOnlyDictionary<string, decimal> Emissions { get; } = new Dictionary<string, decimal>(settings.EmissionFactors, StringComparer.OrdinalIgnoreCase);

    public IReadOnlyDictionary<string, decimal> DowntimePerHour { get; } = new Dictionary<string, decimal>(settings.DowntimeCostPerHour, StringComparer.OrdinalIgnoreCase);

    public decimal OpexGrowth => settings.OpexGrowthPercent;

    public decimal ReplacementUplift => settings.ReplacementUpliftPercent;

    /// <summary>Amounts left out because their currency has no exchange rate.</summary>
    public IReadOnlyList<Unconverted> Unconverted => _unconverted.Select(x => new Unconverted(x.Key, x.Value)).OrderBy(x => x.Currency).ToList();

    /// <summary>1 for the reporting currency; null when there is no rate.</summary>
    public decimal? RateOf(string? currency) =>
        string.IsNullOrWhiteSpace(currency) || currency.Trim().Equals(Currency, StringComparison.OrdinalIgnoreCase) ? 1 : _exchange.TryGetValue(currency.Trim(), out var rate) ? rate : null;

    /// <summary>The amount in the reporting currency; null when there is no rate. Amounts without a currency are in the reporting currency.</summary>
    public decimal? Convert(decimal? amount, string? currency)
    {
        if (amount is null || string.IsNullOrWhiteSpace(currency) || currency.Trim().Equals(Currency, StringComparison.OrdinalIgnoreCase)) return amount;
        var code = currency.Trim().ToUpperInvariant();
        if (_exchange.TryGetValue(code, out var rate)) return Math.Round(amount.Value * rate, 2, MidpointRounding.AwayFromZero);
        _unconverted[code] = _unconverted.GetValueOrDefault(code) + 1;
        return null;
    }
}
