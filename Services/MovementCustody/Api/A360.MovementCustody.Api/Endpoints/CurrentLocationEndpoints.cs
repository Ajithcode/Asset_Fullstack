using A360.MovementCustody.Api.Integration;
using A360.Domain.Entities;
using A360.MovementCustody.Api.Board;
using A360.MovementCustody.Api.Contracts;
using A360.MovementCustody.Api.Location;
using A360.MovementCustody.Domain.Entities;
using A360.MovementCustody.Repository.Repositories;
using A360.Repository.Activity;
using A360.Security;
using static A360.MovementCustody.Api.Endpoints.EndpointSupport;

namespace A360.MovementCustody.Api.Endpoints;

/// <summary>
/// The Current Location screen: where every asset is now, from tag readings (kept up to date by the current location
/// worker) or a location verified by a person, whichever is newer. {assetId} is the asset's _id, registration id or tag.
/// </summary>
public static class CurrentLocationEndpoints
{
    private const string EntityName = "AssetCurrentLocation";
    private const int DefaultPageSize = 10;
    private const int MaxPageSize = 100;
    private const int LocationMaxLength = 300;
    private const int RemarksMaxLength = 500;

    public static RouteGroupBuilder MapCurrentLocationEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/current-locations")
            .WithTags("CurrentLocation");

        // Writes only on assets within the caller's sites and categories.
        group.AddEndpointFilter(AssetScopeFilter.ForAssetRoute());

        group.MapGet("", GetRowsAsync).WithName("GetCurrentLocations");
        group.MapGet("/summary", GetSummaryAsync).WithName("GetCurrentLocationSummary");
        group.MapGet("/filters", GetFiltersAsync).WithName("GetCurrentLocationFilters");
        group.MapGet("/map", GetMapAsync).WithName("GetCurrentLocationMap");
        group.MapGet("/export", ExportAsync).WithName("ExportCurrentLocations");
        group.MapGet("/{assetId}", GetDetailsAsync).WithName("GetAssetCurrentLocation");
        group.MapPost("/{assetId}/verify", VerifyAsync).WithName("VerifyAssetLocation");
        group.MapDelete("/{assetId}/verify", ClearVerificationAsync).WithName("ClearAssetLocationVerification");

