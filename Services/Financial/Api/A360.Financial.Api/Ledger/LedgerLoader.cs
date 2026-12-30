using A360.Financial.Api.Registers;
using A360.Financial.Domain.Entities;
using A360.Financial.Repository.Repositories;
using A360.Financial.Repository.Sources;
using static A360.Financial.Api.Registers.RegisterCatalog;

namespace A360.Financial.Api.Ledger;

/// <summary>Reads what a screen needs and builds its ledger.</summary>
public sealed class LedgerLoader(ISourceReader sources, IFinancialEntryRepository entries, IFinancialSettingsRepository settings, IConfiguration configuration)
{
    private static readonly string[] Registers = All.Select(d => d.Slug).ToArray();

    public string DefaultCurrency => configuration["Financial:Currency"] is { Length: > 0 } currency ? currency : "INR";

    public static LedgerPeriod ThisYear(DateTime now) =>
        new(new DateTime(now.Year, 1, 1, 0, 0, 0, DateTimeKind.Utc), now.Date.AddDays(1), $"{now.Year}-01-01 to {now:yyyy-MM-dd}");

    public static readonly LedgerPeriod AllTime = new(null, null, "All");

    public async Task<FinancialLedger> LoadAsync(string slug, LedgerScope scope, LedgerPeriod? period = null, DateTime? asOf = null, CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;
        var sourceTask = sources.ReadAsync(scope.ClientId, NeedsOf(slug), cancellationToken);
        var entriesTask = entries.GetAsync(Registers, scope.ClientId, cancellationToken);
        var settingsTask = settings.GetAsync(scope.ClientId, cancellationToken);
        await Task.WhenAll(sourceTask, entriesTask, settingsTask);
        var rates = new LedgerRates(settingsTask.Result ?? new FinancialSettings(), DefaultCurrency);
        return new FinancialLedger(sourceTask.Result, entriesTask.Result, rates, scope, period ?? ThisYear(now), asOf ?? now, now);
    }

    /// <summary>Disposals decide when depreciation stops, so every screen with book values needs them.</summary>
    private static SourceNeeds NeedsOf(string slug) => slug switch
    {
        MaintenanceCost => SourceNeeds.WorkOrders | SourceNeeds.Disposals,
        SparePartsCosts or PartConsumptions => SourceNeeds.WorkOrders | SourceNeeds.Stock,
        DowntimeCost => SourceNeeds.Downtime | SourceNeeds.Disposals,
        LaborCost or EnergyCost or EnergyReadings or Tco or RegisterCatalog.Reports or Budget or OpexBudgets => SourceNeeds.All,
        _ => SourceNeeds.Disposals
    };
}
