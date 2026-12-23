using A360.Repository.Outbox;
using A360.Repository.Repositories;

namespace A360.SharedPlatform.Api.IssueExceptionEngine;

/// <summary>
/// Issue &amp; Exception Engine: Incident / Defect / Issue, Investigation, Root Cause (RCA), Corrective &amp; Preventive
/// Action (CAPA) and Closure, under /api/issue-exception-engine.
/// </summary>
public static class IssueExceptionEngineModule
{
    public const string Name = "Issue & Exception Engine";

    public static IServiceCollection AddIssueExceptionEngineModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton(configuration.GetSection(IssueExceptionEngineSettings.SectionName).Get<IssueExceptionEngineSettings>() ?? new IssueExceptionEngineSettings());

        services.AddScoped<IssueRecordRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<IssueRecordRepository>());
        services.AddScoped<IssueInvestigationRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<IssueInvestigationRepository>());
        services.AddScoped<IssueRootCauseRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<IssueRootCauseRepository>());
        services.AddScoped<IssueCapaRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<IssueCapaRepository>());

        services.AddSingleton<IssueNumbers>();
        services.AddSingleton<IssuePeople>();
        services.AddSingleton<IssueLocations>();
        services.AddScoped<IssueNotifier>();
        services.AddScoped<IssueEscalationService>();
        services.AddSingleton<IOutboxHandler, IssueNotificationEngineHandler>();
        services.AddHostedService<IssueEscalationWorker>();
        return services;
    }

    public static WebApplication MapIssueExceptionEngineModule(this WebApplication app)
    {
        app.MapIssueBoardEndpoints();          // Everything the five screens show
        app.MapIssueRecordEndpoints();         // Incident / Defect / Issue
        app.MapIssueInvestigationEndpoints();  // Investigation
        app.MapIssueRootCauseEndpoints();      // Root Cause (RCA)
        app.MapIssueCapaEndpoints();           // Corrective & Preventive Action
        app.MapIssueClosureEndpoints();        // Closure
        app.MapIssueExportEndpoints();         // Export (csv / xlsx) of each list
        return app;
    }
}
