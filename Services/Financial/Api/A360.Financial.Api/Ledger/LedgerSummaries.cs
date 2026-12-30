using A360.Financial.Api.Registers;
using static A360.Financial.Api.Ledger.FinancialLedger;
using static A360.Financial.Api.Registers.RegisterCatalog;

namespace A360.Financial.Api.Ledger;

public sealed record NamedAmount(string Name, decimal? Amount, int Count = 0);

public sealed record CategoryBook(string Category, decimal Cost, decimal Accumulated, decimal NetBookValue, decimal? PercentDepreciated);

public sealed record MonthCosts(
    string Month, decimal Maintenance, decimal Parts, decimal PartsQuantity, decimal Labor, decimal LaborHours, decimal Energy, decimal EnergyUnits, decimal Downtime,
    decimal DowntimeHours, decimal Capex, decimal Opex, decimal Total);

/// <summary>
/// Running and capital costs, each counted once: Maintenance is only what isn't parts or labour. An amount is null when there are records but no
/// rate to cost them with; it is then left out of Opex and Tco.
/// </summary>
public sealed record CostTotals(
    decimal Maintenance, decimal? Parts, decimal? Labor, decimal? Energy, decimal? Downtime, decimal Opex, decimal Capex, decimal Tco, decimal? OpexPercent);

/// <summary>The key figures and charts of each screen, from the same rows its table shows.</summary>
public static class LedgerSummaries
{
    private const string Uncategorized = "Uncategorized";

    public static object Build(FinancialLedger ledger, string slug, int? year) => slug switch
    {
        AccumulatedDepreciation or NetBookValue => Books(ledger),
        DepreciationMethod => Books(ledger),
        AcquisitionCost => Acquisition(ledger),
        InstallationCost => Installation(ledger),
        Capitalization => Capital(ledger),
        MaintenanceCost => Maintenance(ledger),
        SparePartsCosts or PartConsumptions => Parts(ledger),
        LaborCost => Labor(ledger),
        EnergyCost or EnergyReadings => Energy(ledger),
        DowntimeCost => Downtime(ledger),
        DisposalValue => Disposal(ledger),
        DisposalGainLoss => GainLoss(ledger),
        Revaluation => Revaluations(ledger),
        Impairment => Impairments(ledger),
        Tco or RegisterCatalog.Reports => Costs(ledger),
        ReplacementPlanning => Replacement(ledger, year),
        Budget or OpexBudgets => BudgetPlan(ledger, year ?? ledger.Now.Year + 1),
        _ => new { }
    };

    private static decimal Sum(IEnumerable<FinancialRow> rows, string field) => rows.Sum(r => r.Number(field) ?? 0);

    private static decimal? Total(IEnumerable<FinancialRow> rows, string field) => SumOrNull(rows.Select(r => r.Number(field)));

    private static List<NamedAmount> By(IEnumerable<FinancialRow> rows, string field, string amount) =>
        rows.GroupBy(r => r.Text(field) ?? Uncategorized, StringComparer.OrdinalIgnoreCase)
            .Select(g => new NamedAmount(g.Key, Total(g, amount), g.Count())).OrderByDescending(x => x.Amount ?? 0).ThenBy(x => x.Name).ToList();

    private static decimal? Average(decimal? total, decimal count) => total is null || count == 0 ? null : Round(total / count);

    // ----- assets

