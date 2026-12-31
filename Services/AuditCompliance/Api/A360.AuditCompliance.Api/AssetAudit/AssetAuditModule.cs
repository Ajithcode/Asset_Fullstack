using A360.AuditCompliance.Api.AssetAudit.ApprovalClosure;
using A360.AuditCompliance.Api.AssetAudit.AuditCampaigns;
using A360.AuditCompliance.Api.AssetAudit.PhysicalVerification;
using A360.AuditCompliance.Api.AssetAudit.Reconciliation;
using A360.AuditCompliance.Api.AssetAudit.Shared;
using A360.AuditCompliance.Api.IoC;
using A360.AuditCompliance.Repository.AssetAudit;
using A360.Repository.Outbox;
using A360.Repository.Repositories;
using A360.Security;
using MongoDB.Driver;

namespace A360.AuditCompliance.Api.AssetAudit;

/// <summary>Audit &amp; Compliance › Asset Audit: Audit Campaign, Physical Verification, Reconciliation and Approval / Closure.</summary>
public static class AssetAuditModule
{
    public const string Route = "/api/audit-compliance/asset-audit";

    public static IServiceCollection AddAssetAudit(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton(TimeProvider.System);
        AddRepository<AuditCampaignRepository>(services);
        AddRepository<CampaignAssetRepository>(services);
        AddRepository<AuditFindingRepository>(services);
        AddRepository<AssetAuditSettingsRepository>(services);
        services.AddScoped<RegisterSource>();
        services.AddScoped<AuditCallerAccessor>();
        services.AddScoped<CampaignService>();
        services.AddScoped<RegisterUpdater>();
        services.AddScoped<AuditNotifier>();
        services.AddHostedService<AuditReminderWorker>();

        services.AddA360ServiceTokens(AuditComplianceServiceCollectionExtensions.ServiceName);
        services.AddScoped<IAssetRegister, HttpAssetRegister>();
        AddClient(services, HttpAssetRegister.ClientName, configuration["Services:AssetUrl"] ?? "http://localhost:5401/", 30);
        AddClient(services, NotificationsOutboxHandler.ClientName, configuration["Services:NotificationsUrl"] ?? "http://localhost:5530/", 10);

        services.AddSingleton(configuration.GetSection(OutboxSettings.SectionName).Get<OutboxSettings>() ?? new OutboxSettings());
        services.AddSingleton<IOutbox>(provider => new MongoOutbox(provider.GetRequiredService<IMongoDatabase>(), AuditComplianceServiceCollectionExtensions.ServiceName));
        services.AddScoped<IMongoIndexConfigurator, OutboxIndexConfigurator>();
        services.AddSingleton<IOutboxHandler, NotificationsOutboxHandler>();
        services.AddSingleton<OutboxDispatcher>();
        services.AddHostedService<OutboxWorker>();
        return services;
    }

    public static void MapAssetAudit(this IEndpointRouteBuilder routes)
    {
        var module = routes.MapGroup(Route).AddEndpointFilter<AuditEndpointFilter>();
        module.MapAuditCampaigns();
        module.MapPhysicalVerification();
        module.MapReconciliation();
        module.MapApprovalClosure();
    }

    private static void AddRepository<T>(IServiceCollection services) where T : class, IMongoIndexConfigurator
    {
        services.AddScoped<T>();
        services.AddScoped<IMongoIndexConfigurator>(provider => provider.GetRequiredService<T>());
    }

    private static void AddClient(IServiceCollection services, string name, string url, int seconds) =>
        services.AddHttpClient(name, client =>
        {
            client.BaseAddress = new Uri(url.TrimEnd('/') + "/");
            client.Timeout = TimeSpan.FromSeconds(seconds);
        }).AddA360ServiceAuthorization();
}
