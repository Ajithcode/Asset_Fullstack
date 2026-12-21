using A360.MasterDataManagement.Domain.ValueObjects;

namespace A360.MasterDataManagement.Api.Contracts;

// Choices and tabs of the Inventory masters (Master Data > Inventory).

public static class InventoryChoices
{
    public static readonly string[] Tracking = ["None", "Batch", "Serial"];

    public static readonly string[] ValuationMethods = ["FIFO", "Weighted Average", "Standard Cost"];

    public static readonly string[] UomTypes =
    [
        "Discrete", "Weight", "Volume", "Length", "Area", "Time", "Temperature", "Pressure", "Power", "Energy", "Quantity"
    ];

    public static readonly string[] Rounding = ["Nearest", "Up", "Down"];

    public static readonly string[] WarehouseTypes =
        ["Main", "Spare Parts", "Maintenance", "Project Site", "Transit", "Quarantine"];

    public static readonly string[] StockStatusTypes =
        ["Available", "Warning", "Unavailable", "Allocated", "In Transit", "On Hold", "Closed"];

    // Colour swatches on the Stock Status form.
    public static readonly string[] StockStatusColors =
        ["#43A047", "#FB8C00", "#E53935", "#1E88E5", "#8E24AA", "#757575", "#212121", "#00897B"];

    public static readonly string[] AutoApplyRules = ["Manual", "Stock Is Zero", "At Or Below Minimum", "Below Reorder Level"];

    // Stock states of an item (the list's status badge besides Active / Inactive).
    public const string InStock = "In Stock";
    public const string LowStock = "Low Stock";
    public const string Reorder = "Reorder";
    public const string OutOfStock = "Out of Stock";

    public static readonly string[] StockStates = [InStock, LowStock, Reorder, OutOfStock];

    /// <summary>
    /// Out of Stock at zero or less; Reorder at or below the minimum stock; Low Stock below the reorder level;
    /// otherwise In Stock. Null when the current stock is not known.
    /// </summary>
    public static string? StockState(double? currentStock, double? reorderLevel, double? minimumStock)
    {
        return currentStock switch
        {
            null => null,
            <= 0 => OutOfStock,
            var stock when minimumStock is { } minimum && stock <= minimum => Reorder,
            var stock when reorderLevel is { } level && stock < level => LowStock,
            _ => InStock
        };
    }
}

// ---- Item ----

public sealed record ItemInventoryDto(
    MasterDataReferenceDto? DefaultWarehouse,
    MasterDataReferenceDto? DefaultStore,
    MasterDataReferenceDto? DefaultBin,
    double? MinimumStock,
    double? MaximumStock,
    double? SafetyStock,
    double? ReorderQuantity,
    int? LeadTimeDays,
    string? Tracking)
{
    public ItemInventory ToEntity()
    {
        return new ItemInventory
        {
            DefaultWarehouse = AssetMasterText.ReferenceOrNull(DefaultWarehouse),
            DefaultStore = AssetMasterText.ReferenceOrNull(DefaultStore),
            DefaultBin = AssetMasterText.ReferenceOrNull(DefaultBin),
            MinimumStock = MinimumStock,
            MaximumStock = MaximumStock,
            SafetyStock = SafetyStock,
            ReorderQuantity = ReorderQuantity,
            LeadTimeDays = LeadTimeDays,
            Tracking = PeopleOptions.Match(InventoryChoices.Tracking, Tracking) ?? "None"
        };
    }

    public static ItemInventoryDto? FromEntity(ItemInventory? entity)
    {
        return entity is null
            ? null
            : new ItemInventoryDto(
                AssetMasterText.ReferenceDtoOrNull(entity.DefaultWarehouse),
                AssetMasterText.ReferenceDtoOrNull(entity.DefaultStore),
                AssetMasterText.ReferenceDtoOrNull(entity.DefaultBin),
                entity.MinimumStock, entity.MaximumStock, entity.SafetyStock, entity.ReorderQuantity, entity.LeadTimeDays,
                entity.Tracking);
    }
}

