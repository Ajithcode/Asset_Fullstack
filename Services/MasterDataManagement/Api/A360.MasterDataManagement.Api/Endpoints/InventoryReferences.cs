using A360.MasterDataManagement.Api.Contracts;
using A360.MasterDataManagement.Domain.Entities;
using A360.MasterDataManagement.Domain.ValueObjects;
using A360.MasterDataManagement.Repository.Repositories;
using A360.Repository.Repositories;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.MasterDataManagement.Api.Endpoints;

/// <summary>
/// Where a record is pointed at: a single reference at Path, or (IsList) a list at Path whose elements are
/// references themselves (Element null) or hold one under Element.
/// </summary>
internal sealed record ReferenceUse(string Collection, string Path, string? Element = null, bool IsList = false)
{
    public string IdPath => IsList && Element is not null ? $"{Path}.{Element}" : Path;
}

/// <summary>Cross-record upkeep for the Inventory masters (items, categories, UOMs, warehouses, stock statuses).</summary>
internal static class InventoryReferences
{
    public static readonly ReferenceUse[] WarehouseUses = [new(ItemRepository.CollectionName, "inventory.default_warehouse")];
    public static readonly ReferenceUse[] StoreUses = [new(ItemRepository.CollectionName, "inventory.default_store")];
    public static readonly ReferenceUse[] BinUses = [new(ItemRepository.CollectionName, "inventory.default_bin")];
    public static readonly ReferenceUse[] SupplierUses = [new(ItemRepository.CollectionName, "financial.preferred_supplier")];
    public static readonly ReferenceUse[] ManufacturerUses = [new(ItemRepository.CollectionName, "additional.manufacturer")];
    public static readonly ReferenceUse[] StockStatusUses = [new(WarehouseRepository.CollectionName, "settings.default_stock_status")];

    public static readonly ReferenceUse[] UomUses =
    [
        new(ItemCategoryRepository.CollectionName, "settings.default_uom"),
        new(UomRepository.CollectionName, "conversion.base_uom"),
        new(UomRepository.CollectionName, "conversion.conversions", "to_uom", IsList: true)
    ];

    // Renamed with the item; on delete, alternates are removed but supplier products block it.
    public static readonly ReferenceUse AlternateItemUse = new(ItemRepository.CollectionName, "additional.alternate_items", IsList: true);
    public static readonly ReferenceUse SupplierProductUse = new(SupplierRepository.CollectionName, "products", "item", IsList: true);

    public static readonly ReferenceUse SupplierCategoryUse = new(SupplierRepository.CollectionName, "item_categories", IsList: true);
    public static readonly ReferenceUse CompatibleAssetTypeUse = new(ItemRepository.CollectionName, "additional.compatible_asset_types", IsList: true);

    public static async Task<bool> InUseAsync(IMongoDatabase database, IEnumerable<ReferenceUse> uses, string id, CancellationToken cancellationToken)
    {
        foreach (var use in uses)
        {
            if (await PeopleReferenceUsage.AnyAsync(database, use.Collection, use.IdPath, id, cancellationToken))
            {
                return true;
            }
        }

        return false;
    }

    public static async Task RenameAsync(IMongoDatabase database, IEnumerable<ReferenceUse> uses, string id, string name, CancellationToken cancellationToken)
    {
        foreach (var use in uses)
        {
            if (use.IsList)
            {
                await PeopleReferenceUsage.RenameInListAsync(database, use.Collection, use.Path, use.Element, id, name, cancellationToken);
            }
            else
            {
                await PeopleReferenceUsage.RenameAsync(database, use.Collection, use.Path, id, name, cancellationToken);
            }
        }
    }

    public static Task RemoveFromListAsync(IMongoDatabase database, ReferenceUse use, string id, CancellationToken cancellationToken) =>
        PeopleReferenceUsage.RemoveFromListAsync(database, use.Collection, use.Path, use.Element, id, cancellationToken);

    /// <summary>Every value of a code field for the client, for working out the next code.</summary>
    public static async Task<IReadOnlyCollection<string>> CodesAsync(
        IMongoDatabase database, string collection, string field, string? clientId, CancellationToken cancellationToken)
    {
        return await (await database.GetCollection<BsonDocument>(collection)
                .DistinctAsync<string>(field, Builders<BsonDocument>.Filter.Eq("client_id", clientId is null ? (BsonValue)BsonNull.Value : clientId), cancellationToken: cancellationToken))
            .ToListAsync(cancellationToken);
    }

    // ---- Resolving what a form picked ----

