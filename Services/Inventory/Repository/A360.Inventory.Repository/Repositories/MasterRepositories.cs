using MongoDB.Driver;
using A360.Inventory.Domain.Entities;
using A360.Repository.Repositories;

namespace A360.Inventory.Repository.Repositories;

public interface IWarehouseRepository : IInventoryRepository<Warehouse>;

public sealed class WarehouseRepository(IMongoDatabase database)
    : InventoryRepository<Warehouse>(database.GetCollection<Warehouse>(CollectionName)), IWarehouseRepository, IMongoIndexConfigurator
{
    public const string CollectionName = "inventory_warehouses";

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            Index("ux_inventory_warehouse_code", Builders<Warehouse>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Code), unique: true),
            Index("ix_inventory_warehouse_status", Builders<Warehouse>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Status)),
        ], cancellationToken);
}

public interface IInventoryStoreRepository : IInventoryRepository<InventoryStore>;

public sealed class InventoryStoreRepository(IMongoDatabase database)
    : InventoryRepository<InventoryStore>(database.GetCollection<InventoryStore>(CollectionName)), IInventoryStoreRepository, IMongoIndexConfigurator
{
    public const string CollectionName = "inventory_stores";

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            Index("ux_inventory_store_code", Builders<InventoryStore>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Code), unique: true),
            Index("ix_inventory_store_warehouse", Builders<InventoryStore>.IndexKeys.Ascending(x => x.WarehouseId)),
        ], cancellationToken);
}

public interface IStorageBinRepository : IInventoryRepository<StorageBin>;

public sealed class StorageBinRepository(IMongoDatabase database)
    : InventoryRepository<StorageBin>(database.GetCollection<StorageBin>(CollectionName)), IStorageBinRepository, IMongoIndexConfigurator
{
    public const string CollectionName = "inventory_bins";

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            Index("ux_inventory_bin_code", Builders<StorageBin>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.WarehouseId).Ascending(x => x.Code), unique: true),
        ], cancellationToken);
}

public interface IInventoryItemRepository : IInventoryRepository<InventoryItem>;

public sealed class InventoryItemRepository(IMongoDatabase database)
    : InventoryRepository<InventoryItem>(database.GetCollection<InventoryItem>(CollectionName)), IInventoryItemRepository, IMongoIndexConfigurator
{
    public const string CollectionName = "inventory_items";

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            Index("ux_inventory_item_code", Builders<InventoryItem>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.ItemCode), unique: true),
            Index("ix_inventory_item_category", Builders<InventoryItem>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Category)),
            Index("ix_inventory_item_master", Builders<InventoryItem>.IndexKeys.Ascending(x => x.MasterItemId)),
            Index("ix_inventory_item_assets", Builders<InventoryItem>.IndexKeys.Ascending(x => x.CompatibleAssetIds)),
        ], cancellationToken);
}

public interface IStockReservationRepository : IInventoryRepository<StockReservation>;

public sealed class StockReservationRepository(IMongoDatabase database)
    : InventoryRepository<StockReservation>(database.GetCollection<StockReservation>(CollectionName)), IStockReservationRepository, IMongoIndexConfigurator
{
    public const string CollectionName = "inventory_reservations";

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            Index("ux_inventory_reservation_number", Builders<StockReservation>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.ReservationNumber), unique: true),
            Index("ix_inventory_reservation_item", Builders<StockReservation>.IndexKeys.Ascending(x => x.ItemId).Ascending(x => x.Status)),
            Index("ix_inventory_reservation_reference", Builders<StockReservation>.IndexKeys.Ascending(x => x.ReferenceType).Ascending(x => x.ReferenceId)),
            Index("ux_inventory_reservation_external", Builders<StockReservation>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.SourceModule).Ascending(x => x.ExternalReference),
                unique: true, partial: Builders<StockReservation>.Filter.Type(x => x.ExternalReference, MongoDB.Bson.BsonType.String)),
        ], cancellationToken);
}

