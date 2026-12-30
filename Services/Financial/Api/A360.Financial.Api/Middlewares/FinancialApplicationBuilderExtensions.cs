using A360.Financial.Api.Endpoints;
using A360.Repository.Activity;
using A360.Security;

namespace A360.Financial.Api.Middlewares;

public static class FinancialApplicationBuilderExtensions
{
    public static WebApplication UseFinancialApiMiddlewares(this WebApplication app)
    {
        app.UseAuthentication();
        app.UseA360AccessGuard();
        app.UseA360WriteAudit();

        if (app.Environment.IsDevelopment() || app.Configuration.GetValue<bool>("Swagger:Enabled"))
        {
            app.UseSwagger();
            app.UseSwaggerUI();
        }

        app.MapGet("/health", () => Results.Ok(new { status = "Healthy", service = "Financial" }))
            .WithName("FinancialHealth")
            .WithTags("Health");

        app.MapFinancialSettingsEndpoints();
        app.MapFinancialReportEndpoints();
        app.MapRegisterEndpoints();
        return app;
    }
}
