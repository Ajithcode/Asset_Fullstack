using A360.MasterDataManagement.Api.Validation;
using A360.MasterDataManagement.Domain.Entities;
using A360.MasterDataManagement.Domain.ValueObjects;

namespace A360.MasterDataManagement.Api.Contracts;

/// <summary>Item screen.</summary>
public abstract record ItemScreenFields : ScreenFields
{
    public double? MinStock { get => Get<double?>(); set => Set(value); }

    public double? ReorderQty { get => Get<double?>(); set => Set(value); }

    public double? MaxStock { get => Get<double?>(); set => Set(value); }

    public MasterDataReferenceDto? Warehouse { get => Get<MasterDataReferenceDto?>(); set => Set(value); }

    public MasterDataReferenceDto? Store { get => Get<MasterDataReferenceDto?>(); set => Set(value); }

    public MasterDataReferenceDto? Bin { get => Get<MasterDataReferenceDto?>(); set => Set(value); }

    public decimal? UnitCost { get => Get<decimal?>(); set => Set(value); }

    public string? Currency { get => Get<string?>(); set => Set(value); }

    public string? ValuationMethod { get => Get<string?>(); set => Set(value); }

    public string? Manufacturer { get => Get<string?>(); set => Set(value); }

    public string? Specification { get => Get<string?>(); set => Set(value); }

    public int? ShelfLifeDays { get => Get<int?>(); set => Set(value); }

    public bool? Hazardous { get => Get<bool?>(); set => Set(value); }

    public bool? Serialized { get => Get<bool?>(); set => Set(value); }

    public bool? BatchTracked { get => Get<bool?>(); set => Set(value); }

    public bool? Purchasable { get => Get<bool?>(); set => Set(value); }

    public bool? Issuable { get => Get<bool?>(); set => Set(value); }

    public bool? CriticalSpare { get => Get<bool?>(); set => Set(value); }

    protected override void Check(Dictionary<string, string[]> errors)
    {
        AssetMasterSectionValidation.Reference(errors, nameof(Warehouse), Warehouse, "Warehouse", required: false);
        AssetMasterSectionValidation.Reference(errors, nameof(Store), Store, "Store", required: false);
        AssetMasterSectionValidation.Reference(errors, nameof(Bin), Bin, "Bin", required: false);
        NotNegative(errors, nameof(MinStock), MinStock, "Minimum stock");
        NotNegative(errors, nameof(MaxStock), MaxStock, "Maximum stock");
        NotNegative(errors, nameof(ReorderQty), ReorderQty, "Reorder quantity");
        NotNegative(errors, nameof(UnitCost), (double?)UnitCost, "Unit cost");
        NotNegative(errors, nameof(ShelfLifeDays), ShelfLifeDays, "Shelf life");
        InventoryValidation.Currency(errors, nameof(Currency), Currency);
        InventoryValidation.Choice(errors, nameof(ValuationMethod), ValuationMethod, InventoryChoices.ValuationMethods, "Valuation method");
        Text(errors, nameof(Manufacturer), Manufacturer, "Manufacturer");
        Text(errors, nameof(Specification), Specification, "Specification", 4000);
    }

