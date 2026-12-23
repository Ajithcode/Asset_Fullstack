 using A360.Repository.Outbox;
using A360.Repository.Repositories;
using MongoDB.Driver;

namespace A360.SharedPlatform.Api.IntegrationEngine;

/// <summary>
/// Shared Platform Services › Integration Engine. One module with four sub-modules, each in its own folder:
/// <list type="bullet">
/// <item>ThirdPartySystems — the outside systems (address, sign-in with the secret kept encrypted, headers, contact) and
/// their health, checked on a schedule: /api/integration-engine/systems</item>
/// <item>Apis — the API operations the platform calls, inbound keys outside systems push with, and the log of every call
/// in and out: /api/integration-engine/apis, /api/integration-engine/api-keys, /api/integration-engine/call-logs</item>
/// <item>ErpIntegration — ERP connectors (per document type: API, field mapping, where the ERP number comes back) and
/// postings: once per idempotency key, retried, ERP number kept: /api/integration-engine/erp/connectors,
/// /api/integration-engine/erp/postings</item>
/// <item>Screens (2026-12-17): API Catalogue of Asset360's own APIs (/catalogue, /catalogue-consumers), Third-Party Systems
/// (/third-party-systems), ERP Integration (/erp/connections, /erp/flows, /erp/overview, …) and Data Sync (/sync/board, …).
/// Integration flows and data sync jobs are the same sync jobs.</item>
/// <item>DataSync — jobs keeping records in step with a system (pulled on a schedule, full or incremental; pushed in with a
/// key; or sent out), the records they keep and their runs: /api/integration-engine/sync/jobs, /api/integration-engine/sync/runs,
/// /api/integration-engine/inbound</item>
/// </list>
/// Separate from Administration › Integrations and the Contracts &amp; ERP connector, which stay as they are. Shared holds
/// settings, numbering, secrets, field mapping, the HTTP caller with its network guard, and the notifier.
/// </summary>
public static class IntegrationEngineModule
{
    public const string Name = "Integration Engine";

    /// <summary>Paths that take an API key instead of a sign-in.</summary>
    public static readonly string[] PublicPaths = [SyncInboundEndpoints.InboundPath];

