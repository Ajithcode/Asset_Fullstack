using MongoDB.Driver;
using A360.Inventory.Domain.Entities;
using A360.Repository.Repositories;

namespace A360.Inventory.Repository.Repositories;

/// <summary>An Item Master tab list. Code and name are each unique per client.</summary>
public interface IItemMasterListRepository<TEntry> : IInventoryRepository<TEntry>
    where TEntry : ItemMasterListEntry;

public class ItemMasterListRepository<TEntry>(IMongoDatabase database, string collectionName)
    : InventoryRepository<TEntry>(database.GetCollection<TEntry>(collectionName)), IItemMasterListRepository<TEntry>, IMongoIndexConfigurator
    where TEntry : ItemMasterListEntry
{
    private readonly string _prefix = collectionName.Replace("inventory_", string.Empty);

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            Index($"ux_{_prefix}_code", Builders<TEntry>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Code), unique: true,
                partial: Builders<TEntry>.Filter.Eq(x => x.IsDeleted, false)),
            Index($"ux_{_prefix}_name", Builders<TEntry>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Name), unique: true,
                partial: Builders<TEntry>.Filter.Eq(x => x.IsDeleted, false)),
        ], cancellationToken);
}

public sealed class ItemCategoryRepository(IMongoDatabase database) : ItemMasterListRepository<ItemCategory>(database, CollectionName)
{
    public const string CollectionName = "inventory_item_categories";
}

public sealed class UnitOfMeasureRepository(IMongoDatabase database) : ItemMasterListRepository<UnitOfMeasure>(database, CollectionName)
{
    public const string CollectionName = "inventory_units_of_measure";
}

public sealed class ItemAttributeDefinitionRepository(IMongoDatabase database) : ItemMasterListRepository<ItemAttributeDefinition>(database, CollectionName)
{
    public const string CollectionName = "inventory_item_attributes";
}

public sealed class ItemGroupRepository(IMongoDatabase database) : ItemMasterListRepository<ItemGroup>(database, CollectionName)
{
    public const string CollectionName = "inventory_item_groups";
}