    internal void Apply(Item e)
    {
        if (Has(nameof(MinStock)))
        {
            (e.Inventory ??= new()).MinimumStock = MinStock;
        }

        if (Has(nameof(ReorderQty)))
        {
            (e.Inventory ??= new()).ReorderQuantity = ReorderQty;
        }

        if (Has(nameof(MaxStock)))
        {
            (e.Inventory ??= new()).MaximumStock = MaxStock;
        }

        if (Has(nameof(Warehouse)))
        {
            (e.Inventory ??= new()).DefaultWarehouse = AssetMasterText.ReferenceOrNull(Warehouse);
        }

        if (Has(nameof(Store)))
        {
            (e.Inventory ??= new()).DefaultStore = AssetMasterText.ReferenceOrNull(Store);
        }

        if (Has(nameof(Bin)))
        {
            (e.Inventory ??= new()).DefaultBin = AssetMasterText.ReferenceOrNull(Bin);
        }

        if (Has(nameof(UnitCost)))
        {
            (e.Financial ??= new()).UnitCost = UnitCost;
        }

        if (Has(nameof(Currency)))
        {
            (e.Financial ??= new()).Currency = AssetMasterText.TrimOrNull(Currency);
        }

        if (Has(nameof(ValuationMethod)))
        {
            (e.Financial ??= new()).ValuationMethod = PeopleOptions.Match(InventoryChoices.ValuationMethods, ValuationMethod);
        }

        if (Has(nameof(Manufacturer)))
        {
            (e.Additional ??= new()).Manufacturer = ScreenText.Named(Manufacturer, e.Additional.Manufacturer);
        }

        if (Has(nameof(Specification)))
        {
            e.Specification = AssetMasterText.TrimOrNull(Specification);
        }

        if (Has(nameof(ShelfLifeDays)))
        {
            (e.Additional ??= new()).ShelfLifeDays = ShelfLifeDays;
        }

        if (Has(nameof(Hazardous)))
        {
            (e.Additional ??= new()).IsHazardous = Hazardous ?? false;
        }

        if (Has(nameof(Purchasable)))
        {
            (e.Settings ??= new()).IsPurchasable = Purchasable ?? false;
        }

        if (Has(nameof(Issuable)))
        {
            (e.Settings ??= new()).IsIssuable = Issuable ?? false;
        }

        if (Has(nameof(CriticalSpare)))
        {
            (e.Settings ??= new()).IsCritical = CriticalSpare ?? false;
        }

        if (Has(nameof(Serialized)) || Has(nameof(BatchTracked)))
        {
            var serial = Has(nameof(Serialized)) ? Serialized == true : IsSerialized(e);
            var batch = Has(nameof(BatchTracked)) ? BatchTracked == true : IsBatchTracked(e);
            (e.Inventory ??= new()).Tracking = serial ? "Serial" : batch ? "Batch" : "None";
            e.BatchTracked = batch;
        }
    }

    internal void Fill(Item e)
    {
        var settings = e.Settings ?? new ItemSettings();

        MinStock = e.Inventory?.MinimumStock;
        ReorderQty = e.Inventory?.ReorderQuantity;
        MaxStock = e.Inventory?.MaximumStock;
        Warehouse = AssetMasterText.ReferenceDtoOrNull(e.Inventory?.DefaultWarehouse);
        Store = AssetMasterText.ReferenceDtoOrNull(e.Inventory?.DefaultStore);
        Bin = AssetMasterText.ReferenceDtoOrNull(e.Inventory?.DefaultBin);
        UnitCost = e.Financial?.UnitCost;
        Currency = e.Financial?.Currency;
        ValuationMethod = e.Financial?.ValuationMethod;
        Manufacturer = e.Additional?.Manufacturer?.Name;
        Specification = e.Specification;
        ShelfLifeDays = e.Additional?.ShelfLifeDays;
        Hazardous = e.Additional?.IsHazardous ?? false;
        Serialized = IsSerialized(e);
        BatchTracked = IsBatchTracked(e);
        Purchasable = settings.IsPurchasable;
        Issuable = settings.IsIssuable;
        CriticalSpare = settings.IsCritical;
    }

    private static bool IsSerialized(Item e) => e.Inventory?.Tracking == "Serial";

    // Tracking holds one method; BatchTracked only adds batches to serial tracking.
    private static bool IsBatchTracked(Item e) => e.Inventory?.Tracking == "Batch" || (IsSerialized(e) && e.BatchTracked);
}

/// <summary>Item Category screen.</summary>
public abstract record ItemCategoryScreenFields : ScreenFields
{
    public MasterDataReferenceDto? DefaultUom { get => Get<MasterDataReferenceDto?>(); set => Set(value); }

    public string? ValuationMethod { get => Get<string?>(); set => Set(value); }

    public bool? InspectionOnReceipt { get => Get<bool?>(); set => Set(value); }

