using A360.Financial.Api.Ledger;
using A360.Financial.Api.Registers;
using A360.Financial.Api.Reports;
using A360.Financial.Repository.Repositories;
using A360.Financial.Repository.Sources;
using A360.Repository.Activity;
using A360.Repository.Repositories;
using A360.Repository.Sequences;
using A360.Repository.Settings;
using A360.Security;
using MongoDB.Driver;

namespace A360.Financial.Api.IoC;

public static class FinancialServiceCollectionExtensions
{
    public const string ServiceName = "Financial";

    public static IServiceCollection AddFinancialApiServices(this IServiceCollection services, IConfiguration configuration)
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
        services.AddA360AccessGuard(configuration, FinancialCaller.Module);
        services.AddScoped<IEventLogger>(serviceProvider => new EventLogger(
            serviceProvider.GetRequiredService<IEventLogRepository>(),
            ServiceName,
            serviceProvider.GetRequiredService<ICurrentUserAccessor>(),
            serviceProvider.GetService<IHttpContextAccessor>()));

        services.AddScoped<ISourceReader, SourceReader>();
        services.AddScoped<FinancialEntryRepository>();
        services.AddScoped<IFinancialEntryRepository>(serviceProvider => serviceProvider.GetRequiredService<FinancialEntryRepository>());
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<FinancialEntryRepository>());
        services.AddScoped<FinancialSettingsRepository>();
        services.AddScoped<IFinancialSettingsRepository>(serviceProvider => serviceProvider.GetRequiredService<FinancialSettingsRepository>());
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<FinancialSettingsRepository>());
        services.AddScoped<FinancialReportRepository>();
        services.AddScoped<IFinancialReportRepository>(serviceProvider => serviceProvider.GetRequiredService<FinancialReportRepository>());
        services.AddScoped<IMongoIndexConfigurator>(serviceProvider => serviceProvider.GetRequiredService<FinancialReportRepository>());
        services.AddScoped<ISequenceGenerator, MongoSequenceGenerator>();
        services.AddScoped<INumberingService, NumberingService>();

        services.AddScoped<FinancialCallerAccessor>();
        services.AddScoped<LedgerLoader>();
        services.AddScoped<RegisterWriter>();
        services.AddScoped<ReportRunner>();
        services.AddSingleton<IFinancialReportMailer, FinancialReportMailer>();
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
        if (configuration.GetValue("Financial:SchedulesEnabled", true)) services.AddHostedService<ReportScheduleWorker>();
        services.AddHostedService<MongoIndexHostedService>();

        services.AddEndpointsApiExplorer();
        services.AddSwaggerGen(options =>
            options.SwaggerDoc("v1", new Microsoft.OpenApi.Models.OpenApiInfo { Title = "A360 Financial API", Version = "v1" }));
        return services;
    }
}
