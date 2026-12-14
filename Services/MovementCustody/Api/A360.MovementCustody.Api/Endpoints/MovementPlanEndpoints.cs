using A360.MovementCustody.Api.Contracts;
using A360.MovementCustody.Api.Integration;
using A360.MovementCustody.Api.Planning;
using A360.MovementCustody.Domain.Entities;
using A360.MovementCustody.Integration.Assets;
using A360.MovementCustody.Integration.Availability;
using A360.MovementCustody.Repository.Repositories;
using static A360.MovementCustody.Api.Endpoints.EndpointSupport;

namespace A360.MovementCustody.Api.Endpoints;

/// <summary>
/// Movement Planning: plans saved as Draft or Planned, converted to a Movement Request once resources are confirmed.
/// The rules and the checks against the other modules are in <see cref="MovementPlanService"/>.
/// </summary>
public static class MovementPlanEndpoints
{
    private const int DefaultOptionLimit = 50;
    private const int MaxOptionLimit = 200;

    public static RouteGroupBuilder MapMovementPlanEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/movement-plans")
            .WithTags("Movement Planning");

        group.MapGet("", ListAsync).WithName("GetMovementPlans");
        group.MapGet("/options", GetOptions).WithName("GetMovementPlanOptions");
        group.MapGet("/summary", (int? days, string? clientId, MovementPlanService service, CancellationToken ct) =>
            service.SummaryAsync(days, clientId, ct)).WithName("GetMovementPlanSummary");
        group.MapGet("/calendar", (DateTime from, DateTime to, string? siteId, string? clientId, MovementPlanService service, CancellationToken ct) =>
            service.CalendarAsync(from, to, siteId, clientId, ct)).WithName("GetMovementPlanCalendar");
        group.MapGet("/options/locations", GetLocationsAsync).WithName("GetMovementPlanLocations");
        group.MapGet("/options/vehicles", GetVehiclesAsync).WithName("GetMovementPlanVehicles");
        group.MapGet("/options/drivers", GetDriversAsync).WithName("GetMovementPlanDrivers");
        group.MapPost("/check-conflicts", (MovementPlanRequest request, string? excludeId, MovementPlanService service, CancellationToken ct) =>
            service.CheckAsync(request, excludeId, ct)).WithName("CheckMovementPlanConflicts");
        group.MapGet("/{id}", (string id, MovementPlanService service, CancellationToken ct) => service.GetAsync(id, ct))
            .WithName("GetMovementPlanById");
        group.MapGet("/{id}/conflicts", (string id, MovementPlanService service, CancellationToken ct) => service.ConflictsAsync(id, ct))
            .WithName("GetMovementPlanConflicts");
        group.MapPost("", (MovementPlanRequest request, MovementPlanService service, CancellationToken ct) => service.CreateAsync(request, ct))
            .WithName("CreateMovementPlan");
        group.MapPut("/{id}", (string id, MovementPlanRequest request, MovementPlanService service, CancellationToken ct) =>
            service.UpdateAsync(id, request, ct)).WithName("UpdateMovementPlan");
        group.MapDelete("/{id}", (string id, MovementPlanService service, CancellationToken ct) => service.DeleteAsync(id, ct))
            .WithName("DeleteMovementPlan");
        group.MapPost("/{id}/convert", (string id, MovementPlanService service, CancellationToken ct) => service.ConvertAsync(id, ct))
            .WithName("ConvertMovementPlan");
        group.MapPost("/{id}/cancel", (string id, CancelPlanRequest? request, MovementPlanService service, CancellationToken ct) =>
            service.CancelAsync(id, request, ct)).WithName("CancelMovementPlan");