    public bool? AllowNegativeStock { get => Get<bool?>(); set => Set(value); }

    protected override void Check(Dictionary<string, string[]> errors)
    {
        AssetMasterSectionValidation.Reference(errors, nameof(DefaultUom), DefaultUom, "Default UOM", required: false);
        InventoryValidation.Choice(errors, nameof(ValuationMethod), ValuationMethod, InventoryChoices.ValuationMethods, "Valuation method");
    }

    internal void Apply(ItemCategory e)
    {
        if (Has(nameof(DefaultUom)))
        {
            (e.Settings ??= new()).DefaultUom = AssetMasterText.ReferenceOrNull(DefaultUom);
        }

        if (Has(nameof(ValuationMethod)))
        {
            (e.Settings ??= new()).ValuationMethod = PeopleOptions.Match(InventoryChoices.ValuationMethods, ValuationMethod);
        }

        if (Has(nameof(InspectionOnReceipt)))
        {
            e.InspectionOnReceipt = InspectionOnReceipt ?? false;
        }

        if (Has(nameof(AllowNegativeStock)))
        {
            e.AllowNegativeStock = AllowNegativeStock ?? false;
        }
    }

    internal void Fill(ItemCategory e)
    {
        DefaultUom = AssetMasterText.ReferenceDtoOrNull(e.Settings?.DefaultUom);
        ValuationMethod = e.Settings?.ValuationMethod;
        InspectionOnReceipt = e.InspectionOnReceipt;
        AllowNegativeStock = e.AllowNegativeStock;
    }
}

/// <summary>Unit of Measure screen.</summary>
public abstract record UomScreenFields : ScreenFields
{
    public MasterDataReferenceDto? BaseUom { get => Get<MasterDataReferenceDto?>(); set => Set(value); }

    public bool? AllowDecimals { get => Get<bool?>(); set => Set(value); }

    public int? DecimalPlaces { get => Get<int?>(); set => Set(value); }

    protected override void Check(Dictionary<string, string[]> errors)
    {
        AssetMasterSectionValidation.Reference(errors, nameof(BaseUom), BaseUom, "Base UOM", required: false);
        AssetMasterSectionValidation.Range(errors, nameof(DecimalPlaces), DecimalPlaces, 0, 6, "Decimal places");
    }

    internal void Apply(Uom e, double? conversionFactor)
    {
        if (Has(nameof(BaseUom)))
        {
            var conversion = e.Conversion ??= new();
            conversion.BaseUom = AssetMasterText.ReferenceOrNull(BaseUom);
            conversion.IsBaseUnit = conversion.BaseUom is null;
            e.ConversionFactor = conversion.IsBaseUnit ? 1 : conversionFactor ?? 1;
        }

        if (Has(nameof(AllowDecimals)))
        {
            (e.Settings ??= new()).AllowFractions = AllowDecimals ?? false;
        }

        if (Has(nameof(DecimalPlaces)))
        {
            (e.Settings ??= new()).DecimalPlaces = DecimalPlaces ?? 0;
        }
    }

    internal void Fill(Uom e)
    {
        BaseUom = AssetMasterText.ReferenceDtoOrNull(e.Conversion?.BaseUom);
        AllowDecimals = e.Settings?.AllowFractions ?? false;
        DecimalPlaces = e.Settings?.DecimalPlaces ?? 0;
    }
}

/// <summary>Warehouse screen.</summary>
public abstract record WarehouseScreenFields : ScreenFields
{
    public string? AddressLine1 { get => Get<string?>(); set => Set(value); }

    public string? City { get => Get<string?>(); set => Set(value); }

    public string? State { get => Get<string?>(); set => Set(value); }

    public string? PostalCode { get => Get<string?>(); set => Set(value); }

    public string? Country { get => Get<string?>(); set => Set(value); }

    public string? Phone { get => Get<string?>(); set => Set(value); }

    public string? Email { get => Get<string?>(); set => Set(value); }

