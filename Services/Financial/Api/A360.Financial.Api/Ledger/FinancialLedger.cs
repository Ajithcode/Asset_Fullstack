using A360.Financial.Api.Registers;
using A360.Financial.Domain.Entities;
using A360.Financial.Repository.Sources;
using static A360.Financial.Api.Registers.RegisterCatalog;

namespace A360.Financial.Api.Ledger;

/// <param name="Cost">Null when the asset has no cost, or none in the reporting currency.</param>
/// <param name="Basis">How it was worked out, or why it is still at cost.</param>
public sealed record AssetBook(LedgerAsset Asset, decimal? Cost, decimal Accumulated, DateTime? Start, DepreciationRule Rule, string Basis, bool AtCost)
{
    /// <summary>Net change by approved revaluations.</summary>
    public decimal Revaluation { get; init; }

    /// <summary>Approved impairment losses.</summary>
    public decimal Impairment { get; init; }

    /// <summary>What is left in the revaluation reserve for the asset.</summary>
    public decimal Reserve { get; init; }

    /// <summary>Losses in value that went to profit or loss and weren't made up for since.</summary>
    public decimal Expensed { get; init; }

    /// <summary>Depreciation ends at this value.</summary>
    public decimal ResidualValue { get; init; }

    public decimal? NetBookValue => Cost + Revaluation - Impairment - Accumulated;
}

/// <summary>A new value for an asset. For an impairment it is the recoverable amount, which only counts when it is below the book value.</summary>
public sealed record Valuation(DateTime Date, DateTime CreatedAt, string Key, bool IsImpairment, decimal Value, double? RemainingLife) : IComparable<Valuation>
{
    public int CompareTo(Valuation? other) => other is null ? 1 : (Date, CreatedAt, Key).CompareTo((other.Date, other.CreatedAt, other.Key));
}

public sealed record BookYear(string Label, decimal Cost, decimal Accumulated, decimal NetBookValue);

/// <summary>
/// Every Financial register for one client, site and period. A register's rows are the other modules' records with the changes made in
/// Financial laid over them, plus the rows entered here; the totals, TCO and reports all read these same rows, so they agree.
/// Registers are worked out when first asked for.
/// </summary>
public sealed class FinancialLedger
{
    private readonly SourceData _source;
    private readonly ILookup<string, FinancialEntry> _entries;
    private readonly LedgerScope _scope;
    private readonly List<LedgerAsset> _assets;
    private readonly Dictionary<string, LedgerAsset> _index = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, LedgerAsset> _names;
    private readonly Dictionary<string, List<FinancialRow>> _registers = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lazy<Dictionary<string, DateTime>> _disposedOn;
    private readonly Lazy<Dictionary<string, FinancialRow>> _capital;
    private readonly Lazy<Dictionary<string, FinancialRow>> _acquired;
    private readonly Lazy<Dictionary<string, FinancialEntry>> _openings;
    private readonly Lazy<Dictionary<string, FinancialEntry>> _lives;
    private readonly Lazy<ILookup<string, Valuation>> _valuations;