    private static object Books(FinancialLedger ledger)
    {
        // A disposed asset is no longer on the books; its row stays in the table for reference.
        var held = ledger.Assets.Where(a => ledger.HeldAt(a, ledger.AsOf)).ToList();
        var books = held.Select(a => ledger.BookAt(a, ledger.AsOf)).ToList();
        var valued = books.Where(b => b.Cost is not null).ToList();
        var (cost, accumulated) = (valued.Sum(b => b.Cost!.Value), valued.Sum(b => b.Accumulated));
        var (net, gross) = (valued.Sum(b => b.NetBookValue!.Value), cost + valued.Sum(b => b.Revaluation));
        var yearStart = new DateTime(ledger.AsOf.Year, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        return new
        {
            ledger.AsOf,
            Assets = valued.Count,
            Cost = cost,
            AccumulatedDepreciation = accumulated,
            Revaluation = valued.Sum(b => b.Revaluation),
            ImpairmentLoss = valued.Sum(b => b.Impairment),
            RevaluationReserve = valued.Sum(b => b.Reserve),
            NetBookValue = net,
            PercentDepreciated = Percent(accumulated, gross),
            NetBookValuePercent = Percent(net, gross),
            DepreciationThisYear = valued.Sum(b => Math.Max(0, b.Accumulated - ledger.BookAt(b.Asset, yearStart).Accumulated)),
            AssetsAtCost = valued.Count(b => b.AtCost),
            AssetsWithoutCost = books.Count - valued.Count,
            Categories = valued.GroupBy(b => b.Asset.Source.Category ?? Uncategorized, StringComparer.OrdinalIgnoreCase).Select(g =>
            {
                var (c, a) = (g.Sum(b => b.Cost!.Value), g.Sum(b => b.Accumulated));
                return new CategoryBook(g.Key, c, a, g.Sum(b => b.NetBookValue!.Value), Percent(a, c + g.Sum(b => b.Revaluation)));
            }).OrderByDescending(c => c.Cost).ToList(),
            Years = ledger.BookYears()
        };
    }

    private static object Acquisition(FinancialLedger ledger)
    {
        var rows = ledger.InPeriod(AcquisitionCost);
        var recent = rows.Where(r => r.Date("acquisitionDate") >= ledger.Now.Date.AddYears(-2)).ToList();
        var total = Total(rows, "cost");
        return new
        {
            Assets = rows.Count, TotalCost = total, AverageCost = Average(total, rows.Count(r => r.Number("cost") is not null)), Last24Months = Sum(recent, "cost"),
            CapexLast24Months = Sum(recent.Where(r => r.Text("status") == "Capitalized"), "cost"),
            NonCapexLast24Months = Sum(recent.Where(r => r.Text("status") != "Capitalized"), "cost"), ByCategory = By(rows, "category", "cost")
        };
    }

    private static object Installation(FinancialLedger ledger)
    {
        var rows = ledger.InPeriod(InstallationCost);
        var total = Total(rows, "cost");
        int Count(string status) => rows.Count(r => r.Text("status") == status);
        return new
        {
            Installations = rows.Count, TotalCost = total, AverageCost = Average(total, rows.Count),
            Last24Months = Sum(rows.Where(r => r.Date("startDate") >= ledger.Now.Date.AddYears(-2)), "cost"),
            Completed = Count("Completed"), InProgress = Count("In Progress"), Delayed = Count("Delayed"), Scheduled = Count("Scheduled")
        };
    }

    private static object Capital(FinancialLedger ledger)
    {
        var rows = ledger.InPeriod(Capitalization);
        var done = rows.Where(r => r.Text("status") == "Capitalized").ToList();
        var (recent, before) = (ledger.Now.Date.AddYears(-2), ledger.Now.Date.AddYears(-4));
        var last = Sum(done.Where(r => r.Date("capDate") >= recent), "capitalized");
        var previous = Sum(done.Where(r => r.Date("capDate") >= before && r.Date("capDate") < recent), "capitalized");
        var total = Total(done, "capitalized");
        return new
        {
            Capitalized = done.Count, NotCapitalized = rows.Count - done.Count, TotalValue = total, AverageValue = Average(total, done.Count), Last24Months = last,
            Previous24Months = previous, ChangePercent = Percent(last - previous, previous)
        };
    }

    // ----- running costs

    private static List<(string Label, LedgerPeriod Period)> Months(FinancialLedger ledger, params DateTime?[] dates)
    {
        // An open period starts with the first record; at most ten years are drawn.
        var before = ledger.Period.Before ?? ledger.Now;
        var from = ledger.Period.From ?? dates.Min() ?? before.AddMonths(-11);
        if (from < before.AddYears(-10)) from = before.AddYears(-10);
        var result = new List<(string, LedgerPeriod)>();
        for (var month = new DateTime(from.Year, from.Month, 1, 0, 0, 0, DateTimeKind.Utc); month < before; month = month.AddMonths(1))
        {
            result.Add((month.ToString("yyyy-MM"), new LedgerPeriod(month, month.AddMonths(1), string.Empty)));
        }

        return result;
    }