        return group;
    }

    /// <param name="status">Draft, Planned, Converted, Completed, Rejected or Cancelled.</param>
    /// <param name="siteId">Plans from or to this site.</param>
    private static Task<IResult> ListAsync(
        string? search, string? status, string? planType, string? siteId, DateTime? from, DateTime? to, string? clientId,
        MovementPlanService service, CancellationToken cancellationToken) =>
        service.ListAsync(new MovementPlanFilter(search, status, planType, siteId, from, to, clientId), cancellationToken);

    private static IResult GetOptions(MovementPlanService service) => Results.Ok(new MovementPlanOptionsResponse(
        MovementPlanTypes.All,
        TransportModes.All,
        TransportModes.NeedVehicle,
        MovementPlanStatus.All,
        MovementPlanTypes.All.ToDictionary(type => type, service.Settings.MovementTypeFor),
        service.Settings.VehicleCategories,
        service.Settings.Currency,
        service.Settings.MaxDurationDays));

    /// <summary>From / To Location choices of a site: "Site › Building › Floor › Zone" (Master Data).</summary>
    private static async Task<IResult> GetLocationsAsync(
        string siteId, string? search, string? clientId, MovementPlanService service, CancellationToken cancellationToken)
    {
        var scope = ClientScope(service.CurrentUser, clientId);
        var site = await service.Places.GetSiteAsync(siteId, scope, cancellationToken);
        if (site is null)
        {
            return Results.NotFound(new { message = $"Site '{siteId}' was not found in Master Data." });
        }

        var places = await service.Planning.GetPlacesAsync(site.Id, site.Code, scope, cancellationToken);
        return Results.Ok(places
            .Select(place => new PlanLocationOption(place.Kind, place.Id, place.Code,
                string.Join(" › ", new[]
                {
                    site.Name,
                    place.Kind == "Building" ? place.Name : place.BuildingName,
                    place.Kind == "Floor" ? place.Name : place.Kind == "Zone" ? place.FloorName : null,
                    place.Kind == "Zone" ? place.Name : null
                }.Where(part => !string.IsNullOrWhiteSpace(part))),
                place.BuildingName, place.FloorName))
            .Where(option => string.IsNullOrWhiteSpace(search) || option.Path.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase))
            .OrderBy(option => option.Path, StringComparer.OrdinalIgnoreCase)
            .ToList());
    }

    /// <summary>The Vehicle list: assets of the vehicle categories (Assets), with whether each is free for the dates.</summary>
    private static async Task<IResult> GetVehiclesAsync(
        string? search, DateTime? from, DateTime? to, string? excludePlanId, int? limit, string? clientId,
        MovementPlanService service, IMovementPlanRepository plans, AssetHoldings holdings, MovementCustodyIntegration integration,
        CancellationToken cancellationToken)
    {
        var scope = ClientScope(service.CurrentUser, clientId);
        var vehicles = await service.Planning.GetVehiclesAsync(service.Settings.VehicleCategories, search, scope,
            Math.Clamp(limit ?? DefaultOptionLimit, 1, MaxOptionLimit), cancellationToken);
        var start = (from ?? DateTime.UtcNow).Date;
        var end = (to ?? start).Date;
        var booked = await plans.GetBookingOverlapAsync(start, end, excludePlanId, scope, cancellationToken);
        var snapshots = vehicles.Count == 0 ? new Dictionary<string, AssetSnapshot>()
            : await integration.Assets.GetManyAsync(vehicles.Select(vehicle => vehicle.Id).ToList(), cancellationToken);

        var options = new List<PlanVehicleOption>();
        foreach (var vehicle in vehicles)
        {
            var conflicts = booked.Where(plan => plan.Vehicle?.AssetId == vehicle.Id)
                .Select(plan => $"Booked for {plan.PlanNumber} {plan.PlannedStart:dd MMM}–{plan.PlannedEnd:dd MMM}")
                .ToList();
            if (snapshots.TryGetValue(vehicle.Id, out var snapshot))
            {
                if (!snapshot.IsTransactable)
                {
                    conflicts.Add($"{snapshot.Lifecycle}");
                }

                conflicts.AddRange((await integration.Guard.CheckAsync(new AvailabilityRequest(
                        AvailabilityOperation.Movement, [vehicle.Id], start, end.AddDays(1), ClientId: scope), cancellationToken))
                    .Concat(await holdings.BlocksAsync(snapshot, start, end, null, cancellationToken))
                    .Select(block => block.ToString()));
            }

            options.Add(new PlanVehicleOption(vehicle.Id, vehicle.Code, vehicle.Name, vehicle.Tag, vehicle.AssetType, vehicle.Status,
                conflicts.Count == 0, conflicts.Distinct().ToList()));
        }

        return Results.Ok(options.OrderByDescending(option => option.Available).ThenBy(option => option.Code, StringComparer.OrdinalIgnoreCase).ToList());
    }

    /// <summary>The Driver list: active users (User Management), with whether each is free for the dates.</summary>
    private static async Task<IResult> GetDriversAsync(
        string? search, DateTime? from, DateTime? to, string? excludePlanId, int? limit, string? clientId,
        MovementPlanService service, IMovementPlanRepository plans, CancellationToken cancellationToken)
    {
        var scope = ClientScope(service.CurrentUser, clientId);
        var users = await service.Places.GetOwnersAsync(search, scope, Math.Clamp(limit ?? DefaultOptionLimit, 1, MaxOptionLimit), cancellationToken);
        var start = (from ?? DateTime.UtcNow).Date;
        var booked = await plans.GetBookingOverlapAsync(start, (to ?? start).Date, excludePlanId, scope, cancellationToken);
        return Results.Ok(users
            .Select(user =>
            {
                var plan = booked.FirstOrDefault(item => item.Driver?.UserId == user.UserId || item.Crew.Any(person => person.UserId == user.UserId));
                return new PlanDriverOption(user.UserId, user.Name, user.Department, user.JobTitle, plan is null, plan?.PlanNumber);
            })
            .OrderByDescending(option => option.Available)
            .ToList());
    }
}