public interface IStockTransactionRepository : IInventoryRepository<StockTransaction>;

public sealed class StockTransactionRepository(IMongoDatabase database)
    : InventoryRepository<StockTransaction>(database.GetCollection<StockTransaction>(CollectionName)), IStockTransactionRepository, IMongoIndexConfigurator
{
    public const string CollectionName = "inventory_transactions";

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            Index("ux_inventory_transaction_number", Builders<StockTransaction>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.TransactionNumber), unique: true),
            Index("ix_inventory_transaction_date", Builders<StockTransaction>.IndexKeys.Ascending(x => x.ClientId).Descending(x => x.TransactionDate)),
            Index("ix_inventory_transaction_item", Builders<StockTransaction>.IndexKeys.Ascending(x => x.ItemId).Descending(x => x.TransactionDate)),
            Index("ix_inventory_transaction_warehouse", Builders<StockTransaction>.IndexKeys.Ascending(x => x.WarehouseId)),
            Index("ix_inventory_transaction_to_warehouse", Builders<StockTransaction>.IndexKeys.Ascending(x => x.ToWarehouseId)),
            Index("ix_inventory_transaction_reference", Builders<StockTransaction>.IndexKeys.Ascending(x => x.ReferenceType).Ascending(x => x.ReferenceId)),
            Index("ux_inventory_transaction_external", Builders<StockTransaction>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.SourceModule).Ascending(x => x.ExternalReference),
                unique: true, partial: Builders<StockTransaction>.Filter.Type(x => x.ExternalReference, MongoDB.Bson.BsonType.String)),
        ], cancellationToken);
}

public interface IStockDocumentRepository : IInventoryRepository<StockDocument>;

public sealed class StockDocumentRepository(IMongoDatabase database)
    : InventoryRepository<StockDocument>(database.GetCollection<StockDocument>(CollectionName)), IStockDocumentRepository, IMongoIndexConfigurator
{
    public const string CollectionName = "inventory_stock_documents";

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            Index("ux_inventory_stock_document_number",
                Builders<StockDocument>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Kind).Ascending(x => x.DocumentNumber), unique: true),
            Index("ix_inventory_stock_document_list",
                Builders<StockDocument>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Kind).Descending(x => x.DocumentDate)),
            Index("ix_inventory_stock_document_item", Builders<StockDocument>.IndexKeys.Ascending("lines.item_id")),
        ], cancellationToken);
}

public interface IItemBatchRepository : IInventoryRepository<ItemBatch>;

public sealed class ItemBatchRepository(IMongoDatabase database)
    : InventoryRepository<ItemBatch>(database.GetCollection<ItemBatch>(CollectionName)), IItemBatchRepository, IMongoIndexConfigurator
{
    public const string CollectionName = "inventory_batches";

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            Index("ux_inventory_batch_no", Builders<ItemBatch>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.ItemId).Ascending(x => x.BatchNo), unique: true),
            Index("ix_inventory_batch_expiry", Builders<ItemBatch>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.ExpiryDate)),
        ], cancellationToken);
}

public interface IItemSerialRepository : IInventoryRepository<ItemSerial>
{
    Task InsertManyAsync(IEnumerable<ItemSerial> serials, CancellationToken cancellationToken = default);
    Task<long> DeleteByBatchAsync(string batchId, CancellationToken cancellationToken = default);
}

public sealed class ItemSerialRepository(IMongoDatabase database)
    : InventoryRepository<ItemSerial>(database.GetCollection<ItemSerial>(CollectionName)), IItemSerialRepository, IMongoIndexConfigurator
{
    public const string CollectionName = "inventory_serials";

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            Index("ux_inventory_serial_no", Builders<ItemSerial>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.ItemId).Ascending(x => x.SerialNumber), unique: true),
            Index("ix_inventory_serial_batch", Builders<ItemSerial>.IndexKeys.Ascending(x => x.BatchId)),
        ], cancellationToken);

    public Task InsertManyAsync(IEnumerable<ItemSerial> serials, CancellationToken cancellationToken = default) =>
        Session is null ? Collection.InsertManyAsync(serials, cancellationToken: cancellationToken)
            : Collection.InsertManyAsync(Session, serials, cancellationToken: cancellationToken);

    public async Task<long> DeleteByBatchAsync(string batchId, CancellationToken cancellationToken = default) =>
        (await Collection.DeleteManyAsync(Builders<ItemSerial>.Filter.Eq(x => x.BatchId, batchId), cancellationToken)).DeletedCount;
}