    public double? AreaSqm { get => Get<double?>(); set => Set(value); }

    public string? OperatingHours { get => Get<string?>(); set => Set(value); }

    public bool? AllowTransfersOut { get => Get<bool?>(); set => Set(value); }

    protected override void Check(Dictionary<string, string[]> errors)
    {
        Text(errors, nameof(AddressLine1), AddressLine1, "Address");
        Text(errors, nameof(City), City, "City", 100);
        Text(errors, nameof(State), State, "State", 100);
        Text(errors, nameof(PostalCode), PostalCode, "Postal code", 20);
        Text(errors, nameof(Country), Country, "Country", 100);
        Text(errors, nameof(Phone), Phone, "Phone", 40);
        Text(errors, nameof(OperatingHours), OperatingHours, "Operating hours", 100);
        AssetMasterSectionValidation.Email(errors, nameof(Email), Email, "Email");
        NotNegative(errors, nameof(AreaSqm), AreaSqm, "Area");
    }

    internal void Apply(Warehouse e)
    {
        if (Has(nameof(AddressLine1)))
        {
            (e.Address ??= new()).AddressLine1 = AssetMasterText.TrimOrNull(AddressLine1);
        }

        if (Has(nameof(City)))
        {
            (e.Address ??= new()).City = AssetMasterText.TrimOrNull(City);
        }

        if (Has(nameof(State)))
        {
            (e.Address ??= new()).State = AssetMasterText.TrimOrNull(State);
        }

        if (Has(nameof(PostalCode)))
        {
            (e.Address ??= new()).PostalCode = AssetMasterText.TrimOrNull(PostalCode);
        }

        if (Has(nameof(Country)))
        {
            (e.Address ??= new()).Country = AssetMasterText.TrimOrNull(Country);
        }

        if (Has(nameof(Phone)))
        {
            e.Phone = AssetMasterText.TrimOrNull(Phone);
        }

        if (Has(nameof(Email)))
        {
            e.Email = AssetMasterText.TrimOrNull(Email);
        }

        if (Has(nameof(AreaSqm)))
        {
            e.AreaSqm = AreaSqm;
        }

        if (Has(nameof(OperatingHours)))
        {
            (e.Settings ??= new()).OperatingHours = AssetMasterText.TrimOrNull(OperatingHours);
        }

        if (Has(nameof(AllowTransfersOut)))
        {
            e.AllowTransfersOut = AllowTransfersOut ?? false;
        }
    }

    internal void Fill(Warehouse e)
    {
        AddressLine1 = e.Address?.AddressLine1;
        City = e.Address?.City;
        State = e.Address?.State;
        PostalCode = e.Address?.PostalCode;
        Country = e.Address?.Country;
        Phone = e.Phone;
        Email = e.Email;
        AreaSqm = e.AreaSqm;
        OperatingHours = e.Settings?.OperatingHours;
        AllowTransfersOut = e.AllowTransfersOut;
    }
}

/// <summary>Store screen.</summary>
public abstract record StoreScreenFields : ScreenFields
{
    public string? StoreType { get => Get<string?>(); set => Set(value); }

    public MasterDataReferenceDto? Keeper { get => Get<MasterDataReferenceDto?>(); set => Set(value); }

    public bool? TemperatureControlled { get => Get<bool?>(); set => Set(value); }

    public bool? RestrictedAccess { get => Get<bool?>(); set => Set(value); }

    protected override void Check(Dictionary<string, string[]> errors)
    {
        Text(errors, nameof(StoreType), StoreType, "Store type", 50);
        AssetMasterSectionValidation.Reference(errors, nameof(Keeper), Keeper, "Store keeper", required: false);
    }

    internal void Apply(Store e)
    {
        if (Has(nameof(StoreType)))
        {
            e.StoreType = AssetMasterText.TrimOrNull(StoreType);
        }

        if (Has(nameof(Keeper)))
        {
            e.Keeper = AssetMasterText.ReferenceOrNull(Keeper);
        }

        if (Has(nameof(TemperatureControlled)))
        {
            e.TemperatureControlled = TemperatureControlled ?? false;
        }

        if (Has(nameof(RestrictedAccess)))
        {
            e.RestrictedAccess = RestrictedAccess ?? false;
        }
    }

