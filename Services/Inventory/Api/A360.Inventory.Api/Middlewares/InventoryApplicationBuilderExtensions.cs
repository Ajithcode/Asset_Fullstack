using A360.Inventory.Api.Endpoints;
using A360.Repository.Activity;
using A360.Security;

namespace A360.Inventory.Api.Middlewares;

public static class InventoryApplicationBuilderExtensions
{
    public static WebApplication UseInventoryApiMiddlewares(this WebApplication app)
    {
        // Reads the bearer token forwarded by the gateway so event logs know who made each change.
        app.UseAuthentication();
        app.UseA360AccessGuard();
        app.UseA360WriteAudit();

        if (app.Environment.IsDevelopment() || app.Configuration.GetValue<bool>("Swagger:Enabled"))
        {
            app.UseSwagger();
            app.UseSwaggerUI();
        }

        app.MapGet("/health", () => Results.Ok(new { status = "Healthy", service = "Inventory" }))
            .WithName("InventoryHealth")
            .WithTags("Health");

        app.MapInventoryDashboardEndpoints();
        app.MapInventorySettingsEndpoints();
        app.MapWarehouseEndpoints();
        app.MapItemMasterEndpoints();
        app.MapItemMasterListEndpoints();
        app.MapSparePartEndpoints();
        app.MapItemCategoryEndpoints();
        app.MapStockManagementEndpoints();
        app.MapStockFollowUpEndpoints();
        app.MapBatchSerialEndpoints();
        app.MapExpiryManagementEndpoints();
        app.MapReorderLevelEndpoints();
        app.MapSupplierEndpoints();
        app.MapUnitCostEndpoints();
        app.MapWoWipIntegrationEndpoints();
        app.MapStockEndpoints();
        app.MapTransactionEndpoints();
        app.MapReservationEndpoints();

        return app;
    }
}
