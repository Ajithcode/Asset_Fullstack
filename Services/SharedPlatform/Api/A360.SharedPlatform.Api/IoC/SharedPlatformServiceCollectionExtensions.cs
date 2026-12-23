using A360.Repository.Activity;
using A360.Repository.Outbox;
using A360.Repository.Repositories;
using A360.Repository.Sequences;
using A360.Repository.Settings;
using A360.Security;
using A360.SharedPlatform.Api.CalendarEngine;
using A360.SharedPlatform.Api.DocumentEngine;
using A360.SharedPlatform.Api.ChecklistEngine;
using A360.SharedPlatform.Api.IotEngine;
using A360.SharedPlatform.Api.RbacSecurityEngine;
using A360.SharedPlatform.Api.IntegrationEngine;
using A360.SharedPlatform.Api.IssueExceptionEngine;
using A360.SharedPlatform.Api.Common;
using A360.SharedPlatform.Api.NotificationEngine;
using A360.SharedPlatform.Api.NumberingEngine;
using A360.SharedPlatform.Api.ReportingEngine;
using A360.SharedPlatform.Api.SignatureEngine;
using A360.SharedPlatform.Api.SlaEngine;
using A360.SharedPlatform.Api.WorkflowEngine;
using MongoDB.Driver;

namespace A360.SharedPlatform.Api.IoC;

/// <summary>
/// Shared Platform Services: engines every module uses. Modules so far: Workflow Engine (builder, approvals,
/// tasks / instances, SLA &amp; escalation), Checklist Engine (items, templates, reusable across modules),
/// Notification Engine (templates, email / SMS, event-based, escalation), SLA Engine (SLA definition, monitoring,
/// breach alerts, reporting), Calendar Engine (working calendar, holiday calendar), Numbering Engine (auto numbering,
/// configurable format, all modules) and Document Engine (document storage, version control, access control, link to
/// records), Signature Engine (digital signature, stamp, approval), Reporting Engine (standard &amp; custom
/// reports, dashboards, export API), IoT Engine (device integration, data processing, event management), RBAC &amp;
/// Security Engine (users, roles &amp; permissions, module access, audit log) and Integration Engine (APIs, ERP integration,
/// third-party systems, data sync); later engines register here too.
/// </summary>
public static class SharedPlatformServiceCollectionExtensions
{
    public const string ServiceName = "SharedPlatform";

    public static IServiceCollection AddSharedPlatformApiServices(this IServiceCollection services, IConfiguration configuration)
    {
        var mongoDbSettings = new MongoDbSettings
        {
            ConnectionString = configuration[$"{MongoDbSettings.SectionName}:ConnectionString"] ?? string.Empty,
            DatabaseName = configuration[$"{MongoDbSettings.SectionName}:DatabaseName"] ?? string.Empty
        };
        mongoDbSettings.Validate();

        services.AddSingleton(mongoDbSettings);
        services.AddSingleton<IMongoClient>(_ => new MongoClient(mongoDbSettings.ConnectionString));
        services.AddSingleton(serviceProvider => serviceProvider.GetRequiredService<IMongoClient>().GetDatabase(mongoDbSettings.DatabaseName));

        services.AddScoped<EventLogRepository>();
        services.AddScoped<IEventLogRepository>(serviceProvider => serviceProvider.GetRequiredService<EventLogRepository>());
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<EventLogRepository>());
        services.AddA360JwtAuthentication(configuration);
        // Sign-in only at the door: acting on one's own tasks needs no module permission; designing workflows and seeing
        // everyone's runs check the "Shared Platform Services" permission in the endpoints themselves.
        // IoT devices push data with their connection key, other systems read reports with a report API key, invitation and
        // password reset links carry their own token: not a sign-in.
        services.AddA360AccessGuard(configuration, null, [.. IotEngineModule.PublicPaths, .. IntegrationEngineModule.PublicPaths, .. ReportingEngineModule.PublicPaths, .. RbacSecurityEngineModule.PublicPaths]);
        services.AddScoped<IEventLogger>(serviceProvider => new EventLogger(
            serviceProvider.GetRequiredService<IEventLogRepository>(),
            ServiceName,
            serviceProvider.GetRequiredService<ICurrentUserAccessor>(),
            serviceProvider.GetService<IHttpContextAccessor>()));

        services.AddSingleton<ISequenceGenerator, MongoSequenceGenerator>();
        services.AddSingleton<NumberingService>();
        services.AddSingleton<INumberingService>(serviceProvider => serviceProvider.GetRequiredService<NumberingService>());
        services.AddSingleton<PlatformUsers>();

        // Notifications of every engine go out through the shared outbox (retried, sent once), signed with this service's token.
        services.AddSingleton(configuration.GetSection(OutboxSettings.SectionName).Get<OutboxSettings>() ?? new OutboxSettings());
        services.AddSingleton<IOutbox>(serviceProvider => new MongoOutbox(serviceProvider.GetRequiredService<IMongoDatabase>(), ServiceName));
        services.AddScoped<IMongoIndexConfigurator, OutboxIndexConfigurator>();
        services.AddA360ServiceTokens(ServiceName);
        services.AddSingleton<IOutboxHandler, PlatformNotificationsHandler>();
        services.AddHttpClient(PlatformNotificationsHandler.ClientName, client =>
            {
                client.BaseAddress = new Uri(configuration["Services:NotificationsUrl"] ?? "http://localhost:5530/");
                client.Timeout = TimeSpan.FromSeconds(15);
            })
            .AddA360ServiceAuthorization();
        services.AddSingleton<OutboxDispatcher>();
        services.AddHostedService<OutboxWorker>();

        // Modules
        services.AddWorkflowEngineModule(configuration);
        services.AddChecklistEngineModule(configuration);
        services.AddNotificationEngineModule(configuration);
        services.AddIssueExceptionEngineModule(configuration);
        services.AddSlaEngineModule(configuration);
        services.AddCalendarEngineModule(configuration);
        services.AddNumberingEngineModule(configuration);
        services.AddDocumentEngineModule(configuration);
        services.AddSignatureEngineModule(configuration);
        services.AddReportingEngineModule(configuration);
        services.AddIotEngineModule(configuration);
        services.AddRbacSecurityEngineModule(configuration);
        services.AddIntegrationEngineModule(configuration);

        services.AddHostedService<MongoIndexHostedService>();
        services.AddEndpointsApiExplorer();
        services.AddSwaggerGen(options =>
        {
            options.SwaggerDoc("v1", new Microsoft.OpenApi.Models.OpenApiInfo { Title = "A360 Shared Platform Services API", Version = "v1" });
            options.CustomSchemaIds(type => type.FullName?.Replace('+', '.'));
        });

        return services;
    }
}