    private static List<MonthCosts> Monthly(FinancialLedger ledger)
    {
        var maintenance = ledger.OtherMaintenance();
        var parts = ledger.InPeriod(PartConsumptions);
        var labor = ledger.InPeriod(LaborCost);
        var energy = ledger.InPeriod(EnergyReadings);
        var downtime = ledger.InPeriod(DowntimeCost);
        var bought = ledger.InPeriod(AcquisitionCost);
        DateTime? First(IEnumerable<FinancialRow> rows, string field) => rows.Min(r => r.Date(field));
        return Months(ledger, maintenance.Min(x => x.Row.Date("date")), First(parts, "date"), First(labor, "date"), First(energy, "date"), First(downtime, "startTime"), First(bought, "acquisitionDate"))
            .Select(m =>
            {
                List<FinancialRow> In(IEnumerable<FinancialRow> rows, string date) => rows.Where(r => m.Period.Contains(r.Date(date))).ToList();
                var (p, l, e, d) = (In(parts, "date"), In(labor, "date"), In(energy, "date"), In(downtime, "startTime"));
                var other = maintenance.Where(x => m.Period.Contains(x.Row.Date("date"))).Sum(x => x.Amount);
                var capex = Sum(In(bought, "acquisitionDate"), "cost");
                var opex = other + Sum(p, "totalCost") + Sum(l, "laborCost") + Sum(e, "energyCost") + Sum(d, "downtimeCost");
                return new MonthCosts(m.Label, other, Sum(p, "totalCost"), Sum(p, "qtyConsumed"), Sum(l, "laborCost"), Sum(l, "hours"), Sum(e, "energyCost"),
                    Sum(e.Where(IsElectric), "consumption"), Sum(d, "downtimeCost"), Sum(d, "downtime"), capex, opex, opex + capex);
            }).ToList();
    }

    private static bool IsElectric(FinancialRow row) => UnitOf(row.Text("energySource")) == "kWh";

    public static CostTotals Totals(FinancialLedger ledger)
    {
        var maintenance = ledger.OtherMaintenance().Sum(x => x.Amount);
        var parts = Total(ledger.InPeriod(PartConsumptions), "totalCost");
        var labor = Total(ledger.InPeriod(LaborCost), "laborCost");
        var energy = Total(ledger.InPeriod(EnergyReadings), "energyCost");
        var downtime = Total(ledger.InPeriod(DowntimeCost), "downtimeCost");
        var opex = maintenance + (parts ?? 0) + (labor ?? 0) + (energy ?? 0) + (downtime ?? 0);
        var capex = Sum(ledger.Rows(Capitalization), "capitalized");
        return new CostTotals(maintenance, parts, labor, energy, downtime, opex, capex, opex + capex, Percent(opex, opex + capex));
    }

    private static object Maintenance(FinancialLedger ledger)
    {
        var rows = ledger.InPeriod(MaintenanceCost);
        var total = Sum(rows, "cost");
        var value = Sum(ledger.Rows(AcquisitionCost).Where(r => r.Asset is not { Disposed: true }), "cost");
        var assets = ledger.Assets.Count(a => !a.Disposed);
        decimal Of(string type) => Sum(rows.Where(r => r.Text("maintenanceType") == type), "cost");
        return new
        {
            TotalCost = total, Preventive = Of("Preventive"), Corrective = Of("Corrective"), ConditionBased = Of("Condition-based"),
            AveragePerAsset = Average(total, assets), AssetValue = value, PercentOfAssetValue = Percent(total, value), ByType = By(rows, "maintenanceType", "cost"),
            Monthly = Months(ledger, rows.Min(r => r.Date("date"))).Select(m => new NamedAmount(m.Label, Sum(rows.Where(r => m.Period.Contains(r.Date("date"))), "cost"))).ToList(),
            TopAssets = rows.Where(r => r.Asset is not null).GroupBy(r => r.Asset!.Key)
                .Select(g => new { AssetId = g.Key, AssetName = g.First().Asset!.Source.Name, g.First().Asset!.Source.Category, Cost = Sum(g, "cost") })
                .OrderByDescending(x => x.Cost).Take(5).ToList()
        };
    }

