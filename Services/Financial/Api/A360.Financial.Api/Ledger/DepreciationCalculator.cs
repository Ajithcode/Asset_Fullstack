namespace A360.Financial.Api.Ledger;

public enum DepreciationFormula { StraightLine, FixedRate, WrittenDownValue, DoubleDeclining, SumOfYears, None }

/// <param name="Problem">Why the asset can't be depreciated (it then stays at cost), or null.</param>
public sealed record DepreciationRule(string Method, DepreciationFormula Formula, double LifeYears, double SalvagePercent, double RatePercent, string Proration, string? Problem)
{
    public bool Depreciates => Formula != DepreciationFormula.None;
}

public sealed record ScheduleYear(int Year, decimal Opening, decimal Depreciation, decimal Accumulated, decimal Closing);

/// <summary>
/// What an asset is worth at a moment. Straight line, and declining balance with a yearly rate, give the same figures as the Dashboard's
/// Financial Overview; the methods the Dashboard doesn't know are worked out per year and spread over the days of the year.
/// </summary>
public static class DepreciationCalculator
{
    public const string ByMonths = "Yes (by months)";
    public const string WholeYears = "No";
    private const double DaysPerYear = 365.25;

    /// <param name="method">The method's name, e.g. "Declining Balance" or "Written Down Value (WDV)".</param>
    /// <param name="type">Its Method Type when it is one of the Depreciation Method screen, for methods with a name of their own.</param>
    public static DepreciationRule Rule(string? method, string? type, double? lifeYears, double? salvagePercent, double? ratePercent, string? proration)
    {
        var name = string.IsNullOrWhiteSpace(method) ? "Straight Line" : method.Trim();
        var salvage = Math.Clamp(salvagePercent ?? 0, 0, 100);
        var life = lifeYears is > 0 ? lifeYears.Value : 0;
        var rate = ratePercent is > 0 and <= 100 ? ratePercent.Value : 0;
        DepreciationRule Make(DepreciationFormula formula, string? problem = null) => new(name, formula, life, salvage, rate, proration ?? "Yes (by days)", problem);

        bool Has(params string[] words) => words.Any(word => name.Contains(word, StringComparison.OrdinalIgnoreCase));
        if (Has("(UOP)", "units of production") || (type == "Usage Based" && !Has("straight")))
        {
            return Make(DepreciationFormula.None, "Units of production needs the output of the asset, which isn't recorded");
        }

        if (Has("declining", "written down", "(WDV)", "reducing") && rate > 0) return Make(DepreciationFormula.FixedRate);
        if (life == 0) return Make(DepreciationFormula.None, "No useful life");
        if (Has("(DDB)", "double")) return Make(DepreciationFormula.DoubleDeclining);
        if (Has("(SYD)", "sum of")) return Make(DepreciationFormula.SumOfYears);
        if (Has("(WDV)", "written down"))
        {
            return salvage > 0 ? Make(DepreciationFormula.WrittenDownValue) : Make(DepreciationFormula.None, "Written down value needs a yearly rate or a residual value");
        }

        if (Has("declining", "straight", "(SL)", "(DB)")) return Make(DepreciationFormula.StraightLine);
        return type switch
        {
            "Accelerated" => Make(DepreciationFormula.DoubleDeclining),
            "Reducing Balance" when salvage > 0 => Make(DepreciationFormula.WrittenDownValue),
            "Reducing Balance" => Make(DepreciationFormula.None, "Reducing balance needs a yearly rate or a residual value"),
            _ => Make(DepreciationFormula.StraightLine)
        };
    }

    /// <summary>Depreciation from <paramref name="start"/> to <paramref name="at"/>.</summary>
    public static decimal Accumulated(DepreciationRule rule, decimal cost, DateTime start, DateTime at) =>
        !rule.Depreciates || cost <= 0 ? 0 : Math.Round(cost * (decimal)(1 - Remaining(rule, Elapsed(rule, start, at))), 2, MidpointRounding.AwayFromZero);

    /// <summary>One line per year of the asset's life; empty when it isn't depreciated.</summary>
    public static IReadOnlyList<ScheduleYear> Schedule(DepreciationRule rule, decimal cost, int startYear)
    {
        if (!rule.Depreciates || cost <= 0) return [];
        // A fixed rate without a useful life never ends by itself; show until the residual value or 40 years.
        var years = rule.LifeYears > 0 ? (int)Math.Min(200, Math.Ceiling(rule.LifeYears)) : 40;
        var result = new List<ScheduleYear>();
        var opening = cost;
        for (var i = 1; i <= years; i++)
        {
            var closing = Math.Round(cost * (decimal)Remaining(rule, i), 2, MidpointRounding.AwayFromZero);
            if (i > 1 && rule.LifeYears == 0 && closing == opening) break;
            result.Add(new ScheduleYear(startYear + i - 1, opening, opening - closing, cost - closing, closing));
            opening = closing;
        }

        return result;
    }

    private static double Elapsed(DepreciationRule rule, DateTime start, DateTime at)
    {
        if (at <= start) return 0;
        var months = (at.Year - start.Year) * 12 + at.Month - start.Month - (at.Day < start.Day ? 1 : 0);
        return rule.Proration switch
        {
            ByMonths => months / 12d,
            WholeYears => months / 12,
            _ => (at - start).TotalDays / DaysPerYear
        };
    }

    /// <summary>The share of the cost left after some years.</summary>
    private static double Remaining(DepreciationRule rule, double years)
    {
        var salvage = rule.SalvagePercent / 100;
        var life = rule.LifeYears;
        switch (rule.Formula)
        {
            case DepreciationFormula.StraightLine:
                return 1 - (1 - salvage) * Math.Min(1, years / life);
            case DepreciationFormula.FixedRate:
                return Math.Max(salvage, Math.Pow(1 - rule.RatePercent / 100, years));
            case DepreciationFormula.WrittenDownValue:
                return Math.Max(salvage, Math.Pow(salvage, Math.Min(1, years / life)));
        }

        // Per whole year, then evenly within the year.
        var whole = (int)Math.Floor(years);
        var from = AtYearEnd(rule, whole);
        return from - (from - AtYearEnd(rule, whole + 1)) * (years - whole);
    }

    private static double AtYearEnd(DepreciationRule rule, int year)
    {
        var salvage = rule.SalvagePercent / 100;
        var life = (int)Math.Ceiling(rule.LifeYears);
        if (year >= life) return salvage; // the last year books whatever is left
        if (rule.Formula == DepreciationFormula.SumOfYears)
        {
            var done = year * life - year * (year - 1) / 2d;
            return 1 - (1 - salvage) * done / (life * (life + 1) / 2d);
        }

        return Math.Max(salvage, Math.Pow(Math.Max(0, 1 - 2d / life), year));
    }
}
