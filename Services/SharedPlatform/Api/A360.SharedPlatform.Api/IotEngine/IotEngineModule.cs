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

    /// <summary>Paths that take a connection key instead of a sign-in.</summary>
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

        services.AddSingleton<IotNumbers>();
        services.AddSingleton<IotNotifier>();
        services.AddSingleton<IOutboxHandler, IotNotificationEngineHandler>();
        services.AddSingleton<TrackingDevices>();
        services.AddScoped<IotEventService>();
        services.AddScoped<IotIngestService>();
        services.AddScoped<IotConnectivityMonitor>();
        services.AddHostedService<IotMonitorWorker>();
        return services;
    }

    public static WebApplication MapIotEngineModule(this WebApplication app)
    {
        app.MapIotConnectionEndpoints();    // Device Integration
        app.MapIotDeviceEndpoints();        // Device Integration
        app.MapIotDataEndpoints();          // Data Processing
        app.MapIotEventRuleEndpoints();     // Event Management
        app.MapIotEventEndpoints();         // Event Management
        return app;
    }
}