    private static object Parts(FinancialLedger ledger)
    {
        var uses = ledger.InPeriod(PartConsumptions);
        var parts = ledger.Rows(SparePartsCosts);
        var (consumed, stock) = (Total(uses, "totalCost"), Total(parts, "stockValue"));
        var orders = uses.Where(u => u.Text("workOrder") is not null).ToList();
        return new
        {
            TotalCost = consumed is null && stock is null ? (decimal?)null : (consumed ?? 0) + (stock ?? 0), Consumed = consumed, InStock = stock, Transactions = uses.Count,
            AveragePerWorkOrder = Average(Total(orders, "totalCost"), orders.Select(u => u.Text("workOrder")).Distinct(StringComparer.OrdinalIgnoreCase).Count()),
            AtOrBelowReorderLevel = parts.Count(p => p.Text("status") is "Low Stock" or "Out of Stock"), ByCategory = By(uses, "category", "totalCost"),
            Monthly = Monthly(ledger).Select(m => new { m.Month, Cost = m.Parts, Quantity = m.PartsQuantity }).ToList(),
            Recent = uses.OrderByDescending(u => u.Date("date")).Take(12).Select(u => new
            {
                ConsumptionId = u.Key, Date = u.Date("date"), WorkOrder = u.Text("workOrder"), AssetId = u.Asset?.Key, Asset = u.Text("assetName"), Part = u.Text("partName"),
                Quantity = u.Number("qtyConsumed"), Cost = u.Number("totalCost")
            }).ToList()
        };
    }

    private static object Labor(FinancialLedger ledger)
    {
        var rows = ledger.InPeriod(LaborCost);
        var (total, hours) = (Sum(rows, "laborCost"), Sum(rows, "hours"));
        return new
        {
            TotalCost = total, Internal = Sum(rows.Where(r => r.Text("laborType") == "Internal"), "laborCost"),
            External = Sum(rows.Where(r => r.Text("laborType") == "External"), "laborCost"), Hours = hours, AverageRate = Average(total, hours),
            PercentOfOpex = Percent(total, Totals(ledger).Opex),
            Breakdown = rows.GroupBy(r => r.Text("maintenanceType") ?? "Other").Select(g => new
            {
                Type = g.Key, Hours = Sum(g, "hours"), AverageRate = Average(Sum(g, "laborCost"), Sum(g, "hours")), Cost = Sum(g, "laborCost"), Percent = Percent(Sum(g, "laborCost"), total)
            }).OrderByDescending(x => x.Cost).ToList(),
            Monthly = Monthly(ledger).Select(m => new { m.Month, Cost = m.Labor, Hours = m.LaborHours }).ToList()
        };
    }

    private static object Energy(FinancialLedger ledger)
    {
        var readings = ledger.InPeriod(EnergyReadings);
        var rows = ledger.Rows(EnergyCost);
        var total = Total(readings, "energyCost");
        var electric = readings.Where(IsElectric).ToList();
        var units = Sum(electric, "consumption");
        // Estimated only when every source used has a factor; a partial figure would look like the whole.
        var sources = readings.GroupBy(r => r.Text("energySource") ?? string.Empty).ToList();
        decimal? emissions = sources.Count > 0 && sources.All(s => ledger.Rates.Emissions.ContainsKey(s.Key))
            ? Math.Round(sources.Sum(s => Sum(s, "consumption") * ledger.Rates.Emissions[s.Key]) / 1000, 2) : null;
        // Weighted by this year's cost, over the assets with a figure for last year.
        var compared = rows.Where(r => r.Number("vsLastYear") is not null && r.Number("energyCost") is > 0).ToList();
        return new
        {
            TotalCost = total, Consumption = units, FuelLitres = Sum(readings.Where(r => !IsElectric(r)), "consumption"), AverageUnitCost = Average(Total(electric, "energyCost"), units),
            EmissionsTonnes = emissions, PercentOfOpex = Percent(total, Totals(ledger).Opex),
            VsLastYearPercent = compared.Count == 0 ? null : (decimal?)Math.Round(compared.Sum(r => r.Number("vsLastYear")!.Value * r.Number("energyCost")!.Value) / Sum(compared, "energyCost"), 1),
            ByCategory = By(rows, "category", "energyCost"), Monthly = Monthly(ledger).Select(m => new { m.Month, Cost = m.Energy, Consumption = m.EnergyUnits }).ToList(),
            ByAsset = readings.GroupBy(r => (r.Asset!.Key, Source: r.Text("energySource"))).Select(g => new
            {
                AssetId = g.Key.Key, EnergySource = g.Key.Source, Unit = UnitOf(g.Key.Source),
                Months = g.GroupBy(r => r.Date("date")!.Value.ToString("yyyy-MM")).OrderBy(m => m.Key)
                    .Select(m => new { Month = m.Key, Consumption = Sum(m, "consumption"), Cost = Total(m, "energyCost") }).ToList()
            }).ToList()
        };
    }

