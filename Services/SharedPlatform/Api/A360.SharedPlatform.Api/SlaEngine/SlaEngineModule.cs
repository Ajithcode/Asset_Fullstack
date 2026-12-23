using A360.Repository.Outbox;
using A360.Repository.Repositories;

namespace A360.SharedPlatform.Api.SlaEngine;

/// <summary>
/// Shared Platform Services › SLA Engine. One module with four sub-modules, each in its own folder:
/// <list type="bullet">
/// <item>SlaDefinition — which records of which module an SLA covers, its targets and who hears about breaches:
/// /api/sla-engine/definitions; the tabs every page shares (default targets per priority, escalation matrix, business hours
/// and holidays): /api/sla-engine/setup</item>
/// <item>Monitoring — each record's clock: modules start, pause, resume, meet, complete or cancel it; a background monitor
/// moves timers On Track → At Risk → Breached: /api/sla-engine/trackers</item>
/// <item>BreachAlerts — warnings and breaches, told in-app and to the Notification Engine, acknowledged, resolved or
/// excluded from compliance: /api/sla-engine/breaches</item>
/// <item>Reporting — compliance and breach figures by SLA, module, target or period, the dashboard and a CSV export;
/// the Reporting screen's charts, standard and custom reports (CSV / Excel) and Recent Reports: /api/sla-engine/reports</item>
/// </list>
/// Shared holds settings, numbering, condition matching and the notifier.
/// </summary>
public static class SlaEngineModule
{
    public const string Name = "SLA Engine";

    public static IServiceCollection AddSlaEngineModule(this IServiceCollection services, IConfiguration configuration)
    {
        var settings = configuration.GetSection(SlaEngineSettings.SectionName).Get<SlaEngineSettings>() ?? new SlaEngineSettings();
        services.AddSingleton(settings);

        services.AddScoped<SlaPolicyRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<SlaPolicyRepository>());
        services.AddScoped<SlaSetupRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<SlaSetupRepository>());
        services.AddScoped<SlaTrackerRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<SlaTrackerRepository>());
        services.AddScoped<SlaBreachRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<SlaBreachRepository>());
        services.AddScoped<SlaReportRepository>();
        services.AddScoped<SlaReportRunRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<SlaReportRunRepository>());
        services.AddScoped<SlaReportBuilder>();
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;  // PDF reports

        services.AddSingleton<SlaNumbers>();
        services.AddSingleton<SlaNotifier>();
        services.AddSingleton<IOutboxHandler, SlaNotificationEngineHandler>();
        services.AddSingleton<IOutboxHandler, SlaEscalationHandler>();
        services.AddScoped<SlaTimeSource>();  // working hours from the Calendar Engine
        services.AddScoped<SlaBreachService>();
        services.AddScoped<SlaTrackerService>();
        services.AddHostedService<SlaMonitorWorker>();
        return services;
    }

    public static WebApplication MapSlaEngineModule(this WebApplication app)
    {
        app.MapSlaDefinitionEndpoints();    // SLA Definition
        app.MapSlaSetupEndpoints();         // Rules & Targets, Escalation Matrix, SLA Calendar tabs
        app.MapSlaMonitoringEndpoints();    // Monitoring
        app.MapSlaBreachEndpoints();        // Breach Alerts
        app.MapSlaReportEndpoints();        // Reporting
        return app;
    }
}