    public FinancialLedger(SourceData source, IEnumerable<FinancialEntry> entries, LedgerRates rates, LedgerScope scope, LedgerPeriod period, DateTime asOf, DateTime now)
    {
        (_source, _scope, Rates, Period, AsOf, Now) = (source, scope, rates, period, asOf, now);
        var shared = source.Assets.Where(a => a.Tag is not null).GroupBy(a => a.Tag!, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1)
            .Select(g => g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        _assets = source.Assets.Select(a => new LedgerAsset(
            a, a.Tag is null || shared.Contains(a.Tag) ? a.RegistrationId : a.Tag, StatusOf(a.Status),
            string.Join(" – ", new[] { a.SiteName, a.Zone }.Where(x => x is not null)) is { Length: > 0 } location ? location : null,
            scope.Covers(a.SiteId, a.SiteName, a.Category))).ToList();
        foreach (var asset in _assets)
        {
            _index.TryAdd(asset.Source.RegistrationId, asset);
            _index.TryAdd(asset.Source.Id, asset);
        }

        foreach (var asset in _assets) _index.TryAdd(asset.Key, asset);
        _names = _assets.Where(a => a.Source.Name is not null).GroupBy(a => a.Source.Name!, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() == 1)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        // Entries follow their asset when its tag changes.
        var stored = entries.ToList();
        foreach (var entry in stored.Where(e => Get(e.Register).KeyField == "assetId"))
        {
            if (entry.AssetId is not null && _index.TryGetValue(entry.AssetId, out var asset)) entry.Key = asset.Key;
        }

        _entries = stored.ToLookup(e => e.Register, StringComparer.OrdinalIgnoreCase);
        _disposedOn = new(BuildDisposedOn);
        _capital = new(() => ByAsset(Rows(Capitalization)));
        _acquired = new(() => ByAsset(Rows(AcquisitionCost)));
        _valuations = new(BuildValuations);
        _openings = new(() => ByKey(_entries[AccumulatedDepreciation].Where(e => !e.Removed)));
        _lives = new(() => ByKey(_entries[Capitalization].Where(e => !e.Removed && e.Values.Contains("usefulLife"))));
    }

    public LedgerRates Rates { get; }

    public LedgerPeriod Period { get; }

    public DateTime AsOf { get; }

    public DateTime Now { get; }

    public IEnumerable<LedgerAsset> Assets => _assets.Where(a => a.InScope);

    /// <summary>The asset a reference means: tag, registration id, database id, "TAG – Name", or a name only one asset has.</summary>
    public LedgerAsset? FindAsset(string? reference)
    {
        if (string.IsNullOrWhiteSpace(reference)) return null;
        var text = reference.Trim();
        if (_index.TryGetValue(text, out var found) || _names.TryGetValue(text, out found)) return found;
        var cut = text.IndexOf(" – ", StringComparison.Ordinal);
        if (cut < 0) cut = text.IndexOf(" - ", StringComparison.Ordinal);
        return cut > 0 ? _index.GetValueOrDefault(text[..cut].Trim()) : null;
    }

    /// <summary>All rows of a register, whatever their date.</summary>
    public IReadOnlyList<FinancialRow> Rows(string slug)
    {
        if (_registers.TryGetValue(slug, out var rows)) return rows;
        rows = slug switch
        {
            AccumulatedDepreciation or NetBookValue => BookRows(),
            AcquisitionCost => Acquisitions(),
            InstallationCost => Installations(),
            Capitalization => Capitalizations(),
            MaintenanceCost => MaintenanceRows(),
            PartConsumptions => Consumptions(),
            SparePartsCosts => Parts(),
            LaborCost => Labor(),
            EnergyReadings => Readings(),
            EnergyCost => Energy(),
            DowntimeCost => Downtime(),
            DisposalValue => Disposals(),
            DisposalGainLoss => GainsAndLosses(),
            Revaluation or Impairment => Valuations(slug),
            Tco => TcoRows(),
            DepreciationMethod => Methods(),
            ReplacementPlanning => Replacements(),
            Budget => Plans(),
            OpexBudgets => Merge(OpexBudgets, []),
            _ => throw new ArgumentOutOfRangeException(nameof(slug), slug, "Not a register")
        };
        return _registers[slug] = rows;
    }

    /// <summary>The rows of a register dated in the period.</summary>
    public IReadOnlyList<FinancialRow> InPeriod(string slug) =>
        Get(slug).DateField is { } date ? Rows(slug).Where(r => Period.Contains(r.Date(date))).ToList() : Rows(slug);

    /// <summary>A source row that was left out of Financial here.</summary>
    public bool IsRemoved(string slug, string key) => _entries[slug].Any(e => e.Removed && e.Key.Equals(key, StringComparison.OrdinalIgnoreCase));

    // ----- merging

    private List<FinancialRow> Merge(string slug, IEnumerable<FinancialRow> sourceRows)
    {
        var definition = Get(slug);
        var entries = ByKey(_entries[slug]);
        var result = new List<FinancialRow>();
        foreach (var row in sourceRows)
        {
            FillAsset(row, definition);
            row.SourceValues = new Dictionary<string, object?>(row.Values);
            if (entries.Remove(row.Key, out var entry))
            {
                if (entry.Removed) continue;
                row.Entry = entry;
                row.Origin = RowOrigins.Adjusted;
                Apply(row, entry, definition);
                row.SourceChanged = entry.SourceValues.Any(v => !BsonValues.Same(ValueOf(v.Value, definition.Find(v.Name), entry), row.SourceValues.GetValueOrDefault(v.Name)));
            }

            result.Add(row);
        }

        // What is left was entered here. An adjustment whose source record is gone goes with it.
        foreach (var entry in entries.Values.Where(e => e.Kind == FinancialEntryKinds.Manual && !e.Removed))
        {
            var row = new FinancialRow(entry.Key, entry.AssetId is null ? null : _index.GetValueOrDefault(entry.AssetId), []) { Origin = RowOrigins.Manual, Entry = entry };
            row[definition.KeyField] = entry.Key;
            Apply(row, entry, definition);
            FillAsset(row, definition);
            result.Add(row);
        }

        return definition.Shared ? result : result.Where(InScope).ToList();
    }

    private void Apply(FinancialRow row, FinancialEntry entry, RegisterDefinition definition)
    {
        foreach (var value in entry.Values)
        {
            row[value.Name] = ValueOf(value.Value, definition.Find(value.Name), entry);
        }
    }

    private object? ValueOf(MongoDB.Bson.BsonValue stored, Field? field, FinancialEntry entry)
    {
        var value = BsonValues.FromBson(stored);
        return field?.Type == FieldType.Money && value is decimal amount ? Rates.Convert(amount, entry.Currency) : value;
    }

    /// <summary>Name, category, place and state always come from the asset register.</summary>
    private static void FillAsset(FinancialRow row, RegisterDefinition definition)
    {
        if (row.Asset is not { } asset) return;
        foreach (var field in definition.Fields)
        {
            // The asset is always shown by its present tag, whatever id the record names it by.
            if (!field.AssetOwned && field.Key != "assetId" && row[field.Key] is not null) continue;
            object? value = field.Key switch
            {
                "assetId" => asset.Key,
                "assetName" => asset.Source.Name,
                "category" when definition.Slug != PartConsumptions => asset.Source.Category,
                "assetCategory" => asset.Source.Category,
                "location" => asset.Location,
                "department" => asset.Source.Department,
                "status" when field.AssetOwned => asset.StatusLabel,
                _ => null
            };
            if (value is not null || field.AssetOwned) row[field.Key] = value;
        }
    }

    private bool InScope(FinancialRow row) => Covers(_scope, row);

    /// <summary>Whether a row may be seen: by its asset, else by the site it names itself.</summary>
    public static bool Covers(LedgerScope scope, FinancialRow row) => !scope.IsLimited || (row.Asset?.Source is { } asset
        ? scope.Covers(asset.SiteId, asset.SiteName, asset.Category)
        : scope.Covers(row.Site ?? row.Text("site") ?? row.Text("location"), null, row.Text("category")));

    private static Dictionary<string, FinancialEntry> ByKey(IEnumerable<FinancialEntry> entries) =>
        entries.GroupBy(e => e.Key, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

    private static Dictionary<string, FinancialRow> ByAsset(IEnumerable<FinancialRow> rows) =>
        rows.Where(r => r.Asset is not null).GroupBy(r => r.Asset!.Source.Id).ToDictionary(g => g.Key, g => g.First());

    // ----- purchase

    private List<FinancialRow> Acquisitions()
    {
        var capital = _entries[Capitalization].Where(e => !e.Removed && e.Values.Contains("status")).ToLookup(e => e.Key, StringComparer.OrdinalIgnoreCase);
        var rows = Merge(AcquisitionCost, _assets.Where(a => a.Source.Cost is not null || a.Source.PurchaseOrder is not null || a.Source.PurchaseDate is not null).Select(a =>
        {
            var s = a.Source;
            var byRule = s.Capitalize && s.Cost is { } cost && (s.CapitalizationThreshold is null || cost >= s.CapitalizationThreshold);
            var status = capital[a.Key].FirstOrDefault()?.Values["status"].ToString() ?? (byRule ? "Capitalized" : "Pending");
            return new FinancialRow(a.Key, a, new()
            {
                ["assetId"] = a.Key, ["poNo"] = s.PurchaseOrder, ["acquisitionDate"] = s.PurchaseDate, ["cost"] = Rates.Convert(s.Cost, s.Currency),
                ["status"] = status, ["vendor"] = s.Vendor, ["invoiceNo"] = s.Invoice
            });
        }));
        foreach (var row in rows)
        {
            row["period"] = row.Date("acquisitionDate")?.Year.ToString();
            var parts = new[] { "deliveryCost", "commissioningCost", "otherCharges" }.Select(row.Number).ToList();
            row["basePrice"] = parts.All(p => p is null) ? null : row.Number("cost") - parts.Sum(p => p ?? 0);
            // A cost entered here is in the currency of the entry.
            var currency = row.Entry?.Values.Contains("cost") == true ? row.Entry.Currency : row.Asset?.Source.Currency;
            (row["purchaseCurrency"], row["exchangeRate"]) = (currency?.Trim().ToUpperInvariant() ?? Rates.Currency, Rates.RateOf(currency));
            if (row.Asset is not { } asset || RuleOf(asset) is not { Problem: null } rule) continue;
            (row["method"], row["usefulLife"]) = (rule.Method, rule.LifeYears > 0 ? (decimal)rule.LifeYears : null);
            (row["residualPercent"], row["residualValue"]) = ((decimal)rule.SalvagePercent, Round(row.Number("cost") * (decimal)rule.SalvagePercent / 100));
        }

        return rows;
    }

    private List<FinancialRow> Installations()
    {
        var rows = Merge(InstallationCost, []);
        foreach (var row in rows)
        {
            if (row.Asset is { } asset)
            {
                row["asset"] = asset.Source.Name is { } name ? $"{asset.Key} – {name}" : asset.Key;
                row["category"] = asset.Source.Category;
            }

            var (start, end) = (row.Date("startDate"), row.Date("endDate"));
            row["period"] = start?.Year.ToString();
            row["durationDays"] = start is not null && end is not null ? (decimal)((end.Value.Date - start.Value.Date).Days + 1) : null;
        }

        return rows;
    }

    private List<FinancialRow> Capitalizations()
    {
        var installations = Rows(InstallationCost).Where(r => r.Asset is not null).ToLookup(r => r.Asset!.Source.Id);
        var rows = Merge(Capitalization, Rows(AcquisitionCost).Where(r => r.Asset is not null).Select(r =>
        {
            var (asset, installed) = (r.Asset!, installations[r.Asset!.Source.Id].OrderBy(i => i.Date("startDate")).ToList());
            return new FinancialRow(asset.Key, asset, new()
            {
                ["assetId"] = asset.Key, ["acquisition"] = r.Number("cost"), ["installation"] = installed.Sum(i => i.Number("cost") ?? 0), ["other"] = 0m,
                ["capDate"] = installed.LastOrDefault()?.Date("endDate") ?? asset.Source.InstallationDate ?? r.Date("acquisitionDate"),
                ["status"] = r.Text("status") == "Capitalized" ? "Capitalized" : "Pending", ["poNo"] = r.Text("poNo"), ["insNo"] = installed.FirstOrDefault()?.Key,
                ["usefulLife"] = (decimal?)asset.Source.LifeYears
            });
        }));
        foreach (var row in rows)
        {
            row["capitalized"] = row.Number("acquisition") + (row.Number("installation") ?? 0) + (row.Number("other") ?? 0);
            row["period"] = row.Date("capDate")?.Year.ToString();
            row["assetClass"] = row.Asset?.Source.AssetClass;
            row["glAccount"] = row.Asset?.Source.AssetGlAccount;
            row["method"] = row.Asset is { } asset ? RuleOf(asset).Method : null;
        }

        return rows;
    }

    // ----- depreciation

    private List<FinancialRow> Methods()
    {
        (string Name, string Type, string Description, string Basis)[] builtIn =
        [
            ("Straight Line (SL)", "Straight Line", "Equal depreciation over useful life.", "(Cost – Residual Value) ÷ Useful Life"),
            ("Written Down Value (WDV)", "Reducing Balance", "Higher depreciation in early years.", "Book Value × WDV Rate"),
            ("Double Declining Balance (DDB)", "Accelerated", "Accelerated method (2 × SL rate).", "Book Value × (2 ÷ Useful Life)"),
            ("Sum of Years' Digits (SYD)", "Accelerated", "Depreciation based on SYD formula.", "(Cost – Residual Value) × Remaining Life ÷ SYD"),
            ("Units of Production (UOP)", "Usage Based", "Based on actual usage/output.", "(Cost – Residual Value) × Units Used ÷ Total Units"),
            ("Declining Balance (DB)", "Reducing Balance", "Fixed % on reducing book value.", "Book Value × Fixed Rate")
        ];
        var rows = Merge(DepreciationMethod, builtIn.Select(m => new FinancialRow(m.Name, null, new()
        {
            ["name"] = m.Name, ["type"] = m.Type, ["description"] = m.Description, ["status"] = "Active", ["basis"] = m.Basis,
            ["applicability"] = "All Depreciable Assets", ["defaultLife"] = "As per Asset Type", ["residual"] = null, ["proration"] = "Yes (by days)"
        })));
        foreach (var row in rows) row["assets"] = (decimal)Assets.Count(a => ReferenceEquals(MethodRow(rows, a.Source.DepreciationMethod), row));
        return rows;
    }

    private static FinancialRow? MethodRow(IEnumerable<FinancialRow> methods, string? name)
    {
        var wanted = string.IsNullOrWhiteSpace(name) ? "Straight Line" : name.Trim();
        return methods.FirstOrDefault(m => Names(m.Key).Contains(wanted, StringComparer.OrdinalIgnoreCase));

        // "Straight Line (SL)" is also "Straight Line" and "SL".
        static IEnumerable<string> Names(string full)
        {
            yield return full;
            var open = full.LastIndexOf('(');
            if (open <= 0 || !full.EndsWith(')')) yield break;
            yield return full[..open].Trim();
            yield return full[(open + 1)..^1].Trim();
        }
    }

    public DepreciationRule RuleOf(LedgerAsset asset, string? method = null)
    {
        var row = MethodRow(Rows(DepreciationMethod), method ?? asset.Source.DepreciationMethod);
        var life = _lives.Value.GetValueOrDefault(asset.Key) is { } entry
            ? (double?)(BsonValues.FromBson(entry.Values["usefulLife"]) as decimal?) ?? asset.Source.LifeYears
            : asset.Source.LifeYears;
        return DepreciationCalculator.Rule(
            method ?? asset.Source.DepreciationMethod ?? row?.Key, row?.Text("type"), life, asset.Source.SalvagePercent ?? (double?)row?.Number("residual"),
            asset.Source.RatePercent, row?.Text("proration"));
    }

    /// <summary>
    /// What the asset is worth at a moment; depreciation stops when it is disposed of. Approved revaluations and impairments set a new value on
    /// their date, and what is left of the depreciation is spread over it from then on.
    /// </summary>
    /// <param name="limit">Leaves out this valuation and the later ones: the value just before it.</param>
    public AssetBook BookAt(LedgerAsset asset, DateTime at, Valuation? limit = null)
    {
        var capital = _capital.Value.GetValueOrDefault(asset.Source.Id);
        var acquired = _acquired.Value.GetValueOrDefault(asset.Source.Id);
        var capitalized = capital?.Text("status") == "Capitalized";
        var cost = capitalized ? capital!.Number("capitalized") : acquired?.Number("cost");
        // Runs from the purchase, unless Finance set a capitalization date.
        var start = capitalized && capital!.Entry?.Values.Contains("capDate") == true ? capital.Date("capDate") : acquired?.Date("acquisitionDate");
        var rule = RuleOf(asset);
        var until = _disposedOn.Value.TryGetValue(asset.Source.Id, out var disposed) && disposed < at ? disposed : at;
        var basis = rule.Problem is { } problem ? $"At cost: {problem}" : start is null ? "At cost: No purchase date" : rule.Method;
        var atCost = !rule.Depreciates || start is null;
        if (cost is not { } gross) return new AssetBook(asset, null, 0, start, rule, basis, atCost);

        var floor = gross * (decimal)(rule.SalvagePercent / 100);
        Func<DateTime, decimal> value = moment => gross - (start is { } s ? DepreciationCalculator.Accumulated(rule, gross, s, moment) : 0);
        decimal revaluation = 0, impairment = 0, reserve = 0, expensed = 0;

        void Restart(DateTime since, decimal to, Func<DateTime, decimal> curve) => value = moment => moment <= since ? to : curve(moment);

        var opening = OpeningOf(asset);
        void Open(DateTime since, decimal balance)
        {
            // Depreciation goes on as before, from another balance.
            var (previous, before, to) = (value, value(since), gross + revaluation - impairment - balance);
            var least = Math.Min(to, floor);
            Restart(since, to, moment => Math.Max(least, to - (before - previous(moment))));
            (basis, atCost) = ($"Opening balance of {since:yyyy-MM-dd}" + (rule.Depreciates ? $", then {rule.Method}" : string.Empty), false);
        }

        foreach (var valuation in _valuations.Value[asset.Source.Id])
        {
            if (valuation.Date > until || (limit is not null && valuation.CompareTo(limit) >= 0)) break;
            if (opening is { } first && first.Since <= valuation.Date)
            {
                Open(first.Since, first.Balance);
                opening = null;
            }

            var (previous, before, to) = (value, value(valuation.Date), valuation.Value);
            if (valuation.IsImpairment && to >= before) continue; // tested, nothing lost
            if (valuation.IsImpairment) impairment += before - to;
            else revaluation += to - before;
            var toReserve = ReserveShare(to - before, reserve, expensed);
            reserve += toReserve;
            expensed -= to - before - toReserve;

            var (since, oldFloor, newFloor) = (valuation.Date, floor, Math.Min(floor, to));
            if (valuation.RemainingLife is { } life)
            {
                // A rate has no end and some methods can't be calculated; a remaining life can always be spread evenly.
                var formula = rule.Formula is DepreciationFormula.FixedRate or DepreciationFormula.None ? DepreciationFormula.StraightLine : rule.Formula;
                var remaining = rule with { Formula = formula, LifeYears = life, SalvagePercent = to > 0 ? (double)(newFloor / to * 100) : 0, Problem = null };
                Restart(since, to, moment => to - DepreciationCalculator.Accumulated(remaining, to, since, moment));
                atCost = false;
            }
            else if (before > oldFloor)
            {
                var ratio = (to - newFloor) / (before - oldFloor);
                Restart(since, to, moment => Math.Round(newFloor + Math.Max(0, previous(moment) - oldFloor) * ratio, 2, MidpointRounding.AwayFromZero));
            }
            else Restart(since, to, _ => to); // was fully depreciated and got no new life

            floor = newFloor;
            basis = $"{(valuation.IsImpairment ? "Impaired" : "Revalued")} on {since:yyyy-MM-dd}" + (atCost ? string.Empty : $", then {rule.Method}");
        }

        if (opening is { } last && last.Since <= until) Open(last.Since, last.Balance);
        return new AssetBook(asset, gross, gross + revaluation - impairment - value(until), start, rule, basis, atCost)
        {
            Revaluation = revaluation, Impairment = impairment, Reserve = reserve, Expensed = expensed, ResidualValue = floor
        };
    }

    private (DateTime Since, decimal Balance)? OpeningOf(LedgerAsset asset) =>
        _openings.Value.GetValueOrDefault(asset.Key) is { } opening && opening.Values.Contains("accumDep")
        && Rates.Convert(BsonValues.FromBson(opening.Values["accumDep"]) as decimal?, opening.Currency) is { } balance
        && BsonValues.FromBson(opening.Values.GetValue("asOf", MongoDB.Bson.BsonNull.Value)) is DateTime since ? (since, balance) : null;

    /// <summary>
    /// The part of a change in value that goes to the revaluation reserve; the rest is profit or loss. A gain first makes up for losses expensed
    /// earlier; a loss first uses up the asset's reserve.
    /// </summary>
    private static decimal ReserveShare(decimal change, decimal reserve, decimal expensed) =>
        change >= 0 ? Math.Max(0, change - expensed) : -Math.Min(-change, reserve);

    private ILookup<string, Valuation> BuildValuations() =>
        _entries[Revaluation].Concat(_entries[Impairment]).Where(e => !e.Removed && e.Values.GetValue("status", "").ToString() == "Approved")
            .Select(e => (Asset: FindAsset(e.AssetId), Valuation: ValuationOf(e.Register, e.Key, e.CreatedAt, name => ValueOf(e.Values.GetValue(name, MongoDB.Bson.BsonNull.Value), Get(e.Register).Find(name), e))))
            .Where(x => x.Asset is not null && x.Valuation is not null).OrderBy(x => x.Valuation).ToLookup(x => x.Asset!.Source.Id, x => x.Valuation!);

    /// <summary>What a revaluation or impairment row sets; null while its date or value is missing.</summary>
    public static Valuation? ValuationOf(string register, string key, DateTime? createdAt, Func<string, object?> value)
    {
        var impaired = register == Impairment;
        // The recoverable amount is the higher of selling the asset and keeping it.
        var amount = impaired ? new[] { value("fairValueLessCosts") as decimal?, value("valueInUse") as decimal? }.Max() : value("fairValue") as decimal?;
        return amount is { } to && value("date") is DateTime date ? new Valuation(date, createdAt ?? DateTime.MaxValue, key, impaired, to, (double?)(value("remainingLife") as decimal?)) : null;
    }

    private List<FinancialRow> Valuations(string slug)
    {
        var rows = Merge(slug, []);
        foreach (var row in rows)
        {
            var decided = row.Entry!.History.LastOrDefault(h => h.To.GetValue("status", "").ToString() is "Approved" or "Rejected");
            if (row.Text("status") is "Approved" or "Rejected") (row["decidedBy"], row["decidedOn"]) = (decided?.By, decided?.At);
            if (row.Asset is null || ValuationOf(slug, row.Key, row.Entry.CreatedAt, name => row[name]) is not { } valuation) continue;
            var book = BookAt(row.Asset, valuation.Date, valuation);
            if (book.NetBookValue is not { } carrying) continue;
            var change = slug == Impairment ? Math.Min(0, valuation.Value - carrying) : valuation.Value - carrying;
            var toReserve = ReserveShare(change, book.Reserve, book.Expensed);
            (row["carryingAmount"], row["reserveEffect"], row["profitLoss"]) = (carrying, toReserve, change - toReserve);
            if (slug == Impairment) (row["recoverableAmount"], row["loss"]) = (valuation.Value, -change);
            else (row["surplus"], row["changePct"]) = (change, Percent(change, carrying));
        }

        return rows;
    }

    /// <summary>Owned at the moment: bought by then and not yet disposed of.</summary>
    public bool HeldAt(LedgerAsset asset, DateTime at)
    {
        if (_acquired.Value.GetValueOrDefault(asset.Source.Id)?.Date("acquisitionDate") > at) return false;
        return _disposedOn.Value.TryGetValue(asset.Source.Id, out var disposed) ? disposed > at : !asset.Disposed;
    }

    private List<FinancialRow> BookRows()
    {
        var rows = new List<FinancialRow>();
        foreach (var asset in Assets.Where(a => _acquired.Value.GetValueOrDefault(a.Source.Id) is { } r && !(r.Date("acquisitionDate") > AsOf)))
        {
            var book = BookAt(asset, AsOf);
            if (book.Cost is not { } cost) continue;
            var opening = _openings.Value.GetValueOrDefault(asset.Key);
            var gross = cost + book.Revaluation;
            var row = new FinancialRow(asset.Key, asset, new()
            {
                ["assetId"] = asset.Key, ["capitalizedCost"] = cost, ["accumDep"] = book.Accumulated, ["nbv"] = book.NetBookValue,
                ["revaluation"] = book.Revaluation, ["impairment"] = book.Impairment,
                ["pctDep"] = Percent(book.Accumulated, gross), ["nbvPct"] = Percent(book.NetBookValue, gross), ["method"] = book.Rule.Method,
                ["usefulLife"] = book.Rule.LifeYears > 0 ? (decimal)book.Rule.LifeYears : null, ["startDate"] = book.Start,
                ["asOf"] = opening is null ? null : BsonValues.FromBson(opening.Values.GetValue("asOf", MongoDB.Bson.BsonNull.Value)), ["basis"] = book.Basis
            })
            { Entry = opening, Origin = opening is null ? RowOrigins.Source : RowOrigins.Adjusted };
            FillAsset(row, Get(AccumulatedDepreciation));
            row.SourceValues = new Dictionary<string, object?>(row.Values);
            rows.Add(row);
        }

        return rows;
    }

    /// <summary>The books at the last five year-ends, the current year up to the as-of date. Assets no longer owned are left out.</summary>
    public IReadOnlyList<BookYear> BookYears()
    {
        var years = new List<BookYear>();
        for (var year = AsOf.Year - 4; year <= AsOf.Year; year++)
        {
            var at = year == AsOf.Year ? AsOf : new DateTime(year + 1, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddTicks(-1);
            var books = Assets.Where(a => HeldAt(a, at)).Select(a => BookAt(a, at)).Where(b => b.Cost is not null).ToList();
            var (cost, accumulated) = (books.Sum(b => b.Cost!.Value), books.Sum(b => b.Accumulated));
            years.Add(new BookYear(year == AsOf.Year ? $"{year} (YTD)" : $"{year}", cost, accumulated, books.Sum(b => b.NetBookValue!.Value)));
        }

        return years;
    }

    // ----- running costs

    private const string OrderField = "_order";

    private List<FinancialRow> Consumptions()
    {
        var fromOrders = _source.WorkOrders.SelectMany(w => w.Parts.Select((p, i) => new FinancialRow($"{w.Number}/P{i + 1}", FindAsset(w.AssetId), new()
        {
            ["consumptionId"] = $"{w.Number}/P{i + 1}", ["date"] = w.Date, ["workOrder"] = w.Number, ["assetName"] = w.AssetName, ["partNo"] = p.Number ?? p.Name,
            ["partName"] = p.Name, ["qtyConsumed"] = p.Quantity, ["unitCost"] = p.UnitCost
        })
        { Site = w.Site }));
        var fromStock = _source.StockUses.Select(u => new FinancialRow(u.Number, FindAsset(u.AssetId), new()
        {
            ["consumptionId"] = u.Number, ["date"] = u.Date, ["partNo"] = u.PartNumber ?? u.PartName, ["partName"] = u.PartName, ["qtyConsumed"] = u.Quantity,
            ["unitCost"] = u.Quantity == 0 ? 0 : Round(u.Cost / u.Quantity)
        }));
        var rows = Merge(PartConsumptions, fromOrders.Concat(fromStock).DistinctBy(r => r.Key, StringComparer.OrdinalIgnoreCase));
        var stock = StockIndex();
        foreach (var row in rows)
        {
            row["category"] ??= row.Text("partNo") is { } part ? stock.GetValueOrDefault(part)?.Category : null;
            row["totalCost"] = Round(row.Number("qtyConsumed") * row.Number("unitCost"));
        }

        return rows;
    }

    private Dictionary<string, SourceStockItem> StockIndex()
    {
        var index = new Dictionary<string, SourceStockItem>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in _source.StockItems) index.TryAdd(item.PartNumber, item);
        foreach (var item in _source.StockItems.Where(i => i.ItemCode is not null)) index.TryAdd(item.ItemCode!, item);
        return index;
    }

    /// <summary>One row per part: what was used in the period, with the stock of today. A limited view lists only the parts used in it.</summary>
    private List<FinancialRow> Parts()
    {
        var stock = StockIndex();
        var used = InPeriod(PartConsumptions).GroupBy(r => stock.GetValueOrDefault(r.Text("partNo") ?? "-")?.PartNumber ?? r.Text("partNo") ?? "-", StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
        var numbers = _scope.IsLimited ? used.Keys.ToList() : used.Keys.Union(_source.StockItems.Select(i => i.PartNumber), StringComparer.OrdinalIgnoreCase).ToList();
        return numbers.Select(number =>
        {
            var item = stock.GetValueOrDefault(number);
            var uses = used.GetValueOrDefault(number) ?? [];
            var quantity = uses.Sum(u => u.Number("qtyConsumed") ?? 0);
            var total = SumOrNull(uses.Select(u => u.Number("totalCost")));
            var itemCost = Rates.Convert(item?.UnitCost, item?.Currency);
            var category = item is null ? null : item.AssetIds.Select(FindAsset).FirstOrDefault(a => a is not null)?.Source.Category;
            return new FinancialRow(number, null, new()
            {
                ["partNo"] = number, ["partName"] = item?.Name ?? uses.FirstOrDefault()?.Text("partName"), ["category"] = item?.Category ?? uses.Select(u => u.Text("category")).FirstOrDefault(c => c is not null),
                ["unitCost"] = quantity != 0 && total is not null ? Round(total / quantity) : itemCost, ["qtyConsumed"] = quantity, ["totalCost"] = total,
                ["onHand"] = item?.OnHand, ["reorderLevel"] = item?.ReorderLevel,
                ["status"] = item is null ? null : item.OnHand <= 0 ? "Out of Stock" : item.OnHand <= item.ReorderLevel ? "Low Stock" : "In Stock",
                ["assetCategory"] = uses.Select(u => u.Text("assetCategory")).FirstOrDefault(c => c is not null) ?? category, ["preferredVendor"] = item?.Supplier,
                ["leadTime"] = item?.LeadTimeDays is { } days ? $"{days} Days" : null, ["stockValue"] = item is null ? null : Round(item.OnHand * itemCost)
            });
        }).OrderByDescending(r => r.Number("totalCost") ?? 0).ThenBy(r => r.Key, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private List<FinancialRow> Labor()
    {
        var orders = _source.WorkOrders.GroupBy(w => w.Number, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var rows = Merge(LaborCost, _source.WorkOrders.SelectMany(w => w.Labour.Select((l, i) =>
        {
            var key = i == 0 ? w.Number : $"{w.Number}/{i + 1}"; // a work order's further labour lines
            var external = w.Vendor is not null || l.Role is { } role && new[] { "contract", "external", "vendor" }.Any(word => role.Contains(word, StringComparison.OrdinalIgnoreCase));
            return new FinancialRow(key, FindAsset(w.AssetId), new()
            {
                ["workOrder"] = key, ["assetName"] = w.AssetName, ["laborType"] = external ? "External" : "Internal", ["technician"] = l.Technician, ["hours"] = l.Hours,
                ["laborRate"] = l.Rate, ["status"] = WorkStatus(w.Status), ["date"] = w.Date, ["maintenanceType"] = KindOf(w.WorkType), [OrderField] = w.Number
            })
            { Site = w.Site };
        })).DistinctBy(r => r.Key, StringComparer.OrdinalIgnoreCase));
        foreach (var row in rows)
        {
            if (row.Origin == RowOrigins.Manual)
            {
                var order = orders.GetValueOrDefault(row.Key);
                row[OrderField] = row.Key;
                row.Asset ??= order is null ? null : FindAsset(order.AssetId);
                row["maintenanceType"] ??= order is null ? null : KindOf(order.WorkType);
            }

            row["category"] = row.Asset?.Source.Category;
            row["laborCost"] = Round(row.Number("hours") * row.Number("laborRate"));
        }

        return rows;
    }

    /// <summary>One row per work order: its parts and labour as they stand in the registers above, plus its additional cost.</summary>
    private List<FinancialRow> MaintenanceRows()
    {
        var parts = CostByOrder(PartConsumptions, "workOrder", "totalCost");
        var labor = CostByOrder(LaborCost, OrderField, "laborCost");
        return Merge(MaintenanceCost, _source.WorkOrders.DistinctBy(w => w.Number, StringComparer.OrdinalIgnoreCase).Select(w => new FinancialRow(w.Number, FindAsset(w.AssetId), new()
        {
            ["workOrder"] = w.Number, ["assetId"] = w.AssetId, ["assetName"] = w.AssetName, ["maintenanceType"] = KindOf(w.WorkType),
            ["cost"] = parts.GetValueOrDefault(w.Number) + labor.GetValueOrDefault(w.Number) + w.AdditionalCost,
            ["vendor"] = w.Vendor ?? w.Technician ?? w.Team, ["date"] = w.Date, ["status"] = WorkStatus(w.Status)
        })
        { Site = w.Site }));
    }

    private Dictionary<string, decimal> CostByOrder(string slug, string order, string amount) =>
        Rows(slug).Where(r => r.Text(order) is not null).GroupBy(r => r.Text(order)!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Sum(r => r.Number(amount) ?? 0), StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The part of the maintenance cost that isn't parts or labour (contractor, rental, freight, entries made by hand). Adding this to the
    /// Spare Parts and Labor registers counts every amount once, while a work order's cost already includes its parts and labour.
    /// </summary>
    public IReadOnlyList<(FinancialRow Row, decimal Amount)> OtherMaintenance()
    {
        var parts = CostByOrder(PartConsumptions, "workOrder", "totalCost");
        var labor = CostByOrder(LaborCost, OrderField, "laborCost");
        return InPeriod(MaintenanceCost).Select(r => (r, (r.Number("cost") ?? 0) - parts.GetValueOrDefault(r.Key) - labor.GetValueOrDefault(r.Key))).ToList();
    }

    private List<FinancialRow> Readings()
    {
        var deltas = _source.Meters.GroupBy(m => (Asset: m.AssetId.ToUpperInvariant(), Meter: m.Meter.ToUpperInvariant(), m.Unit)).SelectMany(group =>
        {
            var readings = group.OrderBy(m => m.ReadAt).ToList();
            // A lower value means the meter was reset or replaced: nothing can be said about that step.
            return readings.Skip(1).Zip(readings, (current, previous) => (current, Used: current.Value - previous.Value)).Where(x => x.Used >= 0);
        });
        var rows = Merge(EnergyReadings, deltas.Select(x => new FinancialRow(x.current.Id, FindAsset(x.current.AssetId), new()
        {
            ["readingId"] = x.current.Id, ["assetId"] = x.current.AssetId, ["date"] = x.current.ReadAt, ["energySource"] = x.current.Unit == "kWh" ? "Electricity" : "Diesel",
            ["consumption"] = x.Used, ["meterId"] = x.current.Meter
        })).Where(r => r.Asset is not null));
        foreach (var row in rows)
        {
            row["unitCost"] ??= Rate(Rates.Energy, row.Text("energySource"));
            row["energyCost"] = Round(row.Number("consumption") * row.Number("unitCost"));
        }

        return rows;
    }

    /// <summary>One row per asset; an asset with a second energy source has a row for it too.</summary>
    private List<FinancialRow> Energy()
    {
        var before = Period.From is { } from ? new LedgerPeriod(from.AddYears(-1), (Period.Before ?? Now).AddYears(-1), string.Empty) : null;
        var past = before is null ? [] : Rows(EnergyReadings).Where(r => before.Contains(r.Date("date")))
            .GroupBy(r => (r.Asset!.Source.Id, r.Text("energySource"))).ToDictionary(g => g.Key, g => g.Sum(r => r.Number("consumption") ?? 0));
        return InPeriod(EnergyReadings).GroupBy(r => r.Asset!.Source.Id).SelectMany(asset => asset.GroupBy(r => r.Text("energySource"))
            .OrderByDescending(s => s.Sum(r => r.Number("energyCost") ?? 0)).Select((source, i) =>
            {
                var owner = source.First().Asset!;
                var used = source.Sum(r => r.Number("consumption") ?? 0);
                var cost = SumOrNull(source.Select(r => r.Number("energyCost")));
                var key = i == 0 ? owner.Key : $"{owner.Key}/{source.Key}";
                var row = new FinancialRow(key, owner, new()
                {
                    ["energySource"] = source.Key, ["consumption"] = used, ["unitCost"] = cost is null || used == 0 ? source.First().Number("unitCost") : Math.Round(cost.Value / used, 3),
                    ["energyCost"] = cost, ["vsLastYear"] = past.GetValueOrDefault((asset.Key, source.Key)) is > 0 and var then ? Math.Round((used - then) / then * 100, 1) : null,
                    ["meterId"] = source.Select(r => r.Text("meterId")).LastOrDefault(m => m is not null), ["unit"] = UnitOf(source.Key)
                });
                FillAsset(row, Get(EnergyCost));
                row["assetId"] = key;
                return row;
            })).ToList();
    }

    public static string UnitOf(string? energySource) => energySource == "Diesel" ? "L" : "kWh";

    private List<FinancialRow> Downtime()
    {
        var rows = Merge(DowntimeCost, _source.Downtime.Select(d =>
        {
            var (asset, key) = (FindAsset(d.AssetId), $"DT-{d.Id[^Math.Min(8, d.Id.Length)..].ToUpperInvariant()}");
            return new FinancialRow(key, asset, new()
            {
                ["eventId"] = key, ["assetId"] = d.AssetId, ["assetName"] = d.AssetName, ["cause"] = d.Cause, ["startTime"] = d.Start, ["endTime"] = d.End,
                ["status"] = d.End is null ? "Open" : "Closed"
            });
        }).DistinctBy(r => r.Key));
        foreach (var row in rows)
        {
            row["status"] ??= row.Date("endTime") is null ? "Open" : "Closed";
            row["costPerHour"] ??= Rate(Rates.DowntimePerHour, row.Asset?.Source.Criticality);
            // An event still open has lasted until now.
            var hours = row.Date("startTime") is { } start ? Math.Max(0, ((row.Date("endTime") ?? Now) - start).TotalHours) : 0;
            row["downtime"] = Math.Round((decimal)hours, 1, MidpointRounding.AwayFromZero);
            row["downtimeCost"] = Round(row.Number("downtime") * row.Number("costPerHour"));
        }

        return rows;
    }

    // ----- disposal and replacement

    private Dictionary<string, DateTime> BuildDisposedOn()
    {
        var result = new Dictionary<string, DateTime>();
        foreach (var request in _source.Disposals.Where(d => d.Completed && d.Date is not null).OrderBy(d => d.Date))
        {
            foreach (var line in request.Assets)
            {
                if (FindAsset(line.RegistrationId) is { } asset) result[asset.Source.Id] = request.Date!.Value;
            }
        }

        foreach (var entry in _entries[DisposalValue])
        {
            if (FindAsset(entry.AssetId ?? entry.Key) is not { } asset) continue;
            var status = entry.Values.TryGetValue("status", out var value) ? value.ToString() : null;
            if (entry.Removed || status is not null and not "Completed") result.Remove(asset.Source.Id);
            else if (entry.Values.TryGetValue("disposalDate", out var date) && BsonValues.FromBson(date) is DateTime at && (status == "Completed" || result.ContainsKey(asset.Source.Id)))
            {
                result[asset.Source.Id] = at;
            }
        }

        return result;
    }

    private List<FinancialRow> Disposals()
    {
        var lines = _source.Disposals.SelectMany(d => d.Assets.Select(a => (Request: d, Line: a, Asset: FindAsset(a.RegistrationId)))).Where(x => x.Asset is not null)
            .GroupBy(x => x.Asset!.Source.Id).Select(g => g.OrderByDescending(x => x.Request.Completed).ThenByDescending(x => x.Request.Date).First());
        var rows = Merge(DisposalValue, lines.Select(x =>
        {
            var (request, asset) = (x.Request, x.Asset!);
            // Money for several assets is shared by their estimated value, or evenly when there is none.
            var estimated = request.Assets.Sum(a => a.EstimatedValue);
            var share = estimated > 0 ? x.Line.EstimatedValue / estimated : 1m / request.Assets.Count;
            decimal? Part(decimal? amount) => Round(Rates.Convert(amount, request.Currency) * share);
            return new FinancialRow(asset.Key, asset, new()
            {
                ["assetId"] = asset.Key, ["disposalType"] = TypeOf(request.Method), ["disposalDate"] = request.Date,
                ["bookValue"] = Part(request.BookValue) ?? BookAt(asset, request.Date ?? Now).NetBookValue,
                ["disposalValue"] = request.Completed ? Part(request.Recovered) : Rates.Convert(x.Line.EstimatedValue, request.Currency),
                ["status"] = request.Completed ? "Completed" : "In Progress", ["disposalCost"] = Part(request.DisposalCost), ["requestNo"] = request.Number
            });
        }));
        foreach (var row in rows) row["gainLoss"] = row.Number("disposalValue") - row.Number("bookValue");
        return rows;

        static string? TypeOf(string? method) => method is null ? null
            : method.Contains("vendor", StringComparison.OrdinalIgnoreCase) ? "Trade-in"
            : method.Contains("sale", StringComparison.OrdinalIgnoreCase) || method.Contains("sell", StringComparison.OrdinalIgnoreCase) || method.Contains("auction", StringComparison.OrdinalIgnoreCase) ? "Sale"
            : "Scrap";
    }

    /// <summary>Each disposal of Disposal Value with how its book value came about, before and after the cost of disposing of it.</summary>
    private List<FinancialRow> GainsAndLosses() => Rows(DisposalValue).Where(r => r.Asset is not null).Select(r =>
    {
        var book = BookAt(r.Asset!, r.Date("disposalDate") ?? Now);
        var net = r.Number("gainLoss") - (r.Number("disposalCost") ?? 0);
        var row = new FinancialRow(r.Key, r.Asset, new()
        {
            ["originalCost"] = book.Cost, ["accumDep"] = book.Cost is null ? null : book.Accumulated, ["revaluation"] = book.Revaluation, ["impairment"] = book.Impairment,
            ["netGainLoss"] = net, ["result"] = net switch { null => null, > 0 => "Gain", < 0 => "Loss", _ => "Break-even" }, ["reserve"] = book.Reserve
        })
        { Entry = r.Entry, Origin = r.Origin, SourceValues = r.SourceValues, SourceChanged = r.SourceChanged };
        foreach (var field in new[] { "disposalType", "disposalDate", "bookValue", "disposalValue", "gainLoss", "disposalCost", "status", "requestNo" }) row[field] = r[field];
        FillAsset(row, Get(DisposalGainLoss));
        return row;
    }).ToList();

    public static string FiscalYear(int year) => $"FY {year}";

    /// <summary>
    /// Assets to replace within three years: in poor condition (next year), at the end of their useful life (that year), or in fair condition
    /// past half of it (in two years).
    /// </summary>
    private List<FinancialRow> Replacements()
    {
        var year = Now.Year;
        return Merge(ReplacementPlanning, Assets.Where(a => !a.Disposed && HeldAt(a, Now)).Select(a =>
        {
            var bought = _acquired.Value.GetValueOrDefault(a.Source.Id)?.Date("acquisitionDate");
            var age = bought is { } b ? Math.Max(0, (Now - b).TotalDays / 365.25) : (double?)null;
            var life = RuleOf(a).LifeYears;
            var endYear = bought is not null && life > 0 ? bought.Value.AddDays(Math.Min(life, 200) * 365.25).Year : (int?)null;
            var condition = ConditionOf(a.Source.Condition);
            var critical = Is(a.Source.Criticality, "critical", "very high");
            // Whichever comes first.
            int? due = condition == "Poor" ? year + 1
                : new[] { endYear <= year + 3 ? Math.Max(year + 1, endYear.Value) : null, condition == "Fair" && life > 0 && age >= life / 2 ? year + 2 : (int?)null }.Min();
            if (due is null) return null;
            var cost = _acquired.Value.GetValueOrDefault(a.Source.Id)?.Number("cost");
            return new FinancialRow(a.Key, a, new()
            {
                ["assetId"] = a.Key, ["age"] = age is null ? null : Math.Floor((decimal)age.Value), ["condition"] = condition, ["replacementYear"] = FiscalYear(due.Value),
                ["estCost"] = Round(cost * (1 + Rates.ReplacementUplift / 100)),
                ["priority"] = condition == "Poor" || critical ? "High" : condition == "Fair" || Is(a.Source.Criticality, "high") ? "Medium" : "Low"
            });
        }).OfType<FinancialRow>());

        static bool Is(string? value, params string[] options) => options.Contains(value?.Trim().ToLowerInvariant());
        static string? ConditionOf(string? raw) => raw?.Trim().ToLowerInvariant() switch
        {
            null or "" => null,
            "poor" or "very poor" or "critical" or "damaged" or "bad" or "failed" => "Poor",
            "fair" or "average" => "Fair",
            "excellent" or "new" => "Excellent",
            "good" or "very good" => "Good",
            _ => raw.Trim()
        };
    }

    /// <summary>Investments entered here, and a draft for every replacement of the next two years; only a person can approve one.</summary>
    private List<FinancialRow> Plans()
    {
        string[] years = [FiscalYear(Now.Year + 1), FiscalYear(Now.Year + 2)];
        return Merge(Budget, Rows(ReplacementPlanning).Where(r => years.Contains(r.Text("replacementYear"))).Select(r =>
        {
            var key = $"Replace {r.Text("assetName") ?? "asset"} ({r.Key})";
            return new FinancialRow(key, r.Asset, new()
            {
                ["project"] = key, ["category"] = r.Text("category"), ["plannedDate"] = r.Text("replacementYear"), ["budget"] = r.Number("estCost"), ["status"] = "Draft"
            });
        }));
    }

    // ----- total cost of ownership

    /// <summary>Per asset: what it cost to buy and put in place, plus its running costs in the period. Each amount is counted once.</summary>
    private List<FinancialRow> TcoRows()
    {
        static Dictionary<string, decimal> PerAsset(IEnumerable<(FinancialRow Row, decimal? Amount)> amounts) =>
            amounts.Where(x => x.Row.Asset is not null).GroupBy(x => x.Row.Asset!.Source.Id).ToDictionary(g => g.Key, g => g.Sum(x => x.Amount ?? 0));
        var maintenance = PerAsset(OtherMaintenance().Select(x => (x.Row, (decimal?)x.Amount)));
        var parts = PerAsset(InPeriod(PartConsumptions).Select(r => (r, r.Number("totalCost"))));
        var labor = PerAsset(InPeriod(LaborCost).Select(r => (r, r.Number("laborCost"))));
        var energy = PerAsset(InPeriod(EnergyReadings).Select(r => (r, r.Number("energyCost"))));
        var downtime = PerAsset(InPeriod(DowntimeCost).Select(r => (r, r.Number("downtimeCost"))));
        return Assets.Select(a =>
        {
            var id = a.Source.Id;
            var row = new FinancialRow(a.Key, a, new()
            {
                ["assetId"] = a.Key, ["capex"] = _capital.Value.GetValueOrDefault(id)?.Number("capitalized"), ["maintenance"] = maintenance.GetValueOrDefault(id),
                ["parts"] = parts.GetValueOrDefault(id), ["labor"] = labor.GetValueOrDefault(id), ["energy"] = energy.GetValueOrDefault(id), ["downtime"] = downtime.GetValueOrDefault(id)
            });
            row["tco"] = new[] { "capex", "maintenance", "parts", "labor", "energy", "downtime" }.Sum(f => row.Number(f) ?? 0);
            FillAsset(row, Get(Tco));
            return row;
        }).Where(r => r.Number("tco") != 0).OrderByDescending(r => r.Number("tco")).ToList();
    }

    public IReadOnlyList<SourceBudget> TrackedBudgets => _source.Budgets.Where(b => FindAsset(b.AssetId)?.InScope ?? !_scope.IsLimited).ToList();

    // ----- helpers

    public static decimal? Round(decimal? value) => value is { } v ? Math.Round(v, 2, MidpointRounding.AwayFromZero) : null;

    public static decimal? Percent(decimal? part, decimal? whole) => part is null || whole is null or 0 ? null : Math.Round(part.Value / whole.Value * 100, 1, MidpointRounding.AwayFromZero);

    /// <summary>0 without rows; null when there are rows but none has an amount.</summary>
    public static decimal? SumOrNull(IEnumerable<decimal?> amounts)
    {
        var list = amounts.ToList();
        return list.Count > 0 && list.All(a => a is null) ? null : list.Sum(a => a ?? 0);
    }

    private static decimal? Rate(IReadOnlyDictionary<string, decimal> rates, string? key) => key is not null && rates.TryGetValue(key, out var rate) ? rate : null;

    private static string StatusOf(string? status)
    {
        bool Has(params string[] words) => words.Any(word => status?.Contains(word, StringComparison.OrdinalIgnoreCase) == true);
        return Has("dispos", "retired", "scrapped") ? "Disposed" : Has("maint", "repair") ? "Under Maint." : "In Use";
    }

    private static string WorkStatus(string? status) => status?.Trim().ToLowerInvariant() switch
    {
        "completed" or "closed" => "Completed",
        "in progress" => "In Progress",
        _ => "Pending"
    };

    private static string? KindOf(string? workType)
    {
        bool Has(params string[] words) => words.Any(word => workType?.Contains(word, StringComparison.OrdinalIgnoreCase) == true);
        return Has("prevent", "service") ? "Preventive"
            : Has("correct", "breakdown", "emergency", "repair") ? "Corrective"
            : Has("predict", "condition", "inspect") ? "Condition-based" : workType;
    }
}
