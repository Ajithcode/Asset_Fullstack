namespace A360.Dashboard.Api.Scope;

/// <summary>What an asset is worth at a moment.</summary>
public static class Depreciation
{
    /// <summary>
    /// Cost less depreciation since purchase, never below the salvage value. Declining balance is used when the method says so
    /// and there is a yearly rate; otherwise straight line over the useful life. AtCost is true when there is no purchase date
    /// or useful life to depreciate with.
    /// </summary>
    public static (double Value, bool AtCost) ValueAt(
        double cost, DateTime? purchased, double? lifeYears, double? salvagePercent, double? ratePercent, string? method, DateTime at)
    {
        if (purchased is not { } bought) return (cost, true);

        var years = Math.Max(0, (at - bought).TotalDays / 365.25);
        var salvage = cost * Math.Clamp(salvagePercent ?? 0, 0, 100) / 100;

        if (ratePercent is > 0 and <= 100 and var rate && method?.Contains("declining", StringComparison.OrdinalIgnoreCase) == true)
        {
            return (Math.Max(salvage, cost * Math.Pow(1 - rate / 100, years)), false);
        }

        return lifeYears is > 0 ? (cost - (cost - salvage) * Math.Min(1, years / lifeYears.Value), false) : (cost, true);
    }
}
