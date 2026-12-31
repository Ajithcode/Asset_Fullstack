using A360.AuditCompliance.Api.AssetAudit.Shared;
using A360.AuditCompliance.Api.ComplianceManagement;
using A360.AuditCompliance.Domain.Reports;
using A360.AuditCompliance.Repository.Reports;

namespace A360.AuditCompliance.Api.Reports;

/// <summary>Audit &amp; Compliance › Reports: made from the records of this service's other modules and kept as they were at that moment.</summary>
public static class ReportsModule
{
    public const string Route = "/api/audit-compliance/reports";

    public static IServiceCollection AddComplianceReports(this IServiceCollection services)
    {
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community; // as in Financial
        ComplianceManagementModule.AddRecords<ComplianceReport>(services, "compliance_reports");
        services.AddScoped<ReportContentRepository>();
        services.AddScoped<ReportData>();
        services.AddScoped<ReportLibrary>();
        return services;
    }

    public static void MapComplianceReports(this IEndpointRouteBuilder routes) =>
        routes.MapGroup(Route).AddEndpointFilter<AuditEndpointFilter>().WithTags("Reports").MapReports();
}
