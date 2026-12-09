using A360.Contracts.Api.Endpoints;
using A360.Contracts.Api.Erp;
using A360.Contracts.Repository.Repositories;
using A360.Repository.Activity;
using A360.Repository.Outbox;
using A360.Repository.Repositories;
using A360.Repository.Sequences;
using A360.Repository.Settings;
using A360.Security;
using MongoDB.Driver;

namespace A360.Contracts.Api.IoC;

public static class ContractsServiceCollectionExtensions
{
    public const string ServiceName = "Contracts";

    public static IServiceCollection AddContractsApiServices(this IServiceCollection services, IConfiguration configuration)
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

        services.AddScoped<EventLogRepository>();
        services.AddScoped<IEventLogRepository>(serviceProvider => serviceProvider.GetRequiredService<EventLogRepository>());
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<EventLogRepository>());
        services.AddA360JwtAuthentication(configuration);
        services.AddA360AccessGuard(configuration, AssetContractEndpoints.Module);
        services.AddScoped<IEventLogger>(serviceProvider => new EventLogger(
            serviceProvider.GetRequiredService<IEventLogRepository>(),
            ServiceName,
            serviceProvider.GetRequiredService<ICurrentUserAccessor>(),
            serviceProvider.GetService<IHttpContextAccessor>()));

        services.AddScoped<AssetContractRepository>();
        services.AddScoped<IAssetContractRepository>(serviceProvider => serviceProvider.GetRequiredService<AssetContractRepository>());
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<AssetContractRepository>());
        services.AddScoped<CostCenterRepository>();
        services.AddScoped<ICostCenterRepository>(serviceProvider => serviceProvider.GetRequiredService<CostCenterRepository>());
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<CostCenterRepository>());
        services.AddScoped<AssetFinancialProfileRepository>();
        services.AddScoped<IAssetFinancialProfileRepository>(serviceProvider => serviceProvider.GetRequiredService<AssetFinancialProfileRepository>());
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<AssetFinancialProfileRepository>());
        services.AddScoped<AssetLookup>();
        services.AddScoped<ISequenceGenerator, MongoSequenceGenerator>();
        services.AddScoped<INumberingService, NumberingService>();

        // ERP: events wait in the shared outbox and are sent with retries; while the ERP is off they just wait.
        var erp = configuration.GetSection(ErpSettings.SectionName).Get<ErpSettings>() ?? new ErpSettings();
        services.AddSingleton(erp);
        services.AddSingleton(configuration.GetSection(OutboxSettings.SectionName).Get<OutboxSettings>() ?? new OutboxSettings());
        services.AddSingleton<IOutbox>(serviceProvider => new MongoOutbox(serviceProvider.GetRequiredService<IMongoDatabase>(), ServiceName));
        services.AddScoped<IMongoIndexConfigurator, OutboxIndexConfigurator>();
        services.AddSingleton<ErpGateway>();
        services.AddSingleton<ErpClient>();
        services.AddScoped<CostCenterSync>();
        services.AddHttpClient(ErpClient.ClientName, client =>
        {
            if (Uri.TryCreate(erp.BaseUrl?.TrimEnd('/') + "/", UriKind.Absolute, out var baseUrl))
            {
                client.BaseAddress = baseUrl;
            }

            client.Timeout = TimeSpan.FromSeconds(Math.Max(1, erp.TimeoutSeconds));
        });
        if (erp.Enabled && !string.IsNullOrWhiteSpace(erp.BaseUrl))
        {
            services.AddSingleton<IOutboxHandler, ErpOutboxHandler>();
            services.AddSingleton<OutboxDispatcher>();
            services.AddHostedService<OutboxWorker>();
        }

        services.AddHostedService<CostCenterSyncWorker>();
        services.AddHostedService<MongoIndexHostedService>();

        services.AddEndpointsApiExplorer();
        services.AddSwaggerGen(options =>
            options.SwaggerDoc("v1", new Microsoft.OpenApi.Models.OpenApiInfo { Title = "A360 Contracts & ERP API", Version = "v1" }));

        return services;
    }
}
