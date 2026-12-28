using MongoDB.Driver;
using A360.Inventory.Api.Ledger;
using A360.Inventory.Domain.Entities;
using A360.Inventory.Repository.Repositories;
using A360.Repository.Activity;
using A360.Repository.Repositories;
using A360.Repository.Sequences;
using A360.Repository.Settings;
using A360.Security;

namespace A360.Inventory.Api.IoC;

public static class InventoryServiceCollectionExtensions
{
    public static IServiceCollection AddInventoryApiServices(this IServiceCollection services, IConfiguration configuration)
    {
        var mongoDbSettings = new MongoDbSettings
        {
            ConnectionString = configuration[$"{MongoDbSettings.SectionName}:ConnectionString"] ?? string.Empty,
            DatabaseName = configuration[$"{MongoDbSettings.SectionName}:DatabaseName"] ?? string.Empty
        };
        mongoDbSettings.Validate();

        services.AddSingleton(mongoDbSettings);
        services.AddSingleton<IMongoClient>(_ => new MongoClient(mongoDbSettings.ConnectionString));
        services.AddSingleton(serviceProvider => serviceProvider.GetRequiredService<IMongoClient>().GetDatabase(mongoDbSettings.DatabaseName));

        // Sign-in, role permissions of the "Inventory" module, and the audit trail
        services.AddA360JwtAuthentication(configuration);
        services.AddA360AccessGuard(configuration, InventoryNumbers.Module);
        services.AddScoped<EventLogRepository>();
        services.AddScoped<IEventLogRepository>(sp => sp.GetRequiredService<EventLogRepository>());
        services.AddScoped<IMongoIndexConfigurator>(sp => sp.GetRequiredService<EventLogRepository>());
        services.AddScoped<IEventLogger>(sp => new EventLogger(
            sp.GetRequiredService<IEventLogRepository>(),
            InventoryNumbers.Module,
            sp.GetRequiredService<ICurrentUserAccessor>(),
            sp.GetService<IHttpContextAccessor>()));

        // The caller and the client whose records they see, resolved once per request
        services.AddScoped(sp => InventoryActor.From(sp.GetRequiredService<ICurrentUserAccessor>()));

        AddRepository<IWarehouseRepository, WarehouseRepository>(services);
        AddRepository<IStorageBinRepository, StorageBinRepository>(services);
        AddRepository<IInventoryStoreRepository, InventoryStoreRepository>(services);
        AddRepository<IStockDocumentRepository, StockDocumentRepository>(services);
        AddRepository<IItemBatchRepository, ItemBatchRepository>(services);
        AddRepository<IItemSerialRepository, ItemSerialRepository>(services);
        AddRepository<IExpiryRecordRepository, ExpiryRecordRepository>(services);
        AddRepository<IExpirySettingsRepository, ExpirySettingsRepository>(services);
        AddRepository<IReorderLevelRepository, ReorderLevelRepository>(services);
        AddRepository<IReorderSettingsRepository, ReorderSettingsRepository>(services);
        AddRepository<IInventorySettingsRepository, InventorySettingsRepository>(services);
        AddRepository<IHeldPostingRepository, HeldPostingRepository>(services);
        AddRepository<IStockReturnRepository, StockReturnRepository>(services);
        AddRepository<IPurchaseRequestRepository, PurchaseRequestRepository>(services);
        AddRepository<ISupplierRecordRepository, SupplierRecordRepository>(services);
        AddRepository<IUnitCostEntryRepository, UnitCostEntryRepository>(services);
        AddRepository<IMaterialRequestRepository, MaterialRequestRepository>(services);
        AddRepository<IInventoryItemRepository, InventoryItemRepository>(services);
        AddRepository<IStockBalanceRepository, StockBalanceRepository>(services);
        AddRepository<IStockTransactionRepository, StockTransactionRepository>(services);
        AddRepository<IStockReservationRepository, StockReservationRepository>(services);

        // Item Master tabs: Categories, Units of Measure, Attributes, Item Groups
        AddRepository<IItemMasterListRepository<ItemCategory>, ItemCategoryRepository>(services);
        AddRepository<IItemMasterListRepository<UnitOfMeasure>, UnitOfMeasureRepository>(services);
        AddRepository<IItemMasterListRepository<ItemAttributeDefinition>, ItemAttributeDefinitionRepository>(services);
        AddRepository<IItemMasterListRepository<ItemGroup>, ItemGroupRepository>(services);
        services.AddScoped<ItemMasterLists>();
        services.AddScoped<ItemCatalog>();
        services.AddScoped<Places>();
        services.AddScoped<InventoryPreferences>();
        services.AddScoped<ItemInsights>();
        services.AddScoped<StockDocuments>();
        services.AddScoped<WorkSources>();
        services.AddScoped<StockReturns>();
        services.AddScoped<ReorderLevels>();
        services.AddScoped<UnitCosts>();
        services.AddScoped<WoWipIntegration>();

        // Document numbers: Numbering Engine format → Administration sequence → GRN-yyyy-nnnnn
        services.AddScoped<ISequenceGenerator, MongoSequenceGenerator>();
        services.AddScoped<INumberingService, NumberingService>();
        services.AddScoped<InventoryNumbers>();
        services.AddScoped<StockLedger>();

        services.AddHostedService<MongoIndexHostedService>();

        services.AddEndpointsApiExplorer();
        services.AddSwaggerGen(options =>
        {
            options.SwaggerDoc("v1", new Microsoft.OpenApi.Models.OpenApiInfo { Title = "A360 Inventory API", Version = "v1" });
            options.CustomSchemaIds(type => type.FullName?.Replace('+', '.'));
        });

        return services;
    }

    private static void AddRepository<TInterface, TImplementation>(IServiceCollection services)
        where TInterface : class
        where TImplementation : class, TInterface, IMongoIndexConfigurator
    {
        services.AddScoped<TImplementation>();
        services.AddScoped<TInterface>(sp => sp.GetRequiredService<TImplementation>());
        services.AddScoped<IMongoIndexConfigurator>(sp => sp.GetRequiredService<TImplementation>());
    }
}