        return group;
    }

    /// <summary>The Assets table: filtered, sorted (last seen first by default) and paged.</summary>
    private static async Task<IResult> GetRowsAsync(
        [AsParameters] CurrentLocationQuery query,
        int? page,
        int? pageSize,
        CurrentLocationBuilder builder,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var snapshot = await builder.LoadAsync(ClientScope(currentUser, query.ClientId), cancellationToken);
        var rows = builder.Rows(snapshot, query);

        var size = Math.Clamp(pageSize ?? DefaultPageSize, 1, MaxPageSize);
        var totalPages = Math.Max(1, (int)Math.Ceiling(rows.Count / (double)size));
        var current = Math.Clamp(page ?? 1, 1, totalPages);

        return Results.Ok(new CurrentLocationPageResponse(
            rows.Skip((current - 1) * size).Take(size).ToList(), current, size, rows.Count, totalPages));
    }

    /// <summary>The cards, for the assets matching the filters.</summary>
    private static async Task<IResult> GetSummaryAsync(
        [AsParameters] CurrentLocationQuery query,
        CurrentLocationBuilder builder,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var snapshot = await builder.LoadAsync(ClientScope(currentUser, query.ClientId), cancellationToken);
        return Results.Ok(builder.Summary(builder.Rows(snapshot, query)));
    }

    private static async Task<IResult> GetFiltersAsync(
        string? clientId,
        CurrentLocationBuilder builder,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var snapshot = await builder.LoadAsync(ClientScope(currentUser, clientId), cancellationToken);
        var all = builder.Rows(snapshot, new CurrentLocationQuery(null, null, null, null, null, null, null, clientId));
        return Results.Ok(CurrentLocationBuilder.Filters(all));
    }

    /// <summary>Map View / Floor Plan: the chosen floor (default: the one with most assets) with the filtered assets on it.</summary>
    private static async Task<IResult> GetMapAsync(
        [AsParameters] CurrentLocationQuery query,
        string? floorPlanId,
        CurrentLocationBuilder builder,
        ITrackedLocationReader trackingReader,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var snapshot = await builder.LoadAsync(ClientScope(currentUser, query.ClientId), cancellationToken);
        var rows = builder.Rows(snapshot, query);
        var (floors, chosen, markers) = CurrentLocationBuilder.Map(snapshot, rows, floorPlanId);

        var ids = floors.Select(floor => floor.FloorPlanId).ToList();
        if (chosen is not null && !ids.Contains(chosen))
        {
            ids.Add(chosen);
        }

        var plans = await trackingReader.GetFloorPlansAsync(ids, cancellationToken);
        var options = floors
            .Select(floor => plans.FirstOrDefault(plan => plan.FloorPlanId == floor.FloorPlanId) is { } plan
                ? floor with { Name = plan.Name ?? floor.Name, LocationPath = plan.LocationPath }
                : floor)
            .ToList();

        return Results.Ok(new CurrentLocationMapResponse(
            options, chosen, plans.FirstOrDefault(plan => plan.FloorPlanId == chosen), markers));
    }

    private static async Task<IResult> ExportAsync(
        [AsParameters] CurrentLocationQuery query,
        CurrentLocationBuilder builder,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var snapshot = await builder.LoadAsync(ClientScope(currentUser, query.ClientId), cancellationToken);
        var rows = builder.Rows(snapshot, query);

        return CsvFile.Result(
            $"current-location-{DateTime.UtcNow:yyyyMMdd}.csv",
            ["Asset ID", "Asset Name", "Category", "Asset Type", "Model", "Serial No", "Tag ID", "Current Location", "Source",
             "Registered Location", "Location Mismatch", "Custodian", "Last Seen", "Status", "Movement"],
            rows.Select(row => new[]
            {
                row.AssetCode, row.AssetName, row.Category, row.AssetType, row.Model, row.SerialNumber,
                string.Join(" ", row.TagIds), row.CurrentLocation, row.LocationSource, row.RegisteredLocation,
                row.LocationMismatch ? "Yes" : "No", row.Custodian, CsvFile.DateTime(row.LastSeenAt), row.StatusLabel,
                row.MovementStatus
            }));
    }

    /// <summary>The Asset Details panel.</summary>
    private static async Task<IResult> GetDetailsAsync(
        string assetId,
        CurrentLocationBuilder builder,
        IAssetCurrentLocationRepository locationRepository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var snapshot = await builder.LoadAsync(ClientScope(currentUser, null), cancellationToken);
        var asset = snapshot.Find(assetId);
        if (asset is null)
        {
            return Results.NotFound(new { message = "Asset not found." });
        }

        var now = DateTime.UtcNow;
        var row = builder.Row(snapshot, asset, now);
        var location = snapshot.Locations.GetValueOrDefault(asset.Id);

        return Results.Ok(CurrentLocationBuilder.Details(row, asset, location, snapshot.Custody.GetValueOrDefault(asset.Id), now));
    }

    /// <summary>
    /// Verify Location: a person records where the asset is. Shown until a newer tag reading arrives; the reading
    /// never erases it (both are kept).
    /// </summary>
    private static async Task<IResult> VerifyAsync(
        string assetId,
        VerifyLocationRequest request,
        IRegisteredAssetReader assetReader,
        IAssetCurrentLocationRepository locationRepository,
        CurrentLocationBuilder builder,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var errors = new Dictionary<string, string[]>();
        var name = request.Location?.Name?.Trim();
        if (string.IsNullOrEmpty(name))
        {
            errors["Location.Name"] = ["Location is required"];
        }
        else if (name.Length > LocationMaxLength)
        {
            errors["Location.Name"] = [$"Location cannot be longer than {LocationMaxLength} characters"];
        }

        var method = string.IsNullOrWhiteSpace(request.Method)
            ? "Manual"
            : LocationVerificationMethods.All.FirstOrDefault(value => string.Equals(value, request.Method.Trim(), StringComparison.OrdinalIgnoreCase));
        if (method is null)
        {
            errors["Method"] = [$"Method must be one of: {string.Join(", ", LocationVerificationMethods.All)}"];
        }

        if (request.VerifiedAt > now.AddMinutes(5))
        {
            errors["VerifiedAt"] = ["VerifiedAt cannot be in the future"];
        }

        if (request.Remarks?.Trim().Length > RemarksMaxLength)
        {
            errors["Remarks"] = [$"Remarks cannot be longer than {RemarksMaxLength} characters"];
        }

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var asset = await FindAssetAsync(assetId, assetReader, currentUser, cancellationToken);
        if (asset is null)
        {
            return Results.NotFound(new { message = "Asset not found." });
        }

        var location = await locationRepository.GetAsync(asset.Id, cancellationToken) ?? new AssetCurrentLocation { AssetId = asset.Id };
        location.VerifiedLocation = name;
        location.VerifiedLocationId = Text.Clean(request.Location!.Id);
        location.VerificationMethod = method;
        location.VerifiedBy = Actor(currentUser);
        location.VerifiedAt = request.VerifiedAt is { } at ? DateTime.SpecifyKind(at, at.Kind == DateTimeKind.Unspecified ? DateTimeKind.Utc : at.Kind).ToUniversalTime() : now;
        location.VerificationRemarks = Text.Clean(request.Remarks);
        location.ClientId ??= asset.ClientId;
        location.UpdatedAt = now;
        // Only the verified fields: a device reading saved meanwhile is kept.
        await locationRepository.SetVerificationAsync(location.AssetId, location, location.ClientId, cancellationToken);

        await eventLogger.LogAsync(EntityName, asset.Id, $"{asset.Code}: Location verified ({name})", EventAction.Updated, cancellationToken);

        return await GetDetailsAsync(asset.Id, builder, locationRepository, currentUser, cancellationToken);
    }

    /// <summary>Removes a location verified by mistake; the tracked location (if any) is shown again.</summary>
    private static async Task<IResult> ClearVerificationAsync(
        string assetId,
        IRegisteredAssetReader assetReader,
        IAssetCurrentLocationRepository locationRepository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var asset = await FindAssetAsync(assetId, assetReader, currentUser, cancellationToken);
        var location = asset is null ? null : await locationRepository.GetAsync(asset.Id, cancellationToken);
        if (location?.VerifiedAt is null)
        {
            return Results.NotFound(new { message = "The asset has no verified location." });
        }

        location.VerifiedLocation = null;
        location.VerifiedLocationId = null;
        location.VerificationMethod = null;
        location.VerifiedBy = null;
        location.VerifiedAt = null;
        location.VerificationRemarks = null;
        location.UpdatedAt = DateTime.UtcNow;
        await locationRepository.SetVerificationAsync(location.AssetId, null, null, cancellationToken);

        await eventLogger.LogAsync(EntityName, asset!.Id, $"{asset.Code}: Location verification removed", EventAction.Deleted, cancellationToken);

        return Results.NoContent();
    }

    private static async Task<RegisteredAsset?> FindAssetAsync(
        string assetId, IRegisteredAssetReader assetReader, ICurrentUserAccessor currentUser, CancellationToken cancellationToken)
    {
        var value = assetId.Trim();
        var asset = await assetReader.FindAsync(value, cancellationToken) ?? await assetReader.FindByTagAsync(value, cancellationToken);
        var clientId = currentUser.GetCurrentUser()?.ClientId;
        return asset is not null && (string.IsNullOrWhiteSpace(clientId) || asset.ClientId is null || asset.ClientId == clientId) ? asset : null;
    }
}
