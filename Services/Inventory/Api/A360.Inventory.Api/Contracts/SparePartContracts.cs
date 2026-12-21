using A360.Inventory.Domain.Entities;

namespace A360.Inventory.Api.Contracts;

/// <summary>
/// The Spare Parts &amp; Consumables Add / Edit Item form. Type is the form's Spare Part / Consumable toggle (default
/// Spare Part); a blank Item Code gets the next SP-000001 / CS-000001. Fields the form does not have (brand, model,
/// item group, attributes) keep the values set on the Item Master.
/// </summary>
public sealed record SaveSparePartRequest(
    string? Type,
    string? ItemCode,
    string? PartNumber,
    string? ItemName,
    string? Category,
    string? Uom,
    double? CurrentStock,
    double? ReorderLevel,
    double? ReorderQty,
    int? LeadTimeDays,
    string? PreferredSupplier,
    double? UnitCost,
    string? Description,
    string? Status = null,
    string? WarehouseId = null,
    string? ClientId = null)
{
    public string? CanonicalType => Text.Clean(Type) is null ? SparePartTypes.SparePart : SparePartTypes.Of(Type);

    public Dictionary<string, string[]> Validate()
    {
        var errors = Text.Errors();
        if (CanonicalType is null) errors[nameof(Type)] = ["Type must be Spare Part or Consumable."];
        if (Text.Clean(PartNumber) is { Length: > 100 }) errors[nameof(PartNumber)] = ["PartNumber must be at most 100 characters."];
        if (Text.Clean(PreferredSupplier) is { Length: > 200 }) errors[nameof(PreferredSupplier)] = ["PreferredSupplier must be at most 200 characters."];
        return errors;
    }

    /// <summary>The same item in the Item Master's terms, keeping what this form does not show from <paramref name="existing"/>.</summary>
    public SaveItemMasterRequest ToItemRequest(InventoryItem? existing) => new(
        ItemCode: ItemCode,
        ItemName: ItemName,
        Category: Category,
        ItemGroup: existing?.ItemGroup,
        Uom: Text.Clean(Uom) ?? existing?.Uom ?? "Nos",
        CurrentStock: CurrentStock,
        ReorderLevel: ReorderLevel,
        ReorderQty: ReorderQty,
        LeadTimeDays: LeadTimeDays,
        UnitPrice: UnitCost,
        Brand: existing?.Brand,
        Model: existing?.Model,
        Description: Description,
        Attributes: existing?.Attributes.Select(a => new ItemAttributeDto(a.Name, a.Value)).ToList(),
        Status: Status,
        WarehouseId: WarehouseId,
        PartNumber: PartNumber ?? string.Empty,
        ItemType: CanonicalType,
        PreferredSupplier: PreferredSupplier ?? string.Empty,
        ClientId: ClientId);
}

/// <summary>One row of the Spare Parts &amp; Consumables list.</summary>
public sealed record SparePartResponse(
    string Id,
    string ItemCode,
    string? PartNumber,
    string ItemName,
    string Type,
    string? Category,
    string Uom,
    double CurrentStock,
    double ReservedStock,
    double AvailableStock,
    double ReorderLevel,
    double ReorderQty,
    int? LeadTimeDays,
    string? PreferredSupplier,
    double UnitCost,
    string? Currency,
    double StockValue,
    string? Description,
    string Status,
    string DisplayStatus,
    string StockLevel,
    string Icon,
    string? CreatedBy,
    DateTime? CreatedAt,
    string? UpdatedBy,
    DateTime? UpdatedAt)
{
    public static SparePartResponse From(InventoryItem i, string type, ItemStock? stock = null)
    {
        stock ??= ItemStock.None;
        return new(i.Id, i.ItemCode, i.PartNumber, i.ItemName, type, i.Category, i.Uom, stock.OnHand, stock.Reserved, stock.Available, i.ReorderLevel,
            i.ReorderQuantity, i.LeadTimeDays, i.PreferredSupplier, i.UnitCost, i.Currency, Math.Round(stock.Value, 2), i.Description,
            i.Status ?? RecordStatuses.Active, ItemDisplayStatuses.Of(i, stock.OnHand), StockLevels.Of(i, stock.OnHand), ItemDisplayStatuses.IconOf(i.Category),
            i.CreatedBy, i.CreatedAt, i.UpdatedBy, i.UpdatedAt);
    }
}

/// <summary>Quantity used (issued, consumed, scrapped) in one calendar month.</summary>
public sealed record MonthlyConsumption(string Month, string Label, double Quantity);

/// <summary>The details panel: the item, its consumption chart, replenishment advice, stock per warehouse and latest movements.</summary>
public sealed record SparePartDetailResponse(
    SparePartResponse Item,
    IReadOnlyList<MonthlyConsumption> Consumption,
    double AverageMonthlyConsumption,
    double? DaysOfCover,
    ReorderSuggestion? Replenishment,
    IReadOnlyList<StockBalanceResponse> Balances,
    IReadOnlyList<StockTransactionResponse> RecentTransactions);

/// <summary>Tab counts (All Items, Spare Parts, Consumables) and status tiles.</summary>
public sealed record SparePartSummary(int AllItems, int SpareParts, int Consumables, int LowStock, int OutOfStock, int Inactive, double TotalStockValue);

public sealed record SparePartFormOptions(
    string? NextSparePartCode,
    string? NextConsumableCode,
    IReadOnlyList<string> Types,
    IReadOnlyList<string> Categories,
    IReadOnlyList<string> Units,
    IReadOnlyList<string> Suppliers,
    IReadOnlyList<Option> Warehouses,
    IReadOnlyList<string> Statuses,
    IReadOnlyList<string> DisplayStatuses,
    int DefaultLeadTimeDays,
    string Currency);