public sealed record ItemFinancialDto(
    decimal? UnitCost,
    string? Currency,
    string? ValuationMethod,
    decimal? LastPurchasePrice,
    double? TaxRatePercent,
    MasterDataReferenceDto? PreferredSupplier,
    string? GlAccount,
    string? CostCenter)
{
    public ItemFinancial ToEntity()
    {
        return new ItemFinancial
        {
            UnitCost = UnitCost,
            Currency = AssetMasterText.TrimOrNull(Currency)?.ToUpperInvariant(),
            ValuationMethod = PeopleOptions.Match(InventoryChoices.ValuationMethods, ValuationMethod),
            LastPurchasePrice = LastPurchasePrice,
            TaxRatePercent = TaxRatePercent,
            PreferredSupplier = AssetMasterText.ReferenceOrNull(PreferredSupplier),
            GlAccount = AssetMasterText.TrimOrNull(GlAccount),
            CostCenter = AssetMasterText.TrimOrNull(CostCenter)
        };
    }

    public static ItemFinancialDto? FromEntity(ItemFinancial? entity)
    {
        return entity is null
            ? null
            : new ItemFinancialDto(entity.UnitCost, entity.Currency, entity.ValuationMethod, entity.LastPurchasePrice,
                entity.TaxRatePercent, AssetMasterText.ReferenceDtoOrNull(entity.PreferredSupplier), entity.GlAccount, entity.CostCenter);
    }
}

public sealed record ItemSpecificationDto(string? Name, string? Value);

public sealed record ItemAdditionalDto(
    MasterDataReferenceDto? Manufacturer,
    string? Brand,
    string? ModelNumber,
    string? Barcode,
    List<ItemSpecificationDto>? Specifications,
    double? WeightKg,
    string? Dimensions,
    int? ShelfLifeDays,
    string? StorageConditions,
    bool IsHazardous,
    List<MasterDataReferenceDto>? CompatibleAssetTypes,
    List<MasterDataReferenceDto>? AlternateItems)
{
    public ItemAdditional ToEntity()
    {
        return new ItemAdditional
        {
            Manufacturer = AssetMasterText.ReferenceOrNull(Manufacturer),
            Brand = AssetMasterText.TrimOrNull(Brand),
            ModelNumber = AssetMasterText.TrimOrNull(ModelNumber),
            Barcode = AssetMasterText.TrimOrNull(Barcode),
            Specifications = (Specifications ?? [])
                .Where(spec => spec is not null && !string.IsNullOrWhiteSpace(spec.Name))
                .Select(spec => new ItemSpecification { Name = spec.Name!.Trim(), Value = AssetMasterText.TrimOrNull(spec.Value) })
                .ToList(),
            WeightKg = WeightKg,
            Dimensions = AssetMasterText.TrimOrNull(Dimensions),
            ShelfLifeDays = ShelfLifeDays,
            StorageConditions = AssetMasterText.TrimOrNull(StorageConditions),
            IsHazardous = IsHazardous,
            CompatibleAssetTypes = PeopleContractText.References(CompatibleAssetTypes),
            AlternateItems = PeopleContractText.References(AlternateItems)
        };
    }

    public static ItemAdditionalDto? FromEntity(ItemAdditional? entity)
    {
        return entity is null
            ? null
            : new ItemAdditionalDto(
                AssetMasterText.ReferenceDtoOrNull(entity.Manufacturer),
                entity.Brand,
                entity.ModelNumber,
                entity.Barcode,
                entity.Specifications.Select(spec => new ItemSpecificationDto(spec.Name, spec.Value)).ToList(),
                entity.WeightKg,
                entity.Dimensions,
                entity.ShelfLifeDays,
                entity.StorageConditions,
                entity.IsHazardous,
                PeopleContractText.ReferenceDtos(entity.CompatibleAssetTypes),
                PeopleContractText.ReferenceDtos(entity.AlternateItems));
    }
}

