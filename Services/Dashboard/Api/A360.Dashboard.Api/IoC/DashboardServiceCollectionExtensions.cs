using MongoDB.Driver;
using A360.Dashboard.Api.AlertsNotifications;
using A360.Dashboard.Api.AssetOverview;
using A360.Dashboard.Api.ComplianceOverview;
using A360.Dashboard.Api.Executive;
using A360.Dashboard.Api.FinancialOverview;
using A360.Dashboard.Api.InspectionOverview;
using A360.Dashboard.Api.IotTracking;
using A360.Dashboard.Api.KpisInsights;
using A360.Dashboard.Api.MaintenanceOverview;
using A360.Dashboard.Api.MyTasks;
using A360.Dashboard.Api.Mobile;
using A360.Dashboard.Api.ReportsOverview;
using A360.Dashboard.Api.Scope;
using A360.Dashboard.Repository.AlertsNotifications;
using A360.Dashboard.Repository.AssetOverview;
using A360.Dashboard.Repository.ComplianceOverview;
using A360.Dashboard.Repository.Executive;
using A360.Dashboard.Repository.FinancialOverview;
using A360.Dashboard.Repository.InspectionOverview;
using A360.Dashboard.Repository.IotTracking;
using A360.Dashboard.Repository.KpisInsights;
using A360.Dashboard.Repository.MaintenanceOverview;
using A360.Dashboard.Repository.MyTasks;
using A360.Dashboard.Repository.Mobile;
using A360.Dashboard.Repository.ReportsOverview;
using A360.Dashboard.Repository.Repositories;
using A360.Dashboard.Repository.Scope;
using A360.Repository.Activity;
using A360.Repository.Repositories;
using A360.Repository.Settings;
using A360.Security;

namespace A360.Dashboard.Api.IoC;

public static class DashboardServiceCollectionExtensions
{
    public static IServiceCollection AddDashboardApiServices(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var mongoDbSettings = new MongoDbSettings
        {
            ConnectionString = configuration[$"{MongoDbSettings.SectionName}:ConnectionString"] ?? string.Empty,
            DatabaseName = configuration[$"{MongoDbSettings.SectionName}:DatabaseName"] ?? string.Empty
        };

        mongoDbSettings.Validate();

        services.AddSingleton(mongoDbSettings);
        services.AddSingleton<IMongoClient>(_ => new MongoClient(mongoDbSettings.ConnectionString));
        services.AddSingleton(serviceProvider =>
        {
            var client = serviceProvider.GetRequiredService<IMongoClient>();
            return client.GetDatabase(mongoDbSettings.DatabaseName);
        });

        services.AddA360JwtAuthentication(configuration);
        // Sign-in + role permissions also when the frontend calls this service directly on its own port
        services.AddA360AccessGuard(configuration, "Dashboard");

        services.AddScoped<EventLogRepository>();
        services.AddScoped<IEventLogRepository>(serviceProvider => serviceProvider.GetRequiredService<EventLogRepository>());
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<EventLogRepository>());
        services.AddScoped<IEventLogger>(serviceProvider => new EventLogger(
            serviceProvider.GetRequiredService<IEventLogRepository>(),
            "Dashboard",
            serviceProvider.GetRequiredService<ICurrentUserAccessor>(),
            serviceProvider.GetService<IHttpContextAccessor>()));

        services.AddScoped<DashboardRepository>();
        services.AddScoped<IDashboardRepository>(serviceProvider => serviceProvider.GetRequiredService<DashboardRepository>());
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<DashboardRepository>());

        services.AddScoped<WidgetRepository>();
        services.AddScoped<IWidgetRepository>(serviceProvider => serviceProvider.GetRequiredService<WidgetRepository>());
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<WidgetRepository>());

        services.AddScoped<IAddWidgetRepository, AddWidgetRepository>();

        services.AddScoped<INetworkStatusRepository, NetworkStatusRepository>();
        services.AddScoped<IDashboardAssetRepository, DashboardAssetRepository>();

        // Mobile app dashboard: reads other services' collections in the shared database.
        services.AddScoped<IMobileDashboardRepository, MobileDashboardRepository>();
        services.AddScoped<MobileDashboardService>();

        // Organization / Site filters shared by the web dashboards.
        services.AddScoped<IDashboardScopeRepository, DashboardScopeRepository>();
        services.AddScoped<DashboardScopeLoader>();

        // Executive Dashboard: also reads other services' collections.
        services.AddScoped<IExecutiveDashboardRepository, ExecutiveDashboardRepository>();
        services.AddScoped<ExecutiveDashboardService>();

        // Asset Overview dashboard: also reads other services' collections.
        services.AddScoped<IAssetOverviewRepository, AssetOverviewRepository>();
        services.AddScoped<AssetOverviewService>();

        // Maintenance Overview dashboard: also reads other services' collections.
        services.AddScoped<IMaintenanceOverviewRepository, MaintenanceOverviewRepository>();
        services.AddScoped<MaintenanceOverviewService>();

        // Inspection Overview dashboard: also reads other services' collections.
        services.AddScoped<IInspectionOverviewRepository, InspectionOverviewRepository>();
        services.AddScoped<InspectionOverviewService>();

        // Compliance Overview dashboard: also reads other services' collections.
        services.AddScoped<IComplianceOverviewRepository, ComplianceOverviewRepository>();
        services.AddScoped<ComplianceOverviewService>();

        // Financial Overview dashboard: also reads other services' collections.
        services.AddScoped<IFinancialOverviewRepository, FinancialOverviewRepository>();
        services.AddScoped<FinancialOverviewService>();

        // IoT & Tracking Overview dashboard: also reads other services' collections.
        services.AddScoped<IIotTrackingRepository, IotTrackingRepository>();
        services.AddScoped<IotTrackingService>();

        // Alerts & Notifications dashboard: also reads other services' collections.
        services.AddScoped<IAlertsNotificationsRepository, AlertsNotificationsRepository>();
        services.AddScoped<AlertsNotificationsService>();

        // KPIs & Insights dashboard: takes its figures from the dashboards above.
        services.AddScoped<IKpisInsightsRepository, KpisInsightsRepository>();
        services.AddScoped<KpisInsightsService>();

        // Reports dashboard: also reads other services' collections.
        services.AddScoped<IReportsOverviewRepository, ReportsOverviewRepository>();
        services.AddScoped<ReportsOverviewService>();

        // My Tasks / Approvals dashboard: also reads other services' collections.
        services.AddScoped<IMyTasksRepository, MyTasksRepository>();
        services.AddScoped<MyTasksService>();

        services.AddHostedService<MongoIndexHostedService>();

        services.AddEndpointsApiExplorer();
        services.AddSwaggerGen(options =>
        {
            options.SwaggerDoc("v1", new Microsoft.OpenApi.Models.OpenApiInfo
            {
                Title = "A360 Dashboard API",
                Version = "v1"
            });
        });

        return services;
    }
}