    private static object Downtime(FinancialLedger ledger)
    {
        var rows = ledger.InPeriod(DowntimeCost);
        var (cost, hours) = (Total(rows, "downtimeCost"), Sum(rows, "downtime"));
        var assets = ledger.Assets.Count(a => !a.Disposed);
        var from = ledger.Period.From;
        var end = ledger.Period.Before is { } before && before < ledger.Now ? before : ledger.Now;
        var possible = from is null || end <= from ? 0 : assets * (decimal)(end - from.Value).TotalHours;
        return new
        {
            TotalCost = cost, Hours = hours, Events = rows.Count, AverageCostPerHour = Average(cost, Sum(rows.Where(r => r.Number("downtimeCost") is not null), "downtime")),
            AvailabilityPercent = possible == 0 ? null : (decimal?)Math.Round(Math.Max(0, 100 - hours / possible * 100), 1), AverageHoursPerEvent = Average(hours, rows.Count),
            EventsWithoutCost = rows.Count(r => r.Number("downtimeCost") is null), ByCause = By(rows, "cause", "downtimeCost"),
            ByCategory = rows.GroupBy(r => r.Text("category") ?? Uncategorized).Select(g => new
            {
                Category = g.Key, Events = g.Count(), Hours = Sum(g, "downtime"), Cost = Total(g, "downtimeCost"),
                AverageCostPerHour = Average(Total(g, "downtimeCost"), Sum(g.Where(r => r.Number("downtimeCost") is not null), "downtime")), Percent = Percent(Total(g, "downtimeCost"), cost)
            }).OrderByDescending(x => x.Cost ?? 0).ToList(),
            Monthly = Monthly(ledger).Select(m => new { m.Month, Cost = m.Downtime, Hours = m.DowntimeHours }).ToList()
        };
    }

    // ----- disposal, TCO and planning

    private static object Disposal(FinancialLedger ledger)
    {
        var done = ledger.InPeriod(DisposalValue).Where(r => r.Text("status") == "Completed").ToList();
        var known = done.Select(r => r.Number("gainLoss")).OfType<decimal>().ToList();
        return new
        {
            TotalValue = Total(done, "disposalValue"), TotalBookValue = Total(done, "bookValue"), Gain = known.Where(g => g > 0).Sum(), Loss = -known.Where(g => g < 0).Sum(),
            AssetsDisposed = done.Count, PercentOfAssets = Percent(done.Count, ledger.Assets.Count()), WithoutValue = done.Count - known.Count,
            ByCategory = By(done, "category", "disposalValue"),
            ByType = done.GroupBy(r => r.Text("disposalType") ?? "Other").Select(g => new
            {
                Type = g.Key, Assets = g.Count(), BookValue = Total(g, "bookValue"), DisposalValue = Total(g, "disposalValue"), GainLoss = Total(g, "gainLoss")
            }).ToList(),
            Monthly = Months(ledger, done.Min(r => r.Date("disposalDate"))).Select(m =>
            {
                var rows = done.Where(r => m.Period.Contains(r.Date("disposalDate"))).ToList();
                return new NamedAmount(m.Label, Sum(rows, "disposalValue"), rows.Count);
            }).ToList()
        };
    }