public sealed record ItemSettingsDto(
    bool? IsStockable,
    bool? IsPurchasable,
    bool? IsIssuable,
    bool IsCritical,
    bool RequiresIssueApproval,
    bool AllowNegativeStock,
    bool TrackExpiry,
    bool AutoReorder,
    string? Notes)
{
    public ItemSettings ToEntity()
    {
        return new ItemSettings
        {
            IsStockable = IsStockable ?? true,
            IsPurchasable = IsPurchasable ?? true,
            IsIssuable = IsIssuable ?? true,
            IsCritical = IsCritical,
            RequiresIssueApproval = RequiresIssueApproval,
            AllowNegativeStock = AllowNegativeStock,
            TrackExpiry = TrackExpiry,
            AutoReorder = AutoReorder,
            Notes = AssetMasterText.TrimOrNull(Notes)
        };
    }

    public static ItemSettingsDto? FromEntity(ItemSettings? entity)
    {
        return entity is null
            ? null
            : new ItemSettingsDto(entity.IsStockable, entity.IsPurchasable, entity.IsIssuable, entity.IsCritical,
                entity.RequiresIssueApproval, entity.AllowNegativeStock, entity.TrackExpiry, entity.AutoReorder, entity.Notes);
    }
}

// ---- Item Category ----

public sealed record ItemCategoryHierarchyDto(int? DisplayOrder, bool? AllowSubCategories, bool? AllowItems)
{
    public ItemCategoryHierarchy ToEntity() => new()
    {
        DisplayOrder = DisplayOrder,
        AllowSubCategories = AllowSubCategories ?? true,
        AllowItems = AllowItems ?? true
    };

    public static ItemCategoryHierarchyDto? FromEntity(ItemCategoryHierarchy? entity) =>
        entity is null ? null : new(entity.DisplayOrder, entity.AllowSubCategories, entity.AllowItems);
}

public sealed record ItemCategorySettingsDto(
    MasterDataReferenceDto? DefaultUom,
    string? ValuationMethod,
    string? Tracking,
    bool? IsStockable,
    bool RequiresIssueApproval,
    string? GlAccount,
    string? Notes)
{
    public ItemCategorySettings ToEntity() => new()
    {
        DefaultUom = AssetMasterText.ReferenceOrNull(DefaultUom),
        ValuationMethod = PeopleOptions.Match(InventoryChoices.ValuationMethods, ValuationMethod),
        Tracking = PeopleOptions.Match(InventoryChoices.Tracking, Tracking),
        IsStockable = IsStockable ?? true,
        RequiresIssueApproval = RequiresIssueApproval,
        GlAccount = AssetMasterText.TrimOrNull(GlAccount),
        Notes = AssetMasterText.TrimOrNull(Notes)
    };

    public static ItemCategorySettingsDto? FromEntity(ItemCategorySettings? entity) =>
        entity is null
            ? null
            : new(AssetMasterText.ReferenceDtoOrNull(entity.DefaultUom), entity.ValuationMethod, entity.Tracking,
                entity.IsStockable, entity.RequiresIssueApproval, entity.GlAccount, entity.Notes);
}

// ---- UOM ----

/// <summary>1 of this UOM = Factor of ToUom.</summary>
public sealed record UomConversionDto(MasterDataReferenceDto? ToUom, double? Factor);

public sealed record UomConversionSettingsDto(
    bool IsBaseUnit,
    MasterDataReferenceDto? BaseUom,
    List<UomConversionDto>? Conversions)
{
    public UomConversionSettings ToEntity() => new()
    {
        IsBaseUnit = IsBaseUnit,
        BaseUom = IsBaseUnit ? null : AssetMasterText.ReferenceOrNull(BaseUom),
        Conversions = (Conversions ?? [])
            .Where(conversion => conversion?.ToUom is not null && conversion.Factor is > 0)
            .Select(conversion => new UomConversion { ToUom = AssetMasterText.ReferenceOrNull(conversion.ToUom)!, Factor = conversion.Factor!.Value })
            .ToList()
    };

    public static UomConversionSettingsDto? FromEntity(UomConversionSettings? entity) =>
        entity is null
            ? null
            : new(entity.IsBaseUnit, AssetMasterText.ReferenceDtoOrNull(entity.BaseUom),
                entity.Conversions.Select(conversion => new UomConversionDto(MasterDataReferenceDto.FromReference(conversion.ToUom), conversion.Factor)).ToList());
}

