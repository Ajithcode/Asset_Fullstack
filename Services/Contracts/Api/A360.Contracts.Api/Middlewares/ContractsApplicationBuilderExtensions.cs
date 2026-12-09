using A360.Contracts.Api.Endpoints;
using A360.Repository.Activity;
using A360.Security;

namespace A360.Contracts.Api.Middlewares;

public static class ContractsApplicationBuilderExtensions
{
    public static WebApplication UseContractsApiMiddlewares(this WebApplication app)
    {
        app.UseAuthentication();
        app.UseA360AccessGuard();
        app.UseA360WriteAudit();

        if (app.Environment.IsDevelopment() || app.Configuration.GetValue<bool>("Swagger:Enabled"))
        {
            app.UseSwagger();
            app.UseSwaggerUI();
        }

        app.MapGet("/health", () => Results.Ok(new { status = "Healthy", service = "Contracts" }))
            .WithName("ContractsHealth")
            .WithTags("Health");

        app.MapAssetContractEndpoints();
        app.MapCostCenterEndpoints();
        app.MapAssetFinancialEndpoints();
        app.MapErpEndpoints();

        return app;
    }
}
