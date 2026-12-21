using A360.Inventory.Domain.Entities;

namespace A360.Inventory.Api.Contracts;

public sealed record ItemAttributeDto(string? Name, string? Value);

/// <summary>
/// The Item Master's Add / Edit Item form. Item Code is generated (ITM-000001 …) when left blank. Current Stock is not
/// stored on the item: a change is posted to the stock ledger as an opening stock / correction adjustment in
/// <see cref="WarehouseId"/> (else the item's default warehouse, else the first active one).
/// Fields that are not on the form (part number, min / max, flags …) keep their value on update when left out.
/// </summary>
public sealed record SaveItemMasterRequest(
    string? ItemCode,
    string? ItemName,
    string? Category,
    string? ItemGroup,
    string? Uom,
    double? CurrentStock,
    double? ReorderLevel,
    double? ReorderQty,
    int? LeadTimeDays,
    double? UnitPrice,
    string? Brand,
    string? Model,
    string? Description,
    List<ItemAttributeDto>? Attributes,
    string? Status,
    string? WarehouseId = null,
    string? Currency = null,
    string? ImageUrl = null,
    string? PartNumber = null,
    string? Barcode = null,
    string? ItemType = null,
    double? MinimumStock = null,
    double? MaximumStock = null,
    bool? IsCritical = null,
    bool? BatchTracked = null,
    string? PreferredSupplier = null,
    string? MasterItemId = null,
    List<string>? CompatibleAssetIds = null,
    string? ClientId = null)
{
    public const int DefaultLeadTimeDays = 7;

    public Dictionary<string, string[]> Validate()
    {
        var errors = Text.Errors();
        if (Text.Clean(ItemCode) is { Length: > 50 }) errors[nameof(ItemCode)] = ["ItemCode must be at most 50 characters."];
        errors.Require(nameof(ItemName), ItemName);
        errors.Require(nameof(Category), Category, 100);
        errors.Require(nameof(Uom), Uom, 20);
        if (ReorderLevel is null) errors[nameof(ReorderLevel)] = ["ReorderLevel is required."];
        errors.NotNegative(nameof(CurrentStock), CurrentStock);
        errors.NotNegative(nameof(ReorderLevel), ReorderLevel);
        errors.NotNegative(nameof(ReorderQty), ReorderQty);
        errors.NotNegative(nameof(UnitPrice), UnitPrice);
        errors.NotNegative(nameof(MinimumStock), MinimumStock);
        errors.NotNegative(nameof(MaximumStock), MaximumStock);
        if (LeadTimeDays is < 0) errors[nameof(LeadTimeDays)] = ["LeadTimeDays cannot be negative."];
        if (MaximumStock is > 0 && MinimumStock is { } min && min > MaximumStock) errors[nameof(MaximumStock)] = ["MaximumStock must be at least MinimumStock."];
        if (Status is not null && !Text.Is(Status, RecordStatuses.Active) && !Text.Is(Status, RecordStatuses.Inactive))
        {
            errors[nameof(Status)] = ["Status must be Active or Inactive."];
        }

        var attributes = Attributes ?? [];
        if (attributes.Count > 50) errors[nameof(Attributes)] = ["At most 50 attributes."];
        else if (attributes.Any(a => Text.Clean(a.Name) is null && Text.Clean(a.Value) is not null)) errors[nameof(Attributes)] = ["Every attribute with a value needs a name."];
        else if (attributes.Select(a => Text.Clean(a.Name)?.ToLowerInvariant()).OfType<string>().GroupBy(n => n).Any(g => g.Count() > 1))
        {
            errors[nameof(Attributes)] = ["Attribute names must be unique."];
        }

        return errors;
    }

    /// <summary>Copies the form onto the item (the code is set by the caller).</summary>
    public void ApplyTo(InventoryItem item, bool isNew)
    {
        item.ItemName = ItemName!.Trim();
        item.Category = Text.Clean(Category);
        item.ItemGroup = Text.Is(ItemGroup, "None") ? null : Text.Clean(ItemGroup);
        item.Uom = Text.Clean(Uom)!;
        item.ReorderLevel = ReorderLevel ?? 0;
        item.ReorderQuantity = ReorderQty ?? item.ReorderLevel * 2;  // the form's "2 × reorder level"
        item.LeadTimeDays = LeadTimeDays ?? (isNew ? DefaultLeadTimeDays : item.LeadTimeDays);
        item.UnitCost = UnitPrice ?? 0;
        item.Brand = Text.Clean(Brand);
        item.Model = Text.Clean(Model);
        item.Description = Text.Clean(Description);
        item.Attributes = (Attributes ?? [])
            .Where(a => Text.Clean(a.Name) is not null)
            .Select(a => new ItemAttribute { Name = a.Name!.Trim(), Value = Text.Clean(a.Value) })
            .ToList();
        item.Status = Status is null && !isNew ? item.Status : RecordStatuses.Of(Status);

        // Not on the form: keep what is there unless sent.
        item.Currency = Text.Clean(Currency) ?? item.Currency ?? "INR";
        item.ImageUrl = ImageUrl is null ? item.ImageUrl : Text.Clean(ImageUrl);
        item.PartNumber = PartNumber is null ? item.PartNumber : Text.Clean(PartNumber);
        item.Barcode = Barcode is null ? item.Barcode : Text.Clean(Barcode);
        item.ItemType = ItemType is null ? item.ItemType : Text.Clean(ItemType);
        item.MinimumStock = MinimumStock ?? item.MinimumStock;
        item.MaximumStock = MaximumStock ?? item.MaximumStock;
        item.IsCritical = IsCritical ?? item.IsCritical;
        item.BatchTracked = BatchTracked ?? item.BatchTracked;
        item.PreferredSupplier = PreferredSupplier is null ? item.PreferredSupplier : Text.Clean(PreferredSupplier);
        item.MasterItemId = MasterItemId is null ? item.MasterItemId : Text.Clean(MasterItemId);
        if (CompatibleAssetIds is not null) item.CompatibleAssetIds = CompatibleAssetIds.Select(Text.Clean).OfType<string>().Distinct().ToList();
    }
}

