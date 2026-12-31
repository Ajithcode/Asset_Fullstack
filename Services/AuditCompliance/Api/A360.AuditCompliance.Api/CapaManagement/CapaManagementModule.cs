using A360.AuditCompliance.Api.AssetAudit.Shared;
using A360.AuditCompliance.Api.ComplianceManagement;
using A360.AuditCompliance.Domain.CapaManagement;

namespace A360.AuditCompliance.Api.CapaManagement;

/// <summary>
/// Audit &amp; Compliance › CAPA Management: Corrective Action and Preventive Action. Uses the stores, settings and hourly reminders of
/// Compliance Management. Not the CAPAs of Issue Management: those belong to an issue record and are kept by the Shared Platform service.
/// </summary>
public static class CapaManagementModule
{
    public const string Route = "/api/audit-compliance/capa-management";
    public const string CorrectiveActions = "capa_corrective_actions";
    public const string PreventiveActions = "capa_preventive_actions";

    public static IServiceCollection AddCapaManagement(this IServiceCollection services)
    {
        ComplianceManagementModule.AddRecords<CorrectiveAction>(services, CorrectiveActions);
        ComplianceManagementModule.AddRecords<PreventiveAction>(services, PreventiveActions);
        return services;
    }

    public static void MapCapaManagement(this IEndpointRouteBuilder routes)
    {
        var module = routes.MapGroup(Route).AddEndpointFilter<AuditEndpointFilter>();
        module.MapCorrectiveActions();
        module.MapPreventiveActions();
    }
}
