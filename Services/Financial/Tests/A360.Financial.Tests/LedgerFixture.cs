using System.Text.Json;
using A360.Financial.Api.Ledger;
using A360.Financial.Domain.Entities;
using A360.Financial.Repository.Sources;

namespace A360.Financial.Tests;

/// <summary>Builds a ledger from records written in the test, at a fixed moment, so every figure can be worked out by hand.</summary>
internal static class Make
{
    public static readonly DateTime Now = Day(2026, 7, 1);

    public static readonly LedgerPeriod Year2026 = new(Day(2026, 1, 1), Day(2027, 1, 1), "2026");

    public static DateTime Day(int year, int month, int day, int hour = 0) => new(year, month, day, hour, 0, 0, DateTimeKind.Utc);

    public static SourceAsset Asset(
        string tag, decimal? cost, DateTime? bought = null, double? life = 10, string site = "Dubai", string category = "HVAC", string? method = null, double? salvage = null, double? rate = null,
        string? currency = "INR", string? condition = "Good", string? criticality = null, string status = "Active", bool capitalize = false, decimal? threshold = null, string? id = null) =>
        new(id ?? $"id-{tag}", $"AR-{tag}", tag, $"Asset {tag}", category, "Plant", status, condition, criticality, "Ops", null, site, "Zone 1", $"PO-{tag}", null, "Acme",
            bought, null, cost, currency, null, life, salvage, rate, method, capitalize, threshold, "GL-1", null, null);

    public static SourceWorkOrder Order(
        string number, string? asset, DateTime date, decimal parts = 0, decimal hours = 0, decimal rate = 0, decimal extra = 0, string type = "Preventive", string status = "Completed", string? role = null) =>
        new($"wo-{number}", number, asset, asset, type, status, null, null, "Sam", null, date, parts > 0 ? [new SourcePart("P-1", "Filter", 2, parts / 2)] : [],
            hours > 0 ? [new SourceLabour("Sam", role, hours, rate)] : [], extra);

    public static FinancialLedger Ledger(
        IEnumerable<SourceAsset> assets, IEnumerable<SourceWorkOrder>? orders = null, IEnumerable<SourceStockUse>? uses = null, IEnumerable<SourceStockItem>? stock = null,
        IEnumerable<SourceDowntime>? downtime = null, IEnumerable<SourceMeterReading>? meters = null, IEnumerable<SourceDisposal>? disposals = null, IEnumerable<SourceBudget>? budgets = null,
        IEnumerable<FinancialEntry>? entries = null, FinancialSettings? settings = null, LedgerScope? scope = null, LedgerPeriod? period = null, DateTime? asOf = null) =>
        new(new SourceData([.. assets], [.. orders ?? []], [.. uses ?? []], [.. stock ?? []], [.. downtime ?? []], [.. meters ?? []], [.. disposals ?? []], [.. budgets ?? []]),
            entries ?? [], new LedgerRates(settings ?? new FinancialSettings(), "INR"), scope ?? new LedgerScope("c1"), period ?? Year2026, asOf ?? Now, Now);

    public static FinancialEntry Entry(string register, string key, string? assetTag, string kind = FinancialEntryKinds.Manual, params (string Field, object? Value)[] values)
    {
        var entry = new FinancialEntry { Register = register, Key = key, Kind = kind, AssetId = assetTag is null ? null : $"AR-{assetTag}", Currency = "INR", ClientId = "c1" };
        foreach (var (field, value) in values) entry.Values[field] = BsonValues.ToBson(value is int number ? (decimal)number : value);
        return entry;
    }

    public static FinancialRow Row(this FinancialLedger ledger, string slug, string key) => Assert.Single(ledger.Rows(slug), r => r.Key == key);

    public static JsonElement Summary(this FinancialLedger ledger, string slug, int? year = null) =>
        JsonSerializer.SerializeToElement(LedgerSummaries.Build(ledger, slug, year), new JsonSerializerOptions(JsonSerializerDefaults.Web));

    public static decimal? Amount(this JsonElement element, string name) => element.GetProperty(name) is { ValueKind: JsonValueKind.Number } value ? value.GetDecimal() : null;
}