    private static object GainLoss(FinancialLedger ledger)
    {
        var all = ledger.InPeriod(DisposalGainLoss);
        var done = all.Where(r => r.Text("status") == "Completed").ToList();
        var known = done.Select(r => r.Number("netGainLoss")).OfType<decimal>().ToList();
        return new
        {
            AssetsDisposed = done.Count, InProgress = all.Count - done.Count, OriginalCost = Total(done, "originalCost"), BookValue = Total(done, "bookValue"),
            DisposalValue = Total(done, "disposalValue"), DisposalCost = Sum(done, "disposalCost"), GainLoss = Total(done, "gainLoss"), NetGainLoss = Total(done, "netGainLoss"),
            Gain = known.Where(g => g > 0).Sum(), Loss = -known.Where(g => g < 0).Sum(), AssetsWithGain = known.Count(g => g > 0), AssetsWithLoss = known.Count(g => g < 0),
            WithoutValue = done.Count - known.Count, ReserveReleased = Sum(done, "reserve"), ByCategory = By(done, "category", "netGainLoss"), ByType = By(done, "disposalType", "netGainLoss"),
            Monthly = MonthlyOf(ledger, done, "disposalDate", "netGainLoss")
        };
    }

    private static List<NamedAmount> MonthlyOf(FinancialLedger ledger, List<FinancialRow> rows, string date, string amount) =>
        Months(ledger, rows.Min(r => r.Date(date))).Select(m =>
        {
            var of = rows.Where(r => m.Period.Contains(r.Date(date))).ToList();
            return new NamedAmount(m.Label, Sum(of, amount), of.Count);
        }).ToList();

    /// <summary>Only approved ones are in the books, so only they are in the amounts.</summary>
    private static object Revaluations(FinancialLedger ledger)
    {
        var all = ledger.InPeriod(Revaluation);
        var done = all.Where(r => r.Text("status") == "Approved").ToList();
        var (before, change) = (Total(done, "carryingAmount"), Total(done, "surplus"));
        return new
        {
            Revaluations = all.Count, Approved = done.Count, Waiting = all.Count(r => r.Text("status") is "Draft" or "In Review"), Rejected = all.Count(r => r.Text("status") == "Rejected"),
            AssetsRevalued = done.Select(r => r.Asset?.Key).Distinct().Count(), CarryingAmount = before, FairValue = Total(done, "fairValue"), NetChange = change, ChangePercent = Percent(change, before),
            Surplus = done.Sum(r => Math.Max(0, r.Number("surplus") ?? 0)), Deficit = done.Sum(r => Math.Max(0, -(r.Number("surplus") ?? 0))),
            ReserveEffect = Sum(done, "reserveEffect"), ProfitLoss = Sum(done, "profitLoss"), ByCategory = By(done, "category", "surplus"), ByMethod = By(done, "valuationMethod", "surplus"),
            Monthly = MonthlyOf(ledger, done, "date", "surplus")
        };
    }

    private static object Impairments(FinancialLedger ledger)
    {
        var all = ledger.InPeriod(Impairment);
        var done = all.Where(r => r.Text("status") == "Approved").ToList();
        var lost = done.Where(r => r.Number("loss") is > 0).ToList();
        var (before, loss) = (Total(done, "carryingAmount"), Total(done, "loss"));
        return new
        {
            Tests = all.Count, Approved = done.Count, Waiting = all.Count(r => r.Text("status") is "Draft" or "In Review"), Rejected = all.Count(r => r.Text("status") == "Rejected"),
            AssetsImpaired = lost.Select(r => r.Asset?.Key).Distinct().Count(), CarryingAmount = before, RecoverableAmount = Total(done, "recoverableAmount"), ImpairmentLoss = loss,
            LossPercent = Percent(loss, before), ReserveEffect = Sum(done, "reserveEffect"), ProfitLoss = Sum(done, "profitLoss"), ByCategory = By(lost, "category", "loss"),
            ByIndicator = By(lost, "indicator", "loss"), Monthly = MonthlyOf(ledger, lost, "date", "loss")
        };
    }

