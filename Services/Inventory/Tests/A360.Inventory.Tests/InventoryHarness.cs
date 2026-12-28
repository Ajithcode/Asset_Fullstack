using EphemeralMongo;
using MongoDB.Driver;
using A360.Inventory.Api.Contracts;
using A360.Inventory.Api.Ledger;
using A360.Inventory.Domain.Entities;
using A360.Inventory.Repository.Repositories;
using A360.Repository.Activity;
using A360.Repository.Repositories;
using A360.Repository.Sequences;

namespace A360.Inventory.Tests;

/// <summary>One throw-away mongod per run, as a single-node replica set so postings run in real transactions.</summary>
public sealed class MongoFixture : IAsyncLifetime
{
    private IMongoRunner? _runner;

    public IMongoClient Client { get; private set; } = null!;

    public Task InitializeAsync()
    {
        _runner = MongoRunner.Run(new MongoRunnerOptions { UseSingleNodeReplicaSet = true });
        Client = new MongoClient(_runner.ConnectionString);
        return Task.CompletedTask;
    }

    public IMongoDatabase NewDatabase() => Client.GetDatabase("inv_test_" + Guid.NewGuid().ToString("N")[..12]);

    public Task DisposeAsync()
    {
        _runner?.Dispose();
        return Task.CompletedTask;
    }
}

[CollectionDefinition(Name)]
public sealed class MongoCollection : ICollectionFixture<MongoFixture>
{
    public const string Name = "mongo";
}

