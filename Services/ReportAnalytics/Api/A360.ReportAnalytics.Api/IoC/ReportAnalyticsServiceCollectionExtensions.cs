using MongoDB.Driver;
using A360.ReportAnalytics.Repository.Repositories;
using A360.Repository.Activity;
using A360.Repository.Repositories;
using A360.Repository.Sequences;
using A360.Repository.Settings;
using A360.Security;
using A360.ReportAnalytics.Api.Analytics.Pages;
using A360.ReportAnalytics.Api.DataExport;
using A360.ReportAnalytics.Api.Scheduling;

namespace A360.ReportAnalytics.Api.IoC;

public static class ReportAnalyticsServiceCollectionExtensions
{
    public static IServiceCollection AddReportAnalyticsApiServices(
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

        services.AddSingleton<ISequenceGenerator, MongoSequenceGenerator>();

        services.AddA360JwtAuthentication(configuration);
        // Sign-in + role permissions also when the frontend calls this service directly on its own port
        services.AddA360AccessGuard(configuration, "Reports & Analytics");

        services.AddScoped<EventLogRepository>();
        services.AddScoped<IEventLogRepository>(serviceProvider => serviceProvider.GetRequiredService<EventLogRepository>());
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<EventLogRepository>());
        services.AddScoped<IEventLogger>(serviceProvider => new EventLogger(
            serviceProvider.GetRequiredService<IEventLogRepository>(),
            "ReportAnalytics",
            serviceProvider.GetRequiredService<ICurrentUserAccessor>(),
            serviceProvider.GetService<IHttpContextAccessor>()));

        services.AddScoped<StandardReportRepository>();
        services.AddScoped<IStandardReportRepository>(serviceProvider => serviceProvider.GetRequiredService<StandardReportRepository>());
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<StandardReportRepository>());

        services.AddScoped<CustomReportRepository>();
        services.AddScoped<ICustomReportRepository>(serviceProvider => serviceProvider.GetRequiredService<CustomReportRepository>());
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<CustomReportRepository>());

        services.AddScoped<IReportDataRepository, ReportDataRepository>();
        services.AddScoped<IMasterCategoryRepository, MasterCategoryRepository>();

        // Scheduled reports: generated and emailed by ReportScheduleWorker (SMTP from the "Smtp" section).
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
        services.AddSingleton(ReportMailer.ReadSettings(configuration));
        services.AddSingleton<IReportMailer, ReportMailer>();
        services.AddScoped<ScheduledReportRunner>();
        services.AddHostedService<ReportScheduleWorker>();

        services.AddScoped<InteractiveDashboardRepository>();
        services.AddScoped<IInteractiveDashboardRepository>(serviceProvider => serviceProvider.GetRequiredService<InteractiveDashboardRepository>());
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<InteractiveDashboardRepository>());

        services.AddScoped<IDashboardDataRepository, DashboardDataRepository>();
        services.AddScoped<IAssetMovementReportRepository, AssetMovementReportRepository>();

        services.AddScoped<AssetPerformanceViewRepository>();
        services.AddScoped<IAssetPerformanceViewRepository>(serviceProvider => serviceProvider.GetRequiredService<AssetPerformanceViewRepository>());
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<AssetPerformanceViewRepository>());

        // Analytics pages hold no state; what a request reads lives in its AnalyticsPageContext.
        services.AddSingleton<InventoryAnalyticsPage>();
        services.AddSingleton<FinancialAnalyticsPage>();
        services.AddSingleton<ComplianceAnalyticsPage>();
        services.AddSingleton<IoTUtilizationAnalyticsPage>();
        services.AddSingleton<PredictiveAnalyticsPage>();
        services.AddSingleton<KpiDashboardPage>();
        services.AddScoped<IAnalyticsSourceRepository, AnalyticsSourceRepository>();
        services.AddScoped<KpiDefinitionRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<KpiDefinitionRepository>());
        services.AddScoped<KpiBoardRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<KpiBoardRepository>());
        services.AddScoped<AnalyticsActionPlanRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<AnalyticsActionPlanRepository>());
        services.AddScoped<DataExportRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<DataExportRepository>());
        services.AddScoped<ExportRunner>();
        services.AddHostedService<ExportScheduleWorker>();

        services.AddHostedService<MongoIndexHostedService>();

        services.AddEndpointsApiExplorer();
        services.AddSwaggerGen(options =>
        {
            options.SwaggerDoc("v1", new Microsoft.OpenApi.Models.OpenApiInfo
            {
                Title = "A360 Report Analytics API",
                Version = "v1"
            });
        });

        return services;
    }
}
