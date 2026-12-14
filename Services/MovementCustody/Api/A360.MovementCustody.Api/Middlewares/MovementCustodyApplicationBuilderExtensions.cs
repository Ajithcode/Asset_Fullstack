using A360.MovementCustody.Api.Endpoints;
using A360.Repository.Activity;
using A360.Security;

namespace A360.MovementCustody.Api.Middlewares;

public static class MovementCustodyApplicationBuilderExtensions
{
    public static WebApplication UseMovementCustodyApiMiddlewares(this WebApplication app)
    {
        // Reads the bearer token forwarded by the gateway so event logs know who made each change.
        app.UseAuthentication();
        app.UseA360AccessGuard();
        app.UseA360WriteAudit();
        app.UseMiddleware<SourceModuleErrorMiddleware>();

        if (app.Environment.IsDevelopment() || app.Configuration.GetValue<bool>("Swagger:Enabled"))
        {
            app.UseSwagger();
            app.UseSwaggerUI();
        }

        app.MapGet("/health", () => Results.Ok(new { status = "Healthy", service = "MovementCustody" }))
            .WithName("MovementCustodyHealth")
            .WithTags("Health");

        app.MapAssetMovementEndpoints();
        app.MapMovementBoardEndpoints();
        app.MapCustodyRecordEndpoints();
        app.MapCustodyBoardEndpoints();
        app.MapCheckOutEndpoints();
        app.MapCheckOutBoardEndpoints();
        app.MapLocationHistoryEndpoints();
        app.MapCurrentLocationEndpoints();
        app.MapReservationEndpoints();
        app.MapReservationBoardEndpoints();
        app.MapOwnershipAssignmentEndpoints();
        app.MapOwnershipBoardEndpoints();
        app.MapOwnershipChangeEndpoints();
        app.MapMovementCustodyExceptionEndpoints();
        app.MapVerificationCampaignEndpoints();
        app.MapTemporaryTransferEndpoints();
        app.MapMovementPlanEndpoints();
        app.MapCustodyComplianceEndpoints();
        app.MapMovementCustodyReportEndpoints();

        return app;
    }
}