/// <summary>Stock totals of one item across warehouses.</summary>
public sealed record ItemStock(double OnHand, double Reserved, double Value)
{
    public static readonly ItemStock None = new(0, 0, 0);

    public double Available => OnHand - Reserved;
}

/// <summary>One row of the Item Master list, and the item on its edit form.</summary>
public sealed record ItemMasterResponse(
    string Id,
    string ItemCode,
    string ItemName,
    string? Category,
    string? ItemGroup,
    string Uom,
    double CurrentStock,
    double ReservedStock,
    double AvailableStock,
    double ReorderLevel,
    double ReorderQty,
    int? LeadTimeDays,
    double UnitPrice,
    string? Currency,
    double StockValue,
    string? Brand,
    string? Model,
    string? Description,
    IReadOnlyList<ItemAttributeDto> Attributes,
    string Status,
    string DisplayStatus,
    string StockLevel,
    string Icon,
    string? ImageUrl,
    string? PartNumber,
    string? Barcode,
    string? ItemType,
    double MinimumStock,
    double MaximumStock,
    bool IsCritical,
    bool BatchTracked,
    string? PreferredSupplier,
    string? DefaultWarehouseId,
    string? MasterItemId,
    IReadOnlyList<string> CompatibleAssetIds,
    string? ClientId,
    string? CreatedBy,
    DateTime? CreatedAt,
    string? UpdatedBy,
    DateTime? UpdatedAt)
{
    public static ItemMasterResponse From(InventoryItem i, ItemStock? stock = null)
    {
        stock ??= ItemStock.None;
        return new(i.Id, i.ItemCode, i.ItemName, i.Category, i.ItemGroup, i.Uom, stock.OnHand, stock.Reserved, stock.Available, i.ReorderLevel, i.ReorderQuantity,
            i.LeadTimeDays, i.UnitCost, i.Currency, Math.Round(stock.Value, 2), i.Brand, i.Model, i.Description,
            i.Attributes.Select(a => new ItemAttributeDto(a.Name, a.Value)).ToList(), i.Status ?? RecordStatuses.Active, ItemDisplayStatuses.Of(i, stock.OnHand),
            StockLevels.Of(i, stock.OnHand), ItemDisplayStatuses.IconOf(i.Category), i.ImageUrl, i.PartNumber, i.Barcode, i.ItemType, i.MinimumStock,
            i.MaximumStock, i.IsCritical, i.BatchTracked, i.PreferredSupplier, i.DefaultWarehouseId, i.MasterItemId, i.CompatibleAssetIds, i.ClientId,
            i.CreatedBy, i.CreatedAt, i.UpdatedBy, i.UpdatedAt);
    }
}

/// <summary>An item with its stock per warehouse / bin and its latest movements (the view / edit drawer).</summary>
public sealed record ItemMasterDetailResponse(
    ItemMasterResponse Item,
    IReadOnlyList<StockBalanceResponse> Balances,
    IReadOnlyList<StockTransactionResponse> RecentTransactions);

public sealed record ItemMasterSummary(int TotalItems, int Active, int LowStock, int OutOfStock, int Inactive, double TotalStockValue);

public sealed record ItemMasterFormOptions(
    string? NextItemCode,
    IReadOnlyList<string> Categories,
    IReadOnlyList<string> ItemGroups,
    IReadOnlyList<string> Units,
    IReadOnlyList<Option> Warehouses,
    IReadOnlyList<string> Statuses,
    IReadOnlyList<string> DisplayStatuses,
    int DefaultLeadTimeDays,
    string Currency,
    IReadOnlyList<ItemAttributeResponse> Attributes);
