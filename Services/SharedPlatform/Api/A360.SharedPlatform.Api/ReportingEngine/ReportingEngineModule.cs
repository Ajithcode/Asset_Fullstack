using A360.Repository.Repositories;

namespace A360.SharedPlatform.Api.ReportingEngine;

/// <summary>
/// Shared Platform Services › Reporting Engine. One module with three sub-modules, each in its own folder:
/// <list type="bullet">
/// <item>StandardCustom — built-in (standard) reports and reports people build themselves (custom) on registered data
/// sources of every module, with filters, parameters, grouping, totals and charts: /api/reporting-engine/sources,
/// /reports</item>
/// <item>Dashboard — dashboards of report widgets (KPIs, charts, tables), standard and custom:
/// /api/reporting-engine/dashboards</item>
/// <item>ExportApi — report files (CSV, Excel, JSON) and a paged JSON API for other systems, with an export log:
/// /api/reporting-engine/exports, /api/reporting-engine/v1</item>
/// </list>
/// Reading a data source needs its module's "view" permission, taking data out its "export" permission.
/// </summary>
public static class ReportingEngineModule
{
    public const string Name = "Reporting Engine";

    /// <summary>Other systems read reports here with a report API key (checked by the engine), not a sign-in.</summary>
    public static readonly string[] PublicPaths = [ReportApiEndpoints.ExternalPath];

    public static IServiceCollection AddReportingEngineModule(this IServiceCollection services, IConfiguration configuration)
    {
        var settings = configuration.GetSection(ReportingEngineSettings.SectionName).Get<ReportingEngineSettings>() ?? new ReportingEngineSettings();
        services.AddSingleton(settings);

        services.AddScoped<ReportDefinitionRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<ReportDefinitionRepository>());
        services.AddScoped<ReportDashboardRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<ReportDashboardRepository>());
        services.AddScoped<ReportExportRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<ReportExportRepository>());
        services.AddScoped<ReportDataReader>();
        foreach (var add in new Action<IServiceCollection>[]
                 {
                     s => s.AddScoped<ReportTemplateRepository>(), s => s.AddScoped<ReportScheduleRepository>(), s => s.AddScoped<ReportDistributionListRepository>(),
                     s => s.AddScoped<ReportDeliveryRepository>(), s => s.AddScoped<LibraryWidgetRepository>(), s => s.AddScoped<ReportKpiRepository>(),
                     s => s.AddScoped<KpiSnapshotRepository>(), s => s.AddScoped<ReportFileRepository>(), s => s.AddScoped<ReportApiKeyRepository>(),
                     s => s.AddScoped<ReportRunCountRepository>(), s => s.AddScoped<ReportingClientSettingsRepository>(), s => s.AddScoped<ReportApiCallRepository>(),
                     s => s.AddScoped<ReportDataFeedRepository>()
                 })
        {
            add(services);
        }

        services.AddScoped<IMongoIndexConfigurator>(sp => sp.GetRequiredService<ReportTemplateRepository>());
        services.AddScoped<IMongoIndexConfigurator>(sp => sp.GetRequiredService<ReportScheduleRepository>());
        services.AddScoped<IMongoIndexConfigurator>(sp => sp.GetRequiredService<ReportDistributionListRepository>());
        services.AddScoped<IMongoIndexConfigurator>(sp => sp.GetRequiredService<ReportDeliveryRepository>());
        services.AddScoped<IMongoIndexConfigurator>(sp => sp.GetRequiredService<LibraryWidgetRepository>());
        services.AddScoped<IMongoIndexConfigurator>(sp => sp.GetRequiredService<ReportKpiRepository>());
        services.AddScoped<IMongoIndexConfigurator>(sp => sp.GetRequiredService<KpiSnapshotRepository>());
        services.AddScoped<IMongoIndexConfigurator>(sp => sp.GetRequiredService<ReportFileRepository>());
        services.AddScoped<IMongoIndexConfigurator>(sp => sp.GetRequiredService<ReportApiKeyRepository>());
        services.AddScoped<IMongoIndexConfigurator>(sp => sp.GetRequiredService<ReportRunCountRepository>());
        services.AddScoped<IMongoIndexConfigurator>(sp => sp.GetRequiredService<ReportingClientSettingsRepository>());
        services.AddScoped<IMongoIndexConfigurator>(sp => sp.GetRequiredService<ReportApiCallRepository>());
        services.AddScoped<IMongoIndexConfigurator>(sp => sp.GetRequiredService<ReportDataFeedRepository>());
        services.AddSingleton(sp => new ReportingDatabase(sp.GetRequiredService<MongoDB.Driver.IMongoDatabase>()));

        services.AddSingleton<ReportingNumbers>();
        services.AddScoped<ReportRunner>();
        services.AddScoped<ReportService>();
        services.AddScoped<DashboardService>();
        services.AddScoped<ExportService>();
        services.AddScoped<ReportTemplateService>();
        services.AddScoped<ReportScheduleService>();
        services.AddScoped<DashboardLibraryService>();
        services.AddScoped<ReportApiKeyService>();
        services.AddSingleton<DashboardCache>();
        services.AddScoped<ReportingClientSettingsService>();
        services.AddScoped<ReportApiUsageService>();
        services.AddScoped<ReportDataFeedService>();
        if (settings.SchedulesEnabled)
        {
            services.AddHostedService<ReportScheduleWorker>();
        }
        if (settings.SeedStandard)
        {
            services.AddHostedService<StandardReportingSeeder>();
        }

        return services;
    }

    public static WebApplication MapReportingEngineModule(this WebApplication app)
    {
        app.MapStandardCustomEndpoints();  // Standard & Custom
        app.MapDashboardEndpoints();       // Dashboard
        app.MapExportApiEndpoints();       // Export API
        app.MapReportTemplateEndpoints();  // Report Templates
        app.MapReportScheduleEndpoints();  // Scheduled Reports, Report Distribution
        app.MapDashboardLibraryEndpoints(); // KPIs, Widget Library
        app.MapReportApiEndpoints();       // Report Export, API keys, external API
        app.MapReportingUsageEndpoints();  // Usage & Logs, Settings, Data Feeds
        return app;
    }
}
