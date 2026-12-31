using A360.AuditCompliance.Api.AssetAudit;
using A360.AuditCompliance.Api.AuditTrail;
using A360.AuditCompliance.Api.CapaManagement;
using A360.AuditCompliance.Api.ComplianceManagement;
using A360.AuditCompliance.Api.InspectionCompliance;
using A360.AuditCompliance.Api.Reports;
using A360.Repository.Activity;
using A360.Security;

namespace A360.AuditCompliance.Api.Middlewares;

public static class AuditComplianceApplicationBuilderExtensions
{
    public static WebApplication UseAuditComplianceApiMiddlewares(this WebApplication app)
    {
        app.UseExportByPost();
        app.UseRouting();
        app.UseAuthentication();
        app.UseA360AccessGuard();
        app.UseA360WriteAudit();

        if (app.Environment.IsDevelopment() || app.Configuration.GetValue<bool>("Swagger:Enabled"))
        {
            app.UseSwagger();
            app.UseSwaggerUI();
        }

        app.MapGet("/health", () => Results.Ok(new { status = "Healthy", service = "AuditCompliance" }))
            .WithName("AuditComplianceHealth")
            .WithTags("Health");
        app.MapAssetAudit();
        app.MapComplianceManagement();
        app.MapCapaManagement();
        app.MapInspectionCompliance();
        app.MapAuditTrail();
        app.MapComplianceReports();

        return app;
    }
}
