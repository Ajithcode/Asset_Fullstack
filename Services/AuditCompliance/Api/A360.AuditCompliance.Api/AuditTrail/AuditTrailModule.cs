using A360.AuditCompliance.Api.AssetAudit.Shared;
using A360.AuditCompliance.Api.ComplianceManagement;
using A360.AuditCompliance.Domain.AuditTrail;
using A360.AuditCompliance.Repository.AuditTrail;

namespace A360.AuditCompliance.Api.AuditTrail;

/// <summary>
/// Audit &amp; Compliance › Audit Trail: the events every service writes to the shared log (the one behind Administration › System Audit Log),
/// in this screen's words. Events can't be added, changed or deleted here; only the report schedules and settings are its own.
/// </summary>
public static class AuditTrailModule
{
    public const string Route = "/api/audit-compliance/audit-trail";

    public static IServiceCollection AddAuditTrail(this IServiceCollection services)
    {
        ComplianceManagementModule.AddRecords<AuditTrailSchedule>(services, "compliance_audit_trail_schedules");
        services.AddScoped<AuditTrailRepository>();
        return services;
    }

    public static void MapAuditTrail(this IEndpointRouteBuilder routes)
    {
        var module = routes.MapGroup(Route).AddEndpointFilter<AuditEndpointFilter>().WithTags("Audit Trail");
        module.MapAuditTrailSchedules();
        module.MapAuditTrailEvents();
    }
}
