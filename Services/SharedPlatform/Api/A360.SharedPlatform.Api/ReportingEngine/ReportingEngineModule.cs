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

        services.AddSingleton<ReportingNumbers>();
        services.AddScoped<ReportRunner>();
        services.AddScoped<ReportService>();
        services.AddScoped<DashboardService>();
        services.AddScoped<ExportService>();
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
        return app;
    }
}
