using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;
using A360.Tracking.Api.Alerts;
using A360.Tracking.Api.Contracts;
using A360.Tracking.Api.Validation;
using A360.Tracking.Domain.Entities;
using A360.Tracking.Repository.Repositories;

namespace A360.Tracking.Api.Endpoints;

/// <summary>Geofence & Alerts → Alert Rule Builder, addressed by alert rule id.</summary>
public static class AlertRuleEndpoints
{
    private const string EntityType = "AlertRule";

    public static RouteGroupBuilder MapAlertRuleEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/alert-rules").WithTags("Alert Rules");

        group.MapGet("", GetAlertRulesAsync).WithName("GetAlertRules");
        group.MapGet("/{id}", GetAlertRuleAsync).WithName("GetAlertRuleById");
        group.MapPost("", CreateAlertRuleAsync).WithName("CreateAlertRule");
        group.MapPut("/{id}", UpdateAlertRuleAsync).WithName("UpdateAlertRule");
        group.MapDelete("/{id}", DeleteAlertRuleAsync).WithName("DeleteAlertRule");

        return group;
    }

    private static async Task<IResult> GetAlertRulesAsync(
        IAlertRuleRepository repository,
        MongoDB.Driver.IMongoDatabase database,
        CancellationToken cancellationToken,
        string? geofenceId = null)
    {
        // The Device Offline engine's system rules are not zone rules: not shown in the Rule Builder
        var rules = TrackingRecords.Listed(await repository.GetAllAsync(cancellationToken)).Where(rule => !AlertRuleTrigger.DeviceRules.Contains(rule.Trigger));

        if (!string.IsNullOrWhiteSpace(geofenceId))
        {
            rules = rules.Where(rule => rule.GeofenceId == geofenceId.Trim());
        }

        var zones = await A360.Repository.Repositories.ZoneNames.GetAsync(database, cancellationToken);
        return Results.Ok(rules.Select(r => AlertRuleResponse.FromEntity(r, zones)).ToList());
    }

    private static async Task<IResult> GetAlertRuleAsync(
        string id,
        IAlertRuleRepository repository,
        CancellationToken cancellationToken)
    {
        var rule = await repository.GetByIdAsync(id.Trim(), cancellationToken);
        return rule is null || rule.IsDeleted
            ? NotFound(id)
            : Results.Ok(AlertRuleResponse.FromEntity(rule));
    }

    private static async Task<IResult> CreateAlertRuleAsync(
        CreateAlertRuleRequest request,
        IAlertRuleRepository repository,
        IGeofenceRepository geofenceRepository,
        MapZoneLookup zoneLookup,
        ICurrentUserAccessor currentUserAccessor,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var validationErrors = request.Validate();
        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var (geofence, zone, notFound) = await ResolveTargetAsync(request, geofenceRepository, zoneLookup, cancellationToken);
        if (notFound is not null)
        {
            return notFound;
        }

        var rule = request.ToEntity(geofence, zone, currentUserAccessor.GetCurrentUser());

        if (await repository.NameExistsAsync(rule.GeofenceId, rule.Name, cancellationToken: cancellationToken))
        {
            return Results.Conflict(new { message = $"Alert rule '{rule.Name}' already exists for {rule.GeofenceName}." });
        }

        await repository.CreateAsync(rule, cancellationToken);
        if (geofence is not null)
        {
            await geofenceRepository.IncrementRuleCountAsync(geofence.Id, cancellationToken);
        }

        await eventLogger.LogAsync(EntityType, rule.Id, $"{rule.GeofenceName} - {rule.Name}", EventAction.Created, cancellationToken);

        return Results.Created($"/api/alert-rules/{rule.Id}", AlertRuleResponse.FromEntity(rule));
    }

    /// <summary>Takes the same body as create; moving a rule to another geofence moves its count too.</summary>
    private static async Task<IResult> UpdateAlertRuleAsync(
        string id,
        CreateAlertRuleRequest request,
        IAlertRuleRepository repository,
        IGeofenceRepository geofenceRepository,
        MapZoneLookup zoneLookup,
        ICurrentUserAccessor currentUserAccessor,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var validationErrors = request.Validate();
        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var existing = await repository.GetByIdAsync(id.Trim(), cancellationToken);
        if (existing is null || existing.IsDeleted)
        {
            return NotFound(id);
        }

        var (geofence, zone, notFound) = await ResolveTargetAsync(request, geofenceRepository, zoneLookup, cancellationToken);
        if (notFound is not null)
        {
            return notFound;
        }

        var currentUser = currentUserAccessor.GetCurrentUser();
        var rule = request.ToEntity(geofence, zone, currentUser).Replacing(existing, currentUser);

        if (await repository.NameExistsAsync(rule.GeofenceId, rule.Name, existing.Id, cancellationToken))
        {
            return Results.Conflict(new { message = $"Alert rule '{rule.Name}' already exists for {rule.GeofenceName}." });
        }

        if (!await repository.UpdateAsync(existing.Id, rule, cancellationToken))
        {
            return NotFound(id);
        }

        if (rule.GeofenceId != existing.GeofenceId)
        {
            if (existing.MapZoneId is null)
            {
                await geofenceRepository.DecrementRuleCountAsync(existing.GeofenceId, cancellationToken);
            }

            if (geofence is not null)
            {
                await geofenceRepository.IncrementRuleCountAsync(rule.GeofenceId, cancellationToken);
            }
        }

        await eventLogger.LogAsync(EntityType, rule.Id, $"{rule.GeofenceName} - {rule.Name}", EventAction.Updated, cancellationToken);

        return Results.Ok(AlertRuleResponse.FromEntity(rule));
    }

    private static async Task<IResult> DeleteAlertRuleAsync(
        string id,
        IAlertRuleRepository repository,
        IGeofenceRepository geofenceRepository,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var rule = await repository.GetByIdAsync(id.Trim(), cancellationToken);
        if (rule is null || rule.IsDeleted)
        {
            return NotFound(id);
        }

        if (!await repository.DeleteAsync(rule.Id, cancellationToken))
        {
            return NotFound(id);
        }

        if (rule.MapZoneId is null)
        {
            await geofenceRepository.DecrementRuleCountAsync(rule.GeofenceId, cancellationToken);
        }

        await eventLogger.LogAsync(EntityType, rule.Id, $"{rule.GeofenceName} - {rule.Name}", EventAction.Deleted, cancellationToken);
        return Results.NoContent();
    }

    /// <summary>The rule watches a floor plan zone (MapZoneId) or an outdoor geofence (GeofenceId).</summary>
    private static async Task<(Geofence? Geofence, MapZoneRef? Zone, IResult? NotFound)> ResolveTargetAsync(
        CreateAlertRuleRequest request,
        IGeofenceRepository geofenceRepository,
        MapZoneLookup zoneLookup,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(request.MapZoneId))
        {
            var zone = await zoneLookup.GetAsync(request.MapZoneId, cancellationToken);
            return zone is null
                ? (null, null, Results.ValidationProblem(new Dictionary<string, string[]> { ["MapZoneId"] = [$"Floor plan zone '{request.MapZoneId}' was not found"] }))
                : (null, zone, null);
        }

        var geofence = await GetGeofenceAsync(request.GeofenceId!, geofenceRepository, cancellationToken);
        return geofence is null ? (null, null, GeofenceNotFound(request.GeofenceId!)) : (geofence, null, null);
    }

    private static async Task<Geofence?> GetGeofenceAsync(string geofenceId, IGeofenceRepository geofenceRepository, CancellationToken cancellationToken)
    {
        var geofence = await geofenceRepository.GetByIdAsync(geofenceId.Trim(), cancellationToken);
        return geofence is null || geofence.IsDeleted ? null : geofence;
    }

    private static IResult GeofenceNotFound(string geofenceId)
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["GeofenceId"] = [$"Geofence '{geofenceId}' was not found"]
        });
    }

    private static IResult NotFound(string id)
    {
        return Results.NotFound(new { message = $"Alert rule '{id}' was not found." });
    }
}
