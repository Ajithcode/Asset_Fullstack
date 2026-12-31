using A360.AuditCompliance.Api.AssetAudit;
using A360.AuditCompliance.Api.AuditTrail;
using A360.AuditCompliance.Api.CapaManagement;
using A360.AuditCompliance.Api.ComplianceManagement;
using A360.AuditCompliance.Api.InspectionCompliance;
using A360.AuditCompliance.Api.Reports;
using A360.Repository.Activity;
using A360.Repository.Repositories;
using A360.Repository.Sequences;
using A360.Repository.Settings;
using A360.Security;
using MongoDB.Driver;

namespace A360.AuditCompliance.Api.IoC;

public static class AuditComplianceServiceCollectionExtensions
{
    public const string ServiceName = "AuditCompliance";

    /// <summary>The Audit &amp; Compliance section's name in Administration › Role &amp; Access Control.</summary>
    public const string PermissionModule = "Compliance";

    public static IServiceCollection AddAuditComplianceApiServices(this IServiceCollection services, IConfiguration configuration)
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
        services.AddA360AccessGuard(configuration, PermissionModule);
        services.AddScoped<IEventLogger>(serviceProvider => new EventLogger(
            serviceProvider.GetRequiredService<IEventLogRepository>(),
            ServiceName,
            serviceProvider.GetRequiredService<ICurrentUserAccessor>(),
            serviceProvider.GetService<IHttpContextAccessor>()));

        services.AddScoped<ISequenceGenerator, MongoSequenceGenerator>();
        services.AddScoped<INumberingService, NumberingService>();
        services.AddAssetAudit(configuration);
        services.AddComplianceManagement();
        services.AddCapaManagement();
        services.AddInspectionCompliance();
        services.AddAuditTrail();
        services.AddComplianceReports();
        services.AddHostedService<MongoIndexHostedService>();

        services.AddEndpointsApiExplorer();
        services.AddSwaggerGen(options =>
            options.SwaggerDoc("v1", new Microsoft.OpenApi.Models.OpenApiInfo { Title = "A360 Audit & Compliance API", Version = "v1" }));
        return services;
    }
}