public interface IExpiryRecordRepository : IInventoryRepository<ExpiryRecord>;

public sealed class ExpiryRecordRepository(IMongoDatabase database)
    : InventoryRepository<ExpiryRecord>(database.GetCollection<ExpiryRecord>(CollectionName)), IExpiryRecordRepository, IMongoIndexConfigurator
{
    public const string CollectionName = "inventory_expiry_records";

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            Index("ux_inventory_expiry_place", Builders<ExpiryRecord>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.ItemId).Ascending(x => x.BatchNo)
                .Ascending(x => x.WarehouseId).Ascending(x => x.BinId), unique: true),
            Index("ix_inventory_expiry_date", Builders<ExpiryRecord>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.ExpiryDate)),
        ], cancellationToken);
}

public interface IExpirySettingsRepository : IInventoryRepository<ExpirySettings>;

public sealed class ExpirySettingsRepository(IMongoDatabase database)
    : InventoryRepository<ExpirySettings>(database.GetCollection<ExpirySettings>(CollectionName)), IExpirySettingsRepository, IMongoIndexConfigurator
{
    public const string CollectionName = "inventory_expiry_settings";

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateOneAsync(Index("ux_inventory_expiry_settings_client", Builders<ExpirySettings>.IndexKeys.Ascending(x => x.ClientId), unique: true),
            cancellationToken: cancellationToken);
}

public interface IReorderLevelRepository : IInventoryRepository<ReorderLevel>;

public sealed class ReorderLevelRepository(IMongoDatabase database)
    : InventoryRepository<ReorderLevel>(database.GetCollection<ReorderLevel>(CollectionName)), IReorderLevelRepository, IMongoIndexConfigurator
{
    public const string CollectionName = "inventory_reorder_levels";

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateOneAsync(Index("ux_inventory_reorder_level", Builders<ReorderLevel>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.ItemId)
            .Ascending(x => x.WarehouseId), unique: true), cancellationToken: cancellationToken);
}

public interface IReorderSettingsRepository : IInventoryRepository<ReorderSettings>;

public sealed class ReorderSettingsRepository(IMongoDatabase database)
    : InventoryRepository<ReorderSettings>(database.GetCollection<ReorderSettings>(CollectionName)), IReorderSettingsRepository, IMongoIndexConfigurator
{
    public const string CollectionName = "inventory_reorder_settings";

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateOneAsync(Index("ux_inventory_reorder_settings_client", Builders<ReorderSettings>.IndexKeys.Ascending(x => x.ClientId), unique: true),
            cancellationToken: cancellationToken);
}

public interface IInventorySettingsRepository : IInventoryRepository<InventorySettings>;

public sealed class InventorySettingsRepository(IMongoDatabase database)
    : InventoryRepository<InventorySettings>(database.GetCollection<InventorySettings>(CollectionName)), IInventorySettingsRepository, IMongoIndexConfigurator
{
    public const string CollectionName = "inventory_settings";

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateOneAsync(Index("ux_inventory_settings_client", Builders<InventorySettings>.IndexKeys.Ascending(x => x.ClientId), unique: true),
            cancellationToken: cancellationToken);
}

public interface IHeldPostingRepository : IInventoryRepository<HeldPosting>;