    private static object Costs(FinancialLedger ledger)
    {
        var rows = ledger.Rows(Tco);
        var totals = Totals(ledger);
        var acquired = ledger.Rows(AcquisitionCost).Where(r => r.Asset is not { Disposed: true }).ToList();
        return new
        {
            Totals = totals, Assets = ledger.Assets.Count(), AveragePerAsset = Average(totals.Tco, ledger.Assets.Count()), AssetValue = Sum(acquired, "cost"),
            MaintenanceWorkOrders = Sum(ledger.InPeriod(MaintenanceCost), "cost"),
            CapexLast24Months = Sum(ledger.Rows(AcquisitionCost).Where(r => r.Date("acquisitionDate") >= ledger.Now.Date.AddYears(-2)), "cost"),
            // Costs of records without a known asset are in the totals but on no asset's row.
            NotOnAnAsset = totals.Tco - Sum(rows, "tco"), ByCategory = By(rows, "category", "tco"), Monthly = Monthly(ledger),
            TopAssets = rows.Take(5).Select(r => new { AssetId = r.Key, AssetName = r.Text("assetName"), Category = r.Text("category"), Cost = r.Number("tco") }).ToList()
        };
    }

    private static int? YearOf(string? planned) => planned is { Length: >= 4 } && int.TryParse(planned[^4..], out var year) ? year : null;

    /// <summary>The assets to replace, or only those of one year.</summary>
    public static IReadOnlyList<FinancialRow> DueIn(IReadOnlyList<FinancialRow> rows, int? year) => year is null ? rows : rows.Where(r => YearOf(r.Text("replacementYear")) == year).ToList();

    private static object Replacement(FinancialLedger ledger, int? chosen)
    {
        var all = ledger.Rows(ReplacementPlanning);
        var rows = DueIn(all, chosen);
        var fleet = ledger.Assets.Count(a => !a.Disposed);
        var approved = ledger.Rows(Budget).Where(r => r.Text("status") == "Approved").ToList();
        var ages = rows.Select(r => r.Number("age")).OfType<decimal>().ToList();
        return new
        {
            Assets = rows.Count, EstimatedCost = Total(rows, "estCost"), AverageAge = Average(ages.Sum(), ages.Count), PercentOfFleet = Percent(rows.Count, fleet),
            ByCategory = By(rows, "category", "estCost"),
            ByCondition = rows.GroupBy(r => r.Text("condition") ?? "Not assessed").Select(g => new { Condition = g.Key, Assets = g.Count(), Percent = Percent(g.Count(), rows.Count) }).ToList(),
            Years = Enumerable.Range(ledger.Now.Year + 1, 3).Select(year =>
            {
                var due = DueIn(all, year);
                var plans = approved.Where(r => YearOf(r.Text("plannedDate")) == year).ToList();
                var (cost, budget) = (Total(due, "estCost"), plans.Count == 0 ? null : Total(plans, "budget"));
                return new { Year = FiscalYear(year), Assets = due.Count, Cost = cost, ApprovedCapex = budget, Variance = budget - cost };
            }).ToList()
        };
    }

    /// <summary>
    /// CAPEX is the investments planned for the year (rejected ones left out); OPEX is its budget when there is one, else the last 12 months
    /// with the growth set for the client, marked as projected.
    /// </summary>
    private static object BudgetPlan(FinancialLedger ledger, int first)
    {
        var plans = ledger.Rows(Budget).Where(r => r.Text("status") != "Rejected").ToList();
        var budgets = ledger.Rows(OpexBudgets);
        var lastYear = new LedgerPeriod(ledger.Now.AddYears(-1), ledger.Now, string.Empty);
        var spent = OpexByCategory(ledger, lastYear);
        var categories = plans.Select(r => r.Text("category")).Concat(budgets.Select(r => r.Text("category"))).Concat(spent.Keys)
            .Select(c => c ?? Uncategorized).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();
        bool Is(FinancialRow row, string category) => (row.Text("category") ?? Uncategorized).Equals(category, StringComparison.OrdinalIgnoreCase);

