using A360.Repository.Outbox;
using A360.Repository.Repositories;
using MongoDB.Driver;

namespace A360.SharedPlatform.Api.IotEngine;

/// <summary>
/// Shared Platform Services › IoT Engine. One module with three sub-modules, each in its own folder:
/// <list type="bullet">
/// <item>DeviceIntegration — connections (gateways, network servers, fleets) with their ingest keys, and the devices behind
/// them: what they measure and what they belong to; connectivity (Online / Offline): /api/iot-engine/connections,
/// /api/iot-engine/devices</item>
/// <item>DataProcessing — the ingest pipeline (key-authenticated, no sign-in): match device, check, calibrate, range-check,
/// keep once per message id; readings, aggregates, set-aside messages and pipeline figures: /api/iot-engine/ingest,
/// /api/iot-engine/readings, /api/iot-engine/rejections, /api/iot-engine/processing</item>
/// <item>EventManagement — rules (threshold for N readings in a row, device offline) and the events they raise: told
/// in-app and to the Notification Engine, acknowledged, resolved by hand or automatically: /api/iot-engine/rules,
/// /api/iot-engine/events</item>
/// </list>
/// Shared holds settings, numbering, keys, the Tracking look-up and the notifier.
/// </summary>
public static class IotEngineModule
{
    public const string Name = "IoT Engine";

    /// <summary>Paths that take a connection key instead of a sign-in (prefix: also /api/iot-engine/ingest/raw).</summary>
    public static readonly string[] PublicPaths = [IotConnectionEndpoints.IngestPath];

    public static IServiceCollection AddIotEngineModule(this IServiceCollection services, IConfiguration configuration)
    {
        var settings = configuration.GetSection(IotEngineSettings.SectionName).Get<IotEngineSettings>() ?? new IotEngineSettings();
        services.AddSingleton(settings);

        services.AddScoped<IotConnectionRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<IotConnectionRepository>());
        services.AddScoped<IotDeviceRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<IotDeviceRepository>());
        services.AddScoped(serviceProvider => new IotReadingRepository(serviceProvider.GetRequiredService<IMongoDatabase>(), settings.ReadingRetentionDays));
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<IotReadingRepository>());
        services.AddScoped(serviceProvider => new IotRejectionRepository(serviceProvider.GetRequiredService<IMongoDatabase>(), settings.RejectionRetentionDays));
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<IotRejectionRepository>());
        services.AddScoped<IotEventRuleRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<IotEventRuleRepository>());
        services.AddScoped<IotRuleStateRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<IotRuleStateRepository>());
        services.AddScoped<IotEventRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<IotEventRepository>());

        services.AddScoped(serviceProvider => new IotIntegrationLogRepository(serviceProvider.GetRequiredService<IMongoDatabase>(), settings.LogRetentionDays));
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<IotIntegrationLogRepository>());
        services.AddScoped<IotClientSettingsRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<IotClientSettingsRepository>());
        services.AddScoped<IotPipelineRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<IotPipelineRepository>());
        services.AddScoped<IotRollupRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<IotRollupRepository>());
        services.AddScoped<IotProcessingService>();
        services.AddScoped<IotDataKeeper>();
        services.AddScoped<IotRuleLookups>();
        services.AddScoped<IotEscalationService>();
        services.AddSingleton<IotPeople>();
        services.AddScoped<IotIntegrationLogger>();
        services.AddScoped<IotSettingsService>();
        services.AddScoped<IotOverviewService>();
        services.AddScoped<IotMappingService>();
        services.AddSingleton<IotSites>();
        services.AddSingleton<IotPeopleDirectory>();

        services.AddSingleton<IotNumbers>();
        services.AddSingleton<IotNotifier>();
        services.AddSingleton<IOutboxHandler, IotNotificationEngineHandler>();
        services.AddSingleton<IOutboxHandler, IotEventChannelHandler>();
        services.AddSingleton<IOutboxHandler, IotIncidentHandler>();
        services.AddSingleton<TrackingDevices>();
        services.AddScoped<IotEventService>();
        services.AddScoped(serviceProvider => new IotIngestService(
            serviceProvider.GetRequiredService<IotConnectionRepository>(), serviceProvider.GetRequiredService<IotDeviceRepository>(),
            serviceProvider.GetRequiredService<IotReadingRepository>(), serviceProvider.GetRequiredService<IotRejectionRepository>(),
            serviceProvider.GetRequiredService<IotEventRuleRepository>(), serviceProvider.GetRequiredService<IotEventService>(),
            serviceProvider.GetRequiredService<IotNumbers>(), settings, serviceProvider.GetService<ILogger<IotIngestService>>(), null,
            serviceProvider.GetRequiredService<IotIntegrationLogger>(), serviceProvider.GetRequiredService<IotSettingsService>(),
            serviceProvider.GetRequiredService<IotPipelineRepository>()));
        services.AddScoped<IotConnectivityMonitor>();
        services.AddHostedService<IotMonitorWorker>();
        services.AddHostedService<IotKeeperWorker>();
        return services;
    }

    public static WebApplication MapIotEngineModule(this WebApplication app)
    {
        app.MapIotConnectionEndpoints();    // Device Integration
        app.MapIotDeviceEndpoints();        // Device Integration
        app.MapIotIntegrationEndpoints();   // Device Integration screen: cards, protocols, registry, onboarding, data mapping, logs, settings
        app.MapIotDataEndpoints();          // Data Processing
        app.MapIotProcessingScreenEndpoints(); // Data Processing screen: figures, steps, outputs, storage, settings
        app.MapIotEventRuleEndpoints();     // Event Management
        app.MapIotEventScreenEndpoints();   // Event Management screen: list, figures, configuration, storage, settings
        app.MapIotEventEndpoints();         // Event Management
        return app;
    }
}