    public static IServiceCollection AddIntegrationEngineModule(this IServiceCollection services, IConfiguration configuration)
    {
        var settings = configuration.GetSection(IntegrationEngineSettings.SectionName).Get<IntegrationEngineSettings>() ?? new IntegrationEngineSettings();
        services.AddSingleton(settings);
        services.AddSingleton(IntegrationSecrets.From(configuration, settings));

        services.AddScoped<IntegrationSystemRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<IntegrationSystemRepository>());
        services.AddScoped<IntegrationEndpointRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<IntegrationEndpointRepository>());
        services.AddScoped<IntegrationApiKeyRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<IntegrationApiKeyRepository>());
        services.AddScoped(serviceProvider => new IntegrationCallLogRepository(serviceProvider.GetRequiredService<IMongoDatabase>(), settings.CallLogRetentionDays));
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<IntegrationCallLogRepository>());
        services.AddScoped<ErpConnectorRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<ErpConnectorRepository>());
        services.AddScoped<ErpPostingRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<ErpPostingRepository>());
        services.AddScoped<SyncJobRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<SyncJobRepository>());
        services.AddScoped<SyncRecordRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<SyncRecordRepository>());
        services.AddScoped<SyncRunRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<SyncRunRepository>());
        services.AddScoped<ApiCatalogueRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<ApiCatalogueRepository>());
        services.AddScoped<ApiConsumerRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<ApiConsumerRepository>());
        services.AddScoped<ApiUsageRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<ApiUsageRepository>());
        services.AddScoped<ApiTestCallRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<ApiTestCallRepository>());

        services.AddScoped<IntegrationOptionsRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<IntegrationOptionsRepository>());

        services.AddHttpClient(IntegrationHttp.ClientName, client => client.Timeout = TimeSpan.FromMinutes(6))
            .ConfigurePrimaryHttpMessageHandler(() => IntegrationNetworkGuard.Handler(settings));

        // Test API calls go only to the configured catalogue address (usually the gateway), never following redirects.
        services.AddHttpClient(ApiCatalogueEndpoints.TestClientName, client => client.Timeout = TimeSpan.FromMinutes(3))
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false });

        services.AddSingleton<IntegrationNumbers>();
        services.AddSingleton<IntegrationNotifier>();
        services.AddSingleton<IOutboxHandler, IntegrationNotificationEngineHandler>();
        services.AddScoped<IntegrationHttp>();
        services.AddScoped<IntegrationHealthMonitor>();
        services.AddScoped<IntegrationActivity>();
        services.AddScoped<ErpPostingService>();
        services.AddScoped<SyncService>();
        services.AddScoped<SyncInboundService>();
        services.AddScoped<IntegrationBroker>();
        services.AddHostedService<IntegrationWorker>();
        return services;
    }

    public static WebApplication MapIntegrationEngineModule(this WebApplication app)
    {
        app.MapIntegrationSystemEndpoints();    // Third-party Systems
        app.MapIntegrationEndpointEndpoints();  // APIs
        app.MapIntegrationApiKeyEndpoints();    // APIs
        app.MapIntegrationCallLogEndpoints();   // APIs
        app.MapErpConnectorEndpoints();         // ERP Integration
        app.MapErpPostingEndpoints();           // ERP Integration
        app.MapSyncJobEndpoints();              // Data Sync
        app.MapSyncInboundEndpoints();          // Data Sync
        app.MapApiCatalogueEndpoints();         // APIs screen: API Catalogue, consumers, usage, tests
        app.MapThirdPartyScreenEndpoints();     // Third-Party Systems screen
        app.MapErpScreenEndpoints();            // ERP Integration screen
        app.MapSyncScreenEndpoints();           // Data Sync screen
        app.MapIntegrationSectionEndpoints();   // the tabs every screen shares: Connectors, Message Broker, Logs & Monitoring, Settings
        return app;
    }
}

/// <summary>Runs scheduled sync jobs, ERP posting tries and system health checks in the background.</summary>
public sealed class IntegrationWorker(IServiceScopeFactory scopes, IntegrationEngineSettings settings, ILogger<IntegrationWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!settings.WorkerEnabled) return;

        while (!stoppingToken.IsCancellationRequested)
        {
            await StepAsync("sync jobs", async services =>
            {
                var ran = await services.GetRequiredService<SyncService>().RunDueAsync(10, stoppingToken);
                if (ran > 0) logger.LogInformation("Integration Engine: {Runs} sync run(s) done.", ran);
            }, stoppingToken);
            await StepAsync("ERP postings", async services =>
            {
                var tried = await services.GetRequiredService<ErpPostingService>().ProcessDueAsync(20, stoppingToken);
                if (tried > 0) logger.LogInformation("Integration Engine: {Postings} ERP posting(s) tried.", tried);
            }, stoppingToken);
            await StepAsync("health checks", async services =>
            {
                var (checkedCount, failed) = await services.GetRequiredService<IntegrationHealthMonitor>().CheckDueAsync(stoppingToken);
                if (failed > 0) logger.LogWarning("Integration Engine: {Failed} of {Checked} system(s) failed their health check.", failed, checkedCount);
            }, stoppingToken);

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(Math.Max(10, settings.WorkerScanSeconds)), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private async Task StepAsync(string what, Func<IServiceProvider, Task> step, CancellationToken stoppingToken)
    {
        try
        {
            using var scope = scopes.CreateScope();
            await step(scope.ServiceProvider);
        }
        catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
        {
            logger.LogWarning(exception, "Integration Engine {What} failed; retrying next run.", what);
        }
    }
}
