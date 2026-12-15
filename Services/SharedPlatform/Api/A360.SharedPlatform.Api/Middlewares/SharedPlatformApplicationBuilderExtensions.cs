using A360.Repository.Activity;
using A360.Security;
using A360.SharedPlatform.Api.DocumentEngine;
using A360.SharedPlatform.Api.IotEngine;
using A360.SharedPlatform.Api.RbacSecurityEngine;
using A360.SharedPlatform.Api.IntegrationEngine;
using A360.SharedPlatform.Api.IssueExceptionEngine;
using A360.SharedPlatform.Api.NumberingEngine;
using A360.SharedPlatform.Api.ReportingEngine;
using A360.SharedPlatform.Api.SignatureEngine;
using A360.SharedPlatform.Api.SlaEngine;

namespace A360.SharedPlatform.Api.Middlewares;

public static class SharedPlatformApplicationBuilderExtensions
{
    public static WebApplication UseSharedPlatformApiMiddlewares(this WebApplication app)
    {
        app.UseAuthentication();
        app.UseA360AccessGuard();
        app.UseA360WriteAudit();

        if (app.Environment.IsDevelopment() || app.Configuration.GetValue<bool>("Swagger:Enabled"))
        {
            app.UseSwagger();
            app.UseSwaggerUI();
        }

        app.MapGet("/health", () => Results.Ok(new { status = "Healthy", service = "Shared Platform Services" }))
            .WithName("SharedPlatformHealth")
            .WithTags("Health");

        // Modules
        app.MapWorkflowEngineModule();
        app.MapChecklistEngineModule();
        app.MapNotificationEngineModule();
        app.MapIssueExceptionEngineModule();
        app.MapSlaEngineModule();
        app.MapCalendarEngineModule();
        app.MapNumberingEngineModule();
        app.MapDocumentEngineModule();
        app.MapSignatureEngineModule();
        app.MapReportingEngineModule();
        app.MapIotEngineModule();
        app.MapRbacSecurityEngineModule();
        app.MapIntegrationEngineModule();

        return app;
    }
}