    internal void Fill(Store e)
    {
        StoreType = e.StoreType;
        Keeper = AssetMasterText.ReferenceDtoOrNull(e.Keeper);
        TemperatureControlled = e.TemperatureControlled;
        RestrictedAccess = e.RestrictedAccess;
    }
}

/// <summary>Bin screen.</summary>
public abstract record BinScreenFields : ScreenFields
{
    public string? Rack { get => Get<string?>(); set => Set(value); }

    public string? Shelf { get => Get<string?>(); set => Set(value); }

    public string? BinType { get => Get<string?>(); set => Set(value); }

    public double? Capacity { get => Get<double?>(); set => Set(value); }

    protected override void Check(Dictionary<string, string[]> errors)
    {
        Text(errors, nameof(Rack), Rack, "Rack", 50);
        Text(errors, nameof(Shelf), Shelf, "Shelf", 50);
        Text(errors, nameof(BinType), BinType, "Bin type", 50);
        NotNegative(errors, nameof(Capacity), Capacity, "Capacity");
    }

    internal void Apply(Bin e)
    {
        if (Has(nameof(Rack)))
        {
            e.Rack = AssetMasterText.TrimOrNull(Rack);
        }

        if (Has(nameof(Shelf)))
        {
            e.Shelf = AssetMasterText.TrimOrNull(Shelf);
        }

        if (Has(nameof(BinType)))
        {
            e.BinType = AssetMasterText.TrimOrNull(BinType);
        }

        if (Has(nameof(Capacity)))
        {
            e.Capacity = Capacity;
        }
    }

    internal void Fill(Bin e)
    {
        Rack = e.Rack;
        Shelf = e.Shelf;
        BinType = e.BinType;
        Capacity = e.Capacity;
    }
}

/// <summary>Stock Status screen.</summary>
public abstract record StockStatusScreenFields : ScreenFields
{
    public bool? CanIssue { get => Get<bool?>(); set => Set(value); }

    public bool? CanReserve { get => Get<bool?>(); set => Set(value); }

    public bool? CountsAsAvailable { get => Get<bool?>(); set => Set(value); }

    public bool? TriggersReorder { get => Get<bool?>(); set => Set(value); }

    public bool? ShowInReports { get => Get<bool?>(); set => Set(value); }

    public bool? NotifyStorekeeper { get => Get<bool?>(); set => Set(value); }

    internal void Apply(StockStatus e)
    {
        if (Has(nameof(CanIssue)))
        {
            (e.Rules ??= new()).AllowIssue = CanIssue ?? false;
        }

        if (Has(nameof(CanReserve)))
        {
            (e.Rules ??= new()).AllowReservation = CanReserve ?? false;
        }

        if (Has(nameof(CountsAsAvailable)))
        {
            (e.Rules ??= new()).CountsAsAvailable = CountsAsAvailable ?? false;
        }

        if (Has(nameof(TriggersReorder)))
        {
            (e.Rules ??= new()).TriggersReorder = TriggersReorder ?? false;
        }

        if (Has(nameof(ShowInReports)))
        {
            e.ShowInReports = ShowInReports ?? false;
        }

        if (Has(nameof(NotifyStorekeeper)))
        {
            (e.Settings ??= new()).NotifyOnChange = NotifyStorekeeper ?? false;
        }
    }

    internal void Fill(StockStatus e)
    {
        var rules = e.Rules ?? new StockStatusRules();

        CanIssue = rules.AllowIssue;
        CanReserve = rules.AllowReservation;
        CountsAsAvailable = rules.CountsAsAvailable;
        TriggersReorder = rules.TriggersReorder;
        ShowInReports = e.ShowInReports;
        NotifyStorekeeper = e.Settings?.NotifyOnChange ?? false;
    }
}
