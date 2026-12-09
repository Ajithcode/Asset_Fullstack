using A360.Email;
using A360.Notifications.Api.Delivery;
using A360.Notifications.Repository.Repositories;
using A360.Repository.Activity;
using A360.Repository.Outbox;
using A360.Repository.Repositories;
using A360.Repository.Settings;
using A360.Security;
using MongoDB.Driver;

namespace A360.Notifications.Api.IoC;

public static class NotificationsServiceCollectionExtensions
{
    public const string ServiceName = "Notifications";

    public static IServiceCollection AddNotificationsApiServices(this IServiceCollection services, IConfiguration configuration)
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
        // Sign-in only: everyone reads their own inbox; rule changes check the Administration permission themselves.
        services.AddA360AccessGuard(configuration, null);
        services.AddScoped<IEventLogger>(serviceProvider => new EventLogger(
            serviceProvider.GetRequiredService<IEventLogRepository>(),
            ServiceName,
            serviceProvider.GetRequiredService<ICurrentUserAccessor>(),
            serviceProvider.GetService<IHttpContextAccessor>()));

        services.AddScoped<NotificationRepository>();
        services.AddScoped<INotificationRepository>(serviceProvider => serviceProvider.GetRequiredService<NotificationRepository>());
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<NotificationRepository>());
        services.AddScoped<INotificationRuleRepository, NotificationRuleRepository>();
        services.AddSingleton(configuration.GetSection(NotificationSettings.SectionName).Get<NotificationSettings>() ?? new NotificationSettings());
        services.AddScoped<NotificationRouter>();

        // Email goes through the shared outbox with retries; without SMTP settings emails wait there until it is set up.
        services.AddSingleton(configuration.GetSection(OutboxSettings.SectionName).Get<OutboxSettings>() ?? new OutboxSettings());
        services.AddSingleton<IOutbox>(serviceProvider => new MongoOutbox(serviceProvider.GetRequiredService<IMongoDatabase>(), ServiceName));
        services.AddScoped<IMongoIndexConfigurator, OutboxIndexConfigurator>();
        var smtp = ReadSmtp(configuration);
        if (smtp is not null)
        {
            services.AddSingleton(smtp);
            services.AddScoped<IEmailService, EmailService>();
            services.AddSingleton<IOutboxHandler, NotificationEmailHandler>();
            services.AddSingleton<OutboxDispatcher>();
            services.AddHostedService<OutboxWorker>();
        }

        services.AddHostedService<MongoIndexHostedService>();
        services.AddEndpointsApiExplorer();
        services.AddSwaggerGen(options =>
            options.SwaggerDoc("v1", new Microsoft.OpenApi.Models.OpenApiInfo { Title = "A360 Notifications API", Version = "v1" }));

        return services;
    }

    /// <summary>The "Smtp" section when complete; null (email off) otherwise.</summary>
    private static SmtpSettings? ReadSmtp(IConfiguration configuration)
    {
        var section = configuration.GetSection(SmtpSettings.SectionName);
        var settings = new SmtpSettings
        {
            Host = section["Host"] ?? string.Empty,
            Port = int.TryParse(section["Port"], out var port) ? port : 0,
            Username = section["Username"] ?? string.Empty,
            Password = section["Password"] ?? string.Empty,
            FromAddress = section["FromAddress"] ?? string.Empty,
            FromName = section["FromName"] ?? "Asset360"
        };
        try
        {
            settings.Validate();
            return settings;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }
}