public sealed class HeldPostingRepository(IMongoDatabase database)
    : InventoryRepository<HeldPosting>(database.GetCollection<HeldPosting>(CollectionName)), IHeldPostingRepository, IMongoIndexConfigurator
{
    public const string CollectionName = "inventory_held_postings";

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateOneAsync(Index("ix_inventory_held_posting_client", Builders<HeldPosting>.IndexKeys.Ascending(x => x.ClientId).Descending(x => x.CreatedAt)),
            cancellationToken: cancellationToken);
}

public interface IStockReturnRepository : IInventoryRepository<StockReturn>;

public sealed class StockReturnRepository(IMongoDatabase database)
    : InventoryRepository<StockReturn>(database.GetCollection<StockReturn>(CollectionName)), IStockReturnRepository, IMongoIndexConfigurator
{
    public const string CollectionName = "inventory_stock_returns";

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            Index("ux_inventory_stock_return_number", Builders<StockReturn>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.ReturnNumber), unique: true),
            Index("ux_inventory_stock_return_line", Builders<StockReturn>.IndexKeys.Ascending(x => x.IssueId).Ascending(x => x.LineNo).Ascending(x => x.Sequence),
                unique: true),
        ], cancellationToken);
}

public interface IPurchaseRequestRepository : IInventoryRepository<InventoryPurchaseRequest>;

public sealed class PurchaseRequestRepository(IMongoDatabase database)
    : InventoryRepository<InventoryPurchaseRequest>(database.GetCollection<InventoryPurchaseRequest>(CollectionName)), IPurchaseRequestRepository,
        IMongoIndexConfigurator
{
    public const string CollectionName = "inventory_purchase_requests";

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateOneAsync(Index("ux_inventory_pr_number", Builders<InventoryPurchaseRequest>.IndexKeys.Ascending(x => x.ClientId)
            .Ascending(x => x.RequestNumber), unique: true), cancellationToken: cancellationToken);
}

public interface ISupplierRecordRepository : IInventoryRepository<SupplierRecord>;

/// <summary>Master Data Management's supplier collection; MDM owns its indexes.</summary>
public sealed class SupplierRecordRepository(IMongoDatabase database)
    : InventoryRepository<SupplierRecord>(database.GetCollection<SupplierRecord>(SupplierRecord.CollectionName)), ISupplierRecordRepository, IMongoIndexConfigurator
{
    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
}

public interface IUnitCostEntryRepository : IInventoryRepository<UnitCostEntry>;

public sealed class UnitCostEntryRepository(IMongoDatabase database)
    : InventoryRepository<UnitCostEntry>(database.GetCollection<UnitCostEntry>(CollectionName)), IUnitCostEntryRepository, IMongoIndexConfigurator
{
    public const string CollectionName = "inventory_unit_cost_history";

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateOneAsync(Index("ix_inventory_unit_cost_item", Builders<UnitCostEntry>.IndexKeys.Ascending(x => x.ItemId)
            .Descending(x => x.EffectiveDate)), cancellationToken: cancellationToken);
}

public interface IMaterialRequestRepository : IInventoryRepository<MaterialRequest>;

public sealed class MaterialRequestRepository(IMongoDatabase database)
    : InventoryRepository<MaterialRequest>(database.GetCollection<MaterialRequest>(CollectionName)), IMaterialRequestRepository, IMongoIndexConfigurator
{
    public const string CollectionName = "inventory_material_requests";

    public Task CreateIndexesAsync(CancellationToken cancellationToken = default) =>
        Collection.Indexes.CreateManyAsync(
        [
            Index("ux_inventory_mr_number", Builders<MaterialRequest>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.RequestNumber), unique: true),
            Index("ix_inventory_mr_source", Builders<MaterialRequest>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Source).Ascending(x => x.RequestStatus)),
            Index("ux_inventory_mr_external", Builders<MaterialRequest>.IndexKeys.Ascending(x => x.ClientId).Ascending(x => x.Source).Ascending(x => x.ExternalReference),
                unique: true, partial: Builders<MaterialRequest>.Filter.Type(x => x.ExternalReference, MongoDB.Bson.BsonType.String)),
        ], cancellationToken);
}
