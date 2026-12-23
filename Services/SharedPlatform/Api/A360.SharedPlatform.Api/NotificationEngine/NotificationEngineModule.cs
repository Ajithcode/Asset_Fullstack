using A360.Email;
using A360.Repository.Outbox;
using A360.Repository.Repositories;

namespace A360.SharedPlatform.Api.NotificationEngine;

/// <summary>
/// Shared Platform Services › Notification Engine. One module with four sub-modules, each in its own folder:
/// <list type="bullet">
/// <item>Templates — wording per channel with {{placeholders}}: /api/notification-engine/templates</item>
/// <item>EmailSms — email (SMTP) and SMS (gateway) deliveries, queued and retried, with their log:
/// /api/notification-engine/messages, /api/notification-engine/channels</item>
/// <item>EventBased — rules that turn the events modules publish into notifications: /api/notification-engine/rules,
/// /api/notification-engine/events</item>
/// <item>Escalation — policies and alerts that escalate until acknowledged: /api/notification-engine/escalation-policies,
/// /api/notification-engine/alerts</item>
/// </list>
/// The screens have their own resources shaped like their forms and lists: /notification-rules (Email / SMS / In-App),
/// /templates (with /board, /summary, /form-options, /versions, /categories), /event-rules (Event-Based), /schedules
/// (Schedule-Based), /channels/setup (Channels & Settings) and /escalation-rules (Escalation).
/// In-app notifications go to the Notifications module's inbox; Shared holds settings, numbering, placeholders and contacts.
/// </summary>
public static class NotificationEngineModule
{
    public const string Name = "Notification Engine";

    public static IServiceCollection AddNotificationEngineModule(this IServiceCollection services, IConfiguration configuration)
    {
        var settings = configuration.GetSection(NotificationEngineSettings.SectionName).Get<NotificationEngineSettings>() ?? new NotificationEngineSettings();
        services.AddSingleton(settings);

        services.AddScoped<NotificationTemplateRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<NotificationTemplateRepository>());
        services.AddScoped<NotificationDeliveryRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<NotificationDeliveryRepository>());
        services.AddScoped<NotificationRuleRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<NotificationRuleRepository>());
        services.AddScoped<NotificationEventRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<NotificationEventRepository>());
        services.AddScoped<EscalationPolicyRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<EscalationPolicyRepository>());
        services.AddScoped<NotificationAlertRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<NotificationAlertRepository>());
        services.AddScoped<NotificationChannelSetupRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<NotificationChannelSetupRepository>());
        services.AddScoped<NotificationScheduleRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<NotificationScheduleRepository>());
        services.AddScoped<NotificationThrottleRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<NotificationThrottleRepository>());
        services.AddScoped<NotificationTemplateVersionRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<NotificationTemplateVersionRepository>());
        services.AddScoped<NotificationTemplateCategoryRepository>();
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<NotificationTemplateCategoryRepository>());

        services.AddSingleton<NotificationNumbers>();
        services.AddSingleton<NotificationDirectory>();

        // Email / SMS channels: email needs a complete "Smtp" section, SMS the "NotificationEngine:Sms" gateway.
        var smtp = SmtpEmailSender.Read(configuration);
        if (smtp is not null)
        {
            services.AddSingleton(smtp);
            services.AddScoped<IEmailService, EmailService>();
        }

        services.AddSingleton<INotificationChannelSender>(serviceProvider =>
            new SmtpEmailSender(serviceProvider.GetRequiredService<IServiceScopeFactory>(), smtp));
        services.AddSingleton<INotificationChannelSender, SmsGatewaySender>();
        services.AddHttpClient(SmsGatewaySender.ClientName, client => client.Timeout = TimeSpan.FromSeconds(20));
        services.AddSingleton<IOutboxHandler, NotificationDeliveryHandler>();

        services.AddScoped<NotificationChannelRules>();
        services.AddScoped<EscalationClock>();
        services.AddScoped<NotificationSender>();
        services.AddScoped<NotificationTester>();
        services.AddScoped<NotificationScheduleService>();
        services.AddScoped<NotificationAlertService>();
        services.AddScoped<NotificationEventProcessor>();
        services.AddHostedService<NotificationEscalationWorker>();
        return services;
    }

    public static WebApplication MapNotificationEngineModule(this WebApplication app)
    {
        app.MapNotificationTemplateEndpoints();     // Templates
        app.MapNotificationTemplateExtraEndpoints();
        app.MapNotificationMessageEndpoints();      // Email / SMS
        app.MapNotificationChannelSetupEndpoints(); // Channels & Settings
        app.MapNotificationEventEndpoints();        // Event-based
        app.MapNotificationEscalationEndpoints();   // Escalation

        // The screens: Email / SMS / In-App rules, Event-Based rules, Escalation rules (templates are on /templates).
        app.MapNotificationRuleScreenEndpoints();
        app.MapEventRuleScreenEndpoints();
        app.MapNotificationScheduleEndpoints();
        app.MapEscalationRuleScreenEndpoints();
        return app;
    }
}
