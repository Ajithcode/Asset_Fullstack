using A360.AuditCompliance.Api.AssetAudit.Shared;
using A360.AuditCompliance.Api.ComplianceManagement.Certifications;
using A360.AuditCompliance.Api.ComplianceManagement.ExpiryRenewal;
using A360.AuditCompliance.Api.ComplianceManagement.NonConformances;
using A360.AuditCompliance.Api.ComplianceManagement.PermitManagement;
using A360.AuditCompliance.Api.ComplianceManagement.RegulationStandards;
using A360.AuditCompliance.Api.ComplianceManagement.RegulatoryAuthorities;
using A360.AuditCompliance.Api.ComplianceManagement.Shared;
using A360.AuditCompliance.Domain.ComplianceManagement;
using A360.AuditCompliance.Repository.ComplianceManagement;
using A360.Repository.Repositories;
using MongoDB.Driver;

namespace A360.AuditCompliance.Api.ComplianceManagement;

/// <summary>
/// Audit &amp; Compliance › Compliance Management: Regulatory Authority, Regulation / Standard, Certification, Permit Management,
/// Expiry &amp; Renewal and Non-Conformance. Uses the caller, register and outbox that Asset Audit registers.
/// </summary>
public static class ComplianceManagementModule
{
    public const string Route = "/api/audit-compliance/compliance-management";

    public static IServiceCollection AddComplianceManagement(this IServiceCollection services)
    {
        services.AddSingleton<ComplianceClock>();
        AddRecords<RegulatoryAuthority>(services, ComplianceCollections.Authorities);
        AddRecords<ComplianceStandard>(services, ComplianceCollections.Standards);
        AddRecords<Certification>(services, ComplianceCollections.Certifications);
        AddRecords<CompliancePermit>(services, ComplianceCollections.Permits);
        AddRecords<RenewalItem>(services, ComplianceCollections.RenewalItems);
        AddRecords<NonConformance>(services, ComplianceCollections.NonConformances);
        services.AddScoped<ComplianceSettingsRepository>();
        services.AddScoped<IMongoIndexConfigurator>(provider => provider.GetRequiredService<ComplianceSettingsRepository>());
        services.AddScoped<ComplianceRegister>();
        services.AddScoped<ComplianceReminders>();
        services.AddHostedService<ComplianceReminderWorker>();
        return services;
    }

    public static void MapComplianceManagement(this IEndpointRouteBuilder routes)
    {
        var module = routes.MapGroup(Route).AddEndpointFilter<AuditEndpointFilter>();
        module.MapRegulatoryAuthorities();
        module.MapRegulationStandards();
        module.MapCertifications();
        module.MapPermitManagement();
        module.MapExpiryRenewal();
        module.MapNonConformances();
    }

    internal static void AddRecords<T>(IServiceCollection services, string collection) where T : ComplianceRecord
    {
        services.AddScoped(provider => new ComplianceRepository<T>(provider.GetRequiredService<IMongoDatabase>(), collection));
        services.AddScoped<IMongoIndexConfigurator>(provider => provider.GetRequiredService<ComplianceRepository<T>>());
        services.AddScoped<ComplianceStore<T>>();
    }
}