    private static async Task<(T? Entity, IResult? Error)> FindAsync<T>(
        MasterDataReference? reference, string label, Func<string, CancellationToken, Task<T?>> getById, Func<T, string> nameOf, CancellationToken cancellationToken)
        where T : class
    {
        if (reference is null || string.IsNullOrWhiteSpace(reference.Id))
        {
            return (null, null);
        }

        var entity = MongoObjectId.IsValid(reference.Id) ? await getById(reference.Id, cancellationToken) : null;

        if (entity is null)
        {
            return (null, Results.BadRequest(new { message = $"{label} '{reference.Id}' was not found." }));
        }

        reference.Name = nameOf(entity);
        return (entity, null);
    }

    /// <summary>Item tabs: the category takes items, the store is in the warehouse and the bin in the store, and every pick exists.</summary>
    public static async Task<IResult?> ResolveItemAsync(Item item, InventoryLookups lookups, CancellationToken cancellationToken)
    {
        if (item.Category?.Id is { Length: > 0 } categoryId && MongoObjectId.IsValid(categoryId)
            && await lookups.Categories.GetByIdAsync(categoryId, cancellationToken) is { Hierarchy.AllowItems: false } category)
        {
            return Results.BadRequest(new { message = $"Category '{category.CategoryName}' only takes sub-categories; pick one of them for the item." });
        }

        if (item.Inventory is { } inventory)
        {
            var (_, warehouseError) = await FindAsync(inventory.DefaultWarehouse, "Warehouse", lookups.Warehouses.GetByIdAsync, w => w.WarehouseName, cancellationToken);
            var (store, storeError) = await FindAsync(inventory.DefaultStore, "Store", lookups.Stores.GetByIdAsync, s => s.StoreName, cancellationToken);
            var (bin, binError) = await FindAsync(inventory.DefaultBin, "Bin", lookups.Bins.GetByIdAsync, b => b.BinName, cancellationToken);

            if ((warehouseError ?? storeError ?? binError) is { } error)
            {
                return error;
            }

            if (store is not null && store.Warehouse?.Id != inventory.DefaultWarehouse?.Id)
            {
                return Results.BadRequest(new { message = $"Store '{store.StoreName}' is not in warehouse '{inventory.DefaultWarehouse?.Name}'." });
            }

            if (bin is not null && bin.Store?.Id != inventory.DefaultStore?.Id)
            {
                return Results.BadRequest(new { message = $"Bin '{bin.BinName}' is not in store '{inventory.DefaultStore?.Name}'." });
            }
        }

        if (item.Financial is { } financial
            && (await FindAsync(financial.PreferredSupplier, "Supplier", lookups.Suppliers.GetByIdAsync, s => s.SupplierName, cancellationToken)).Error is { } supplierError)
        {
            return supplierError;
        }

        if (item.Additional is { } additional)
        {
            await ScreenLinks.ManufacturerAsync(lookups.Database, item.ClientId, additional.Manufacturer, cancellationToken);

            if ((await FindAsync(additional.Manufacturer, "Manufacturer", lookups.Manufacturers.GetByIdAsync, m => m.ManufacturerName, cancellationToken)).Error is { } manufacturerError)
            {
                return manufacturerError;
            }

            additional.AlternateItems.RemoveAll(alternate => !string.IsNullOrEmpty(item.Id) && alternate.Id == item.Id);

            return await PeopleReferences.ResolveAllAsync(additional.CompatibleAssetTypes, "Asset type", lookups.AssetTypes.GetByIdAsync, type => type.AssetTypeName, cancellationToken)
                ?? await PeopleReferences.ResolveAllAsync(additional.AlternateItems, "Item", lookups.Items.GetByIdAsync, other => other.ItemName, cancellationToken);
        }

        return null;
    }

    /// <summary>Item category: the parent allows sub-categories; the default UOM exists.</summary>
    public static async Task<IResult?> ResolveCategoryAsync(ItemCategory category, InventoryLookups lookups, CancellationToken cancellationToken)
    {
        if (category.ParentCategory?.Id is { Length: > 0 } parentId && MongoObjectId.IsValid(parentId)
            && await lookups.Categories.GetByIdAsync(parentId, cancellationToken) is { Hierarchy.AllowSubCategories: false } parent)
        {
            return Results.BadRequest(new { message = $"Category '{parent.CategoryName}' does not allow sub-categories." });
        }

        return category.Settings is { } settings
            ? (await FindAsync(settings.DefaultUom, "UOM", lookups.Uoms.GetByIdAsync, u => u.UomName, cancellationToken)).Error
            : null;
    }