public sealed class NullEventLogger : IEventLogger
{
    public Task LogAsync(string entityType, string entityId, string entityName, string action, CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task LogDetailedAsync(string entityType, string entityId, string entityName, string action, string? details, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;

    public Task LogAsync(string entityType, string entityId, string entityName, string action, EventActor performedBy, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;
}

/// <summary>Repositories, ledger and a little sample data on a fresh database.</summary>
public sealed class InventoryHarness
{
    public static readonly InventoryActor Actor = new("storekeeper", "client-1", "tenant-1");

    public required IMongoDatabase Database { get; init; }
    public required WarehouseRepository Warehouses { get; init; }
    public required StorageBinRepository Bins { get; init; }
    public required InventoryStoreRepository Stores { get; init; }
    public Places Places => new(Warehouses, Stores, Bins, Balances, Items, Preferences);
    public required StockDocumentRepository Documents { get; init; }
    public required ItemBatchRepository Batches { get; init; }
    public required ItemSerialRepository Serials { get; init; }
    public required ExpiryRecordRepository Expiries { get; init; }
    public required ExpirySettingsRepository ExpirySettings { get; init; }
    public required ReorderLevelRepository ReorderLevels { get; init; }
    public required ReorderSettingsRepository ReorderSettings { get; init; }
    public required PurchaseRequestRepository PurchaseRequests { get; init; }
    public required SupplierRecordRepository Suppliers { get; init; }
    public required UnitCostEntryRepository CostHistory { get; init; }
    public required MaterialRequestRepository MaterialRequests { get; init; }

    public WoWipIntegration Integration => new(MaterialRequests, Items, Balances, Transactions, Reservations, Ledger, Numbers, Log, HeldPostings, Preferences);

    public required InventorySettingsRepository Settings { get; init; }
    public required StockReturnRepository StockReturnRecords { get; init; }
    public required HeldPostingRepository HeldPostings { get; init; }
    public InventoryPreferences Preferences => new(Settings, Log);
    public ItemInsights Insights => new(PurchaseRequests, Preferences);
    public StockReturns Returns => new(StockReturnRecords, Transactions, StockDocuments, Ledger, Numbers, Log);

    public UnitCosts UnitCosts => new(Items, CostHistory, Balances, Transactions, Log);
    public ReorderLevels Reorder => new(ReorderLevels, ReorderSettings, PurchaseRequests, Items, Warehouses, Bins, Balances, Transactions, Numbers, Log, Insights,
        Preferences);

    public StockDocuments StockDocuments => new(Documents, Warehouses, Stores, Bins, Balances, Reservations, Items, Ledger, Numbers, Preferences,
        StockReturnRecords, Batches);
    public required InventoryItemRepository Items { get; init; }
    public required StockBalanceRepository Balances { get; init; }
    public required StockTransactionRepository Transactions { get; init; }
    public required StockReservationRepository Reservations { get; init; }
    public required StockLedger Ledger { get; init; }
    public required InventoryNumbers Numbers { get; init; }
    public required ItemMasterLists Lists { get; init; }
    public required ItemCatalog Catalog { get; init; }
    public NullEventLogger Log { get; } = new();

    public static async Task<InventoryHarness> CreateAsync(MongoFixture mongo)
    {
        var database = mongo.NewDatabase();
        var warehouses = new WarehouseRepository(database);
        var bins = new StorageBinRepository(database);
        var stores = new InventoryStoreRepository(database);
        var documents = new StockDocumentRepository(database);
        var batchRepository = new ItemBatchRepository(database);
        var serialRepository = new ItemSerialRepository(database);
        var expiryRepository = new ExpiryRecordRepository(database);
        var expirySettings = new ExpirySettingsRepository(database);
        var reorderLevels = new ReorderLevelRepository(database);
        var reorderSettings = new ReorderSettingsRepository(database);
        var purchaseRequests = new PurchaseRequestRepository(database);
        var costHistory = new UnitCostEntryRepository(database);
        var materialRequests = new MaterialRequestRepository(database);
        var settings = new InventorySettingsRepository(database);
        var stockReturns = new StockReturnRepository(database);
        var heldPostings = new HeldPostingRepository(database);
        var items = new InventoryItemRepository(database);
        var balances = new StockBalanceRepository(database);
        var transactions = new StockTransactionRepository(database);
        var reservations = new StockReservationRepository(database);

        var categories = new ItemCategoryRepository(database);
        var units = new UnitOfMeasureRepository(database);
        var attributes = new ItemAttributeDefinitionRepository(database);
        var groups = new ItemGroupRepository(database);

        IMongoIndexConfigurator[] indexed = [warehouses, stores, documents, batchRepository, serialRepository, expiryRepository, expirySettings, reorderLevels, reorderSettings, purchaseRequests, costHistory, materialRequests, settings, stockReturns, heldPostings, bins, items, balances, transactions, reservations, categories, units, attributes, groups];
        foreach (var repository in indexed) await repository.CreateIndexesAsync();

        // Collections must exist before a transaction writes to them on older servers.
        await database.CreateCollectionAsync(MongoSequenceGenerator.CollectionName);

        var numbers = new InventoryNumbers(new NumberingService(database, new MongoSequenceGenerator(database)));
        var lists = new ItemMasterLists(categories, units, attributes, groups, items);
        var ledger = new StockLedger(items, warehouses, bins, balances, transactions, reservations, mongo.Client, numbers);
        return new InventoryHarness
        {
            Database = database,
            Warehouses = warehouses,
            Bins = bins,
            Stores = stores,
            Documents = documents,
            Batches = batchRepository,
            Serials = serialRepository,
            Expiries = expiryRepository,
            ExpirySettings = expirySettings,
            ReorderLevels = reorderLevels,
            ReorderSettings = reorderSettings,
            PurchaseRequests = purchaseRequests,
            Suppliers = new SupplierRecordRepository(database),
            CostHistory = costHistory,
            MaterialRequests = materialRequests,
            Settings = settings,
            StockReturnRecords = stockReturns,
            HeldPostings = heldPostings,
            Items = items,
            Balances = balances,
            Transactions = transactions,
            Reservations = reservations,
            Numbers = numbers,
            Lists = lists,
            Catalog = new ItemCatalog(items, warehouses, balances, transactions, reservations, ledger, lists, numbers, new InventoryPreferences(settings, new NullEventLogger())),
            Ledger = ledger,
        };
    }

    public async Task<Warehouse> WarehouseAsync(string code, string? status = null)
    {
        var warehouse = new Warehouse { Code = code, Name = $"{code} store", ClientId = Actor.ClientId, Status = status ?? RecordStatuses.Active };
        return await Warehouses.CreateAsync(warehouse);
    }

    public async Task<StorageBin> BinAsync(Warehouse warehouse, string code) =>
        await Bins.CreateAsync(new StorageBin { WarehouseId = warehouse.Id, WarehouseCode = warehouse.Code, Code = code, ClientId = warehouse.ClientId, Status = RecordStatuses.Active });

    public async Task<InventoryItem> ItemAsync(string code, double reorderLevel = 0, double unitCost = 10, bool batchTracked = false, double maximum = 0)
    {
        var item = new InventoryItem
        {
            ItemCode = code, ItemName = $"{code} part", Uom = "EA", UnitCost = unitCost, ReorderLevel = reorderLevel, MaximumStock = maximum,
            BatchTracked = batchTracked, ClientId = Actor.ClientId, Status = RecordStatuses.Active,
        };
        return await Items.CreateAsync(item);
    }

    public Task<LedgerResult<StockTransaction>> PostAsync(string type, InventoryItem item, Warehouse warehouse, double quantity, double? unitCost = null,
        Warehouse? to = null, StorageBin? bin = null, StorageBin? toBin = null, string? batch = null, string? reservationId = null,
        string? sourceModule = null, string? externalReference = null) =>
        Ledger.PostAsync(new PostStockTransactionRequest(type, item.Id, null, quantity, unitCost, warehouse.Id, null, bin?.Id, null, to?.Id, null, toBin?.Id, null,
            batch, "Work Order", "WO-1", "WO-2026-001", sourceModule, externalReference, reservationId, null, null, null, null, null), Actor, default);

    public Task<StockBalance?> BalanceAsync(InventoryItem item, Warehouse warehouse, StorageBin? bin = null, string? batch = null) =>
        Balances.GetAsync(new BalanceKey(Actor.ClientId, item.Id, warehouse.Id, bin?.Id, batch));
}
