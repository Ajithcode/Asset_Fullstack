using A360.AuditCompliance.Api.AssetAudit.Shared;
using A360.AuditCompliance.Api.ComplianceManagement;
using A360.AuditCompliance.Domain.InspectionCompliance;

namespace A360.AuditCompliance.Api.InspectionCompliance;

/// <summary>
/// Audit &amp; Compliance › Inspection Compliance: inspections, their plans, checklists and findings. Not the Inspection module's records,
/// which have their own types, checklists and sign-offs; both take their numbers from the same counters.
/// </summary>
public static class InspectionComplianceModule
{
    public const string Route = "/api/audit-compliance/inspection-compliance";
    public const string Inspections = "compliance_inspections";
    public const string Plans = "compliance_inspection_plans";

    public static IServiceCollection AddInspectionCompliance(this IServiceCollection services)
    {
        ComplianceManagementModule.AddRecords<ComplianceInspection>(services, Inspections);
        ComplianceManagementModule.AddRecords<ComplianceInspectionPlan>(services, Plans);
        return services;
    }

    public static void MapInspectionCompliance(this IEndpointRouteBuilder routes)
    {
        var module = routes.MapGroup(Route).AddEndpointFilter<AuditEndpointFilter>().WithTags("Inspection Compliance");
        module.MapInspections();
        module.MapInspectionPlans();
    }
}