    /// <summary>UOM conversion: the base UOM is another UOM of the same type; every conversion target exists.</summary>
    public static async Task<IResult?> ResolveUomAsync(Uom uom, InventoryLookups lookups, CancellationToken cancellationToken)
    {
        if (uom.Conversion is not { } conversion)
        {
            return null;
        }

        if (!string.IsNullOrEmpty(uom.Id)
            && (conversion.BaseUom?.Id == uom.Id || conversion.Conversions.Any(entry => entry.ToUom.Id == uom.Id)))
        {
            return Results.BadRequest(new { message = "A UOM cannot convert to itself." });
        }

        var (baseUom, baseError) = await FindAsync(conversion.BaseUom, "UOM", lookups.Uoms.GetByIdAsync, u => u.UomName, cancellationToken);

        if (baseError is not null)
        {
            return baseError;
        }

        if (baseUom is not null && !string.Equals(baseUom.Type, uom.Type, StringComparison.OrdinalIgnoreCase))
        {
            return Results.BadRequest(new { message = $"The base UOM must be of the same type ({uom.Type}); '{baseUom.UomName}' is {baseUom.Type}." });
        }

        return await PeopleReferences.ResolveAllAsync(conversion.Conversions.Select(entry => entry.ToUom), "UOM", lookups.Uoms.GetByIdAsync, u => u.UomName, cancellationToken);
    }

    /// <summary>Warehouse settings: site and default stock status exist.</summary>
    public static async Task<IResult?> ResolveWarehouseAsync(Warehouse warehouse, InventoryLookups lookups, CancellationToken cancellationToken)
    {
        if (warehouse.Settings is not { } settings)
        {
            return null;
        }

        return await MasterDataReferenceResolver.ResolveSiteAsync(settings.Site, lookups.Sites, cancellationToken)
            ?? (await FindAsync(settings.DefaultStockStatus, "Stock status", lookups.StockStatuses.GetByIdAsync, s => s.StatusName, cancellationToken)).Error;
    }

    // ---- Item category hierarchy numbers ----

    /// <summary>Responses with Level, Path, SubCategoryCount and ItemCount filled in.</summary>
    public static async Task<List<ItemCategoryResponse>> CategoryResponsesAsync(
        IReadOnlyCollection<ItemCategory> categories, InventoryLookups lookups, CancellationToken cancellationToken)
    {
        // Every category of the clients involved, to walk up the parents and count children.
        var all = new Dictionary<string, ItemCategory>();

        foreach (var clientId in categories.Select(category => category.ClientId).Distinct())
        {
            foreach (var category in await lookups.Categories.SearchAsync(new ItemCategoryFilter(null, null, null, clientId), cancellationToken))
            {
                all[category.Id] = category;
            }
        }

        var childCounts = all.Values
            .Where(category => category.ParentCategory?.Id is not null)
            .GroupBy(category => category.ParentCategory!.Id!)
            .ToDictionary(group => group.Key, group => group.Count());

        var itemCounts = new Dictionary<string, int>();
        var counts = await lookups.Database.GetCollection<BsonDocument>(ItemRepository.CollectionName)
            .Aggregate()
            .Match(Builders<BsonDocument>.Filter.In("category.id", categories.Select(category => category.Id)))
            .Group(new BsonDocument { { "_id", "$category.id" }, { "count", new BsonDocument("$sum", 1) } })
            .ToListAsync(cancellationToken);

        foreach (var count in counts)
        {
            itemCounts[count["_id"].AsString] = count["count"].ToInt32();
        }

        return categories
            .Select(category =>
            {
                var ancestors = new List<string>();
                var parentId = category.ParentCategory?.Id;

                for (var depth = 0; parentId is not null && all.TryGetValue(parentId, out var parent) && depth < 20; depth++)
                {
                    ancestors.Insert(0, parent.CategoryName);
                    parentId = parent.ParentCategory?.Id;
                }

                return ItemCategoryResponse.FromEntity(category, ancestors, childCounts.GetValueOrDefault(category.Id), itemCounts.GetValueOrDefault(category.Id));
            })
            .ToList();
    }
}

/// <summary>The masters the Inventory forms pick from, plus the database for cross-record upkeep.</summary>
public sealed record InventoryLookups(
    IItemCategoryRepository Categories,
    IUomRepository Uoms,
    IWarehouseRepository Warehouses,
    IStoreRepository Stores,
    IBinRepository Bins,
    ISupplierRepository Suppliers,
    IManufacturerRepository Manufacturers,
    IAssetTypeRepository AssetTypes,
    IItemRepository Items,
    ISiteRepository Sites,
    IStockStatusRepository StockStatuses,
    IMongoDatabase Database);