        var annual = categories.Select(category => new
        {
            Category = category,
            Years = Enumerable.Range(first, 3).Select(year =>
            {
                var capex = Sum(plans.Where(r => Is(r, category) && YearOf(r.Text("plannedDate")) == year), "budget");
                var set = budgets.Where(r => Is(r, category) && r.Number("year") == year).ToList();
                var growth = (decimal)Math.Pow((double)(1 + ledger.Rates.OpexGrowth / 100), year - ledger.Now.Year);
                var opex = set.Count > 0 ? Sum(set, "amount") : Round(spent.GetValueOrDefault(category) * growth)!.Value;
                return new { Year = FiscalYear(year), Capex = capex, Opex = opex, Total = capex + opex, OpexProjected = set.Count == 0 && opex != 0 };
            }).ToList()
        }).ToList();

        var (capexTotal, opexTotal) = (annual.Sum(a => a.Years[0].Capex), annual.Sum(a => a.Years[0].Opex));
        var ofYear = plans.Where(r => YearOf(r.Text("plannedDate")) == first).ToList();
        var committed = Sum(ofYear.Where(r => r.Text("status") == "Approved"), "budget");
        var total = capexTotal + opexTotal;

        // Budget vs. actual of the current year.
        var current = budgets.Where(r => r.Number("year") == ledger.Now.Year).ToList();
        var months = Enumerable.Range(1, 12).Select(month =>
        {
            var start = new DateTime(ledger.Now.Year, month, 1, 0, 0, 0, DateTimeKind.Utc);
            var period = new LedgerPeriod(start, start.AddMonths(1), string.Empty);
            var tracked = ledger.TrackedBudgets.Where(b => period.Contains(b.Date)).ToList();
            return new
            {
                Month = start.ToString("yyyy-MM"),
                Budget = current.Count > 0 ? Round(Sum(current, "amount") / 12) : tracked.Count > 0 ? tracked.Sum(b => b.Amount) : (decimal?)null,
                Actual = start > ledger.Now ? (decimal?)null : OpexByCategory(ledger, period).Values.Sum()
            };
        }).ToList();
        return new
        {
            Year = FiscalYear(first), TotalBudget = total, Capex = capexTotal, Opex = opexTotal, Committed = committed, UtilizationPercent = Percent(committed, total),
            Remaining = total - committed, Annual = annual, Monthly = months,
            Allocation = By(ofYear, "category", "budget"),
            Utilization = ofYear.GroupBy(r => r.Text("category") ?? Uncategorized).Select(g => new
            {
                Category = g.Key, Percent = Percent(Sum(g.Where(r => r.Text("status") == "Approved"), "budget"), Sum(g, "budget"))
            }).ToList()
        };
    }

    /// <summary>Each cost once: a work order's own total already holds its parts and labour, so those are added only when they stand alone.</summary>
    private static Dictionary<string, decimal> OpexByCategory(FinancialLedger ledger, LedgerPeriod period)
    {
        var orders = ledger.Rows(MaintenanceCost).Select(r => r.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        bool Alone(string? order) => order is null || !orders.Contains(order);
        IEnumerable<(FinancialRow Row, decimal? Amount)> Of(string slug, string date, string amount) =>
            ledger.Rows(slug).Where(r => period.Contains(r.Date(date))).Select(r => (r, r.Number(amount)));
        return Of(MaintenanceCost, "date", "cost")
            .Concat(Of(PartConsumptions, "date", "totalCost").Where(x => Alone(x.Row.Text("workOrder"))))
            .Concat(Of(LaborCost, "date", "laborCost").Where(x => Alone(x.Row.Text("_order"))))
            .Concat(Of(EnergyReadings, "date", "energyCost")).Concat(Of(DowntimeCost, "startTime", "downtimeCost"))
            .GroupBy(x => x.Row.Asset?.Source.Category ?? x.Row.Text("assetCategory") ?? Uncategorized, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Amount ?? 0), StringComparer.OrdinalIgnoreCase);
    }
}