public sealed record UomSettingsDto(int? DecimalPlaces, bool AllowFractions, string? Rounding, string? Notes)
{
    public UomSettings ToEntity() => new()
    {
        DecimalPlaces = DecimalPlaces ?? 0,
        AllowFractions = AllowFractions,
        Rounding = PeopleOptions.Match(InventoryChoices.Rounding, Rounding) ?? "Nearest",
        Notes = AssetMasterText.TrimOrNull(Notes)
    };

    public static UomSettingsDto? FromEntity(UomSettings? entity) =>
        entity is null ? null : new(entity.DecimalPlaces, entity.AllowFractions, entity.Rounding, entity.Notes);
}

// ---- Warehouse ----

public sealed record WarehouseSettingsDto(
    string? WarehouseType,
    MasterDataReferenceDto? Site,
    MasterDataReferenceDto? DefaultStockStatus,
    double? Capacity,
    string? CapacityUnit,
    string? OperatingHours,
    bool AllowNegativeStock,
    bool RequiresIssueApproval,
    bool RequiresTransferApproval,
    bool IsDefault,
    string? Notes)
{
    public WarehouseSettings ToEntity() => new()
    {
        WarehouseType = MaintenanceChoices.MatchOrText(InventoryChoices.WarehouseTypes, WarehouseType),
        Site = AssetMasterText.ReferenceOrNull(Site),
        DefaultStockStatus = AssetMasterText.ReferenceOrNull(DefaultStockStatus),
        Capacity = Capacity,
        CapacityUnit = AssetMasterText.TrimOrNull(CapacityUnit),
        OperatingHours = AssetMasterText.TrimOrNull(OperatingHours),
        AllowNegativeStock = AllowNegativeStock,
        RequiresIssueApproval = RequiresIssueApproval,
        RequiresTransferApproval = RequiresTransferApproval,
        IsDefault = IsDefault,
        Notes = AssetMasterText.TrimOrNull(Notes)
    };

    public static WarehouseSettingsDto? FromEntity(WarehouseSettings? entity) =>
        entity is null
            ? null
            : new(entity.WarehouseType, AssetMasterText.ReferenceDtoOrNull(entity.Site),
                AssetMasterText.ReferenceDtoOrNull(entity.DefaultStockStatus), entity.Capacity, entity.CapacityUnit,
                entity.OperatingHours, entity.AllowNegativeStock, entity.RequiresIssueApproval, entity.RequiresTransferApproval,
                entity.IsDefault, entity.Notes);
}

// ---- Stock Status ----

public sealed record StockStatusRulesDto(
    bool? AllowIssue,
    bool? AllowTransfer,
    bool? AllowReservation,
    bool? CountsAsAvailable,
    bool TriggersReorder,
    bool RequiresApproval,
    string? AutoApplyWhen)
{
    public StockStatusRules ToEntity() => new()
    {
        AllowIssue = AllowIssue ?? true,
        AllowTransfer = AllowTransfer ?? true,
        AllowReservation = AllowReservation ?? true,
        CountsAsAvailable = CountsAsAvailable ?? true,
        TriggersReorder = TriggersReorder,
        RequiresApproval = RequiresApproval,
        AutoApplyWhen = PeopleOptions.Match(InventoryChoices.AutoApplyRules, AutoApplyWhen) ?? "Manual"
    };

    public static StockStatusRulesDto? FromEntity(StockStatusRules? entity) =>
        entity is null
            ? null
            : new(entity.AllowIssue, entity.AllowTransfer, entity.AllowReservation, entity.CountsAsAvailable,
                entity.TriggersReorder, entity.RequiresApproval, entity.AutoApplyWhen);
}

public sealed record StockStatusSettingsDto(int? DisplayOrder, bool NotifyOnChange, bool IsLocked, string? Notes)
{
    public StockStatusSettings ToEntity() => new()
    {
        DisplayOrder = DisplayOrder,
        NotifyOnChange = NotifyOnChange,
        IsLocked = IsLocked,
        Notes = AssetMasterText.TrimOrNull(Notes)
    };

    public static StockStatusSettingsDto? FromEntity(StockStatusSettings? entity) =>
        entity is null ? null : new(entity.DisplayOrder, entity.NotifyOnChange, entity.IsLocked, entity.Notes);
}
