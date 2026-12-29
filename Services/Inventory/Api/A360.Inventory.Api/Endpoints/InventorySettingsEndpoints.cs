using A360.Inventory.Api.Contracts;
using A360.Inventory.Api.Ledger;

namespace A360.Inventory.Api.Endpoints;

/// <summary>The Settings drawers of the Inventory screens (Expiry Management and Minimum / Reorder Level have their own routes).</summary>
public static class InventorySettingsEndpoints
{
    public const string Route = "/api/inventory/settings";

    public static IEndpointRouteBuilder MapInventorySettingsEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup(Route).WithTags("Inventory · Settings");
        group.MapGet("", async (InventoryPreferences preferences, InventoryActor actor, CancellationToken ct) =>
            Results.Ok(InventorySettingsResponse.From(await preferences.GetAsync(actor.ClientId, ct)))).WithName("GetInventorySettings");
        group.MapPut("", (SaveInventorySettingsRequest request, InventoryPreferences preferences, InventoryActor actor, CancellationToken ct) =>
            preferences.SaveAsync(request, actor, ct)).WithName("SaveInventorySettings");
        return routes;
    }
}
