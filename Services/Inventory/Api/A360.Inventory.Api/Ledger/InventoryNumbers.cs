using A360.Inventory.Domain.Entities;
using A360.Repository.Sequences;

namespace A360.Inventory.Api.Ledger;

/// <summary>
/// Document numbers: the Numbering Engine / Administration sequence for the record type when one is set up, else the
/// built-in GRN-2026-00001 style (one counter per prefix and year).
/// </summary>
public sealed class InventoryNumbers(INumberingService numbering)
{
    public const string Module = "Inventory";

    public Task<string> TransactionAsync(string type, string? clientId, CancellationToken cancellationToken)
    {
        var (recordType, prefix) = StockTransactionTypes.Numbering(type);
        return NextAsync(recordType, prefix, clientId, cancellationToken);
    }

    public Task<string> ReservationAsync(string? clientId, CancellationToken cancellationToken) =>
        NextAsync("Stock Reservation", "RSV", clientId, cancellationToken);

    public const string ItemRecordType = "Item";
    private const string ItemCounter = "inventory_item_code";

    /// <summary>A new item code (ITM-000001 …), unless the Numbering Engine / Administration sets a format for "Item".</summary>
    public Task<string> ItemCodeAsync(string? clientId, CancellationToken cancellationToken) =>
        numbering.NextAsync(Module, ItemRecordType, new NumberingDefault(ItemCounter, n => $"ITM-{n:D6}"), clientId, cancellationToken);

    /// <summary>The item code the next new item would get, for the Add Item form; nothing is taken.</summary>
    public async Task<string?> PeekItemCodeAsync(string? clientId, CancellationToken cancellationToken)
    {
        if (numbering is not NumberingService service) return null;
        var peek = await service.PeekAsync(Module, ItemRecordType, clientId, null, ItemCounter, cancellationToken);
        return peek.NextNumber ?? $"ITM-{peek.CounterValue + 1:D6}";
    }

    /// <summary>A new Spare Part / Consumable code (SP-000001, CS-000001 …), unless a format is set for the type.</summary>
    public Task<string> SparePartCodeAsync(string type, string? clientId, CancellationToken cancellationToken)
    {
        var prefix = SparePartTypes.Prefix(type);
        return numbering.NextAsync(Module, type, new NumberingDefault($"inventory_item_{prefix.ToLowerInvariant()}", n => $"{prefix}-{n:D6}"), clientId, cancellationToken);
    }

    /// <summary>The code the next Spare Part / Consumable would get; nothing is taken.</summary>
    public async Task<string?> PeekSparePartCodeAsync(string type, string? clientId, CancellationToken cancellationToken)
    {
        if (numbering is not NumberingService service) return null;
        var prefix = SparePartTypes.Prefix(type);
        var peek = await service.PeekAsync(Module, type, clientId, null, $"inventory_item_{prefix.ToLowerInvariant()}", cancellationToken);
        return peek.NextNumber ?? $"{prefix}-{peek.CounterValue + 1:D6}";
    }

    /// <summary>A new Stock Management document number (SR-000001, SI-000001, ST-000001, ADJ-000001, RSV-000001).</summary>
    public Task<string> DocumentAsync(string kind, string? clientId, CancellationToken cancellationToken)
    {
        var (recordType, prefix, _) = StockDocumentKinds.Of(kind);
        return numbering.NextAsync(Module, recordType, new NumberingDefault($"inventory_doc_{prefix.ToLowerInvariant()}", n => $"{prefix}-{n:D6}"), clientId,
            cancellationToken);
    }

    /// <summary>The number the next document of <paramref name="kind"/> would get; nothing is taken.</summary>
    public async Task<string?> PeekDocumentAsync(string kind, string? clientId, CancellationToken cancellationToken)
    {
        if (numbering is not NumberingService service) return null;
        var (recordType, prefix, _) = StockDocumentKinds.Of(kind);
        var peek = await service.PeekAsync(Module, recordType, clientId, null, $"inventory_doc_{prefix.ToLowerInvariant()}", cancellationToken);
        return peek.NextNumber ?? $"{prefix}-{peek.CounterValue + 1:D6}";
    }

    /// <summary>A purchase request number raised from Reorder Suggestions (PR-000001).</summary>
    public Task<string> PurchaseRequestAsync(string? clientId, CancellationToken cancellationToken) =>
        numbering.NextAsync(Module, "Purchase Request", new NumberingDefault("inventory_purchase_request", n => $"PR-{n:D6}"), clientId, cancellationToken);

    /// <summary>A return of issued material (RT-000001).</summary>
    public Task<string> StockReturnAsync(string? clientId, CancellationToken cancellationToken) =>
        numbering.NextAsync(Module, "Stock Return", new NumberingDefault("inventory_stock_return", n => $"RT-{n:D6}"), clientId, cancellationToken);

    /// <summary>A material request number: MR-WO-0001 for work orders, MR-WIP-0001 for WIP jobs.</summary>
    public Task<string> MaterialRequestAsync(string source, string? clientId, CancellationToken cancellationToken)
    {
        var prefix = source == IntegrationSources.Wip ? "MR-WIP" : "MR-WO";
        return numbering.NextAsync(Module, $"{source} Material Request", new NumberingDefault($"inventory_{prefix.ToLowerInvariant().Replace('-', '_')}", n => $"{prefix}-{n:D4}"),
            clientId, cancellationToken);
    }

    private Task<string> NextAsync(string recordType, string prefix, string? clientId, CancellationToken cancellationToken)
    {
        var year = DateTime.UtcNow.Year;
        var fallback = new NumberingDefault($"inventory_{prefix.ToLowerInvariant()}_{year}", n => $"{prefix}-{year}-{n:D5}");
        return numbering.NextAsync(Module, recordType, fallback, clientId, cancellationToken);
    }
}
