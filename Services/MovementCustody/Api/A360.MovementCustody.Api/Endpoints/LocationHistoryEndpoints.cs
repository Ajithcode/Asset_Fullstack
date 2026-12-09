using System.Globalization;
using A360.MovementCustody.Api.Board;
using A360.MovementCustody.Api.Contracts;
using A360.MovementCustody.Domain.Entities;
using A360.MovementCustody.Repository.Repositories;
using A360.Security;
using static A360.MovementCustody.Api.Endpoints.EndpointSupport;

namespace A360.MovementCustody.Api.Endpoints;

/// <summary>
/// The Location History screen (read only): where an asset has been, when it moved, how long it stayed and who had
/// custody, for a period of up to 93 days. {assetId} is the asset's _id, registration id (AR000001) or asset tag.
/// </summary>
public static class LocationHistoryEndpoints
{
    private const int DefaultPageSize = 10;
    private const int MaxPageSize = 100;
    private const int DefaultAssetOptionLimit = 50;
    private const int MaxAssetOptionLimit = 200;

    public static RouteGroupBuilder MapLocationHistoryEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/location-history")
            .WithTags("LocationHistory");

        group.MapGet("/assets", GetAssetOptionsAsync).WithName("GetLocationHistoryAssets");
        group.MapGet("/{assetId}", GetTimelineAsync).WithName("GetLocationHistory");
        group.MapGet("/{assetId}/summary", GetSummaryAsync).WithName("GetLocationHistorySummary");
        group.MapGet("/{assetId}/filters", GetFiltersAsync).WithName("GetLocationHistoryFilters");
        group.MapGet("/{assetId}/route", GetRouteAsync).WithName("GetLocationHistoryRoute");
        group.MapGet("/{assetId}/analytics", GetAnalyticsAsync).WithName("GetLocationHistoryAnalytics");
        group.MapGet("/{assetId}/asset", GetAssetDetailsAsync).WithName("GetLocationHistoryAssetDetails");
        group.MapGet("/{assetId}/export", ExportAsync).WithName("ExportLocationHistory");

        return group;
    }

    /// <summary>The Asset dropdown: registered assets, tracked ones (with a mapped tag) first.</summary>
    private static async Task<IResult> GetAssetOptionsAsync(
        string? search,
        bool? trackedOnly,
        int? limit,
        string? clientId,
        IRegisteredAssetReader assetReader,
        ITrackedLocationReader trackingReader,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var assets = await assetReader.GetAllAsync(ClientScope(currentUser, clientId), cancellationToken);
        var mapped = await trackingReader.GetMappedAssetReferencesAsync(cancellationToken);
        var term = search?.Trim();

        var options = assets
            .Where(asset => string.IsNullOrEmpty(term)
                || new[] { asset.Code, asset.AssetTag, asset.AssetName, asset.Model }
                    .Any(value => value?.Contains(term, StringComparison.OrdinalIgnoreCase) == true))
            .Select(asset => new LocationHistoryAssetOption(
                asset.Id, asset.Code, asset.AssetName, asset.Category,
                new[] { asset.Id, asset.RegistrationId, asset.AssetTag }.Any(reference => reference is not null && mapped.Contains(reference))))
            .Where(option => trackedOnly != true || option.Tracked)
            .OrderByDescending(option => option.Tracked)
            .ThenBy(option => option.AssetCode, StringComparer.OrdinalIgnoreCase)
            .Take(Math.Clamp(limit ?? DefaultAssetOptionLimit, 1, MaxAssetOptionLimit))
            .ToList();

        return Results.Ok(options);
    }

    /// <summary>The Location Timeline tab with the cards: filtered, sorted (newest first by default) and paged.</summary>
    private static async Task<IResult> GetTimelineAsync(
        string assetId,
        [AsParameters] LocationHistoryQuery query,
        int? page,
        int? pageSize,
        LocationHistoryBuilder builder,
        IRegisteredAssetReader assetReader,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var (data, problem) = await LoadAsync(assetId, query, builder, assetReader, currentUser, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        var entries = LocationHistoryBuilder.Filter(LocationHistoryBuilder.Entries(data!), query);
        var size = Math.Clamp(pageSize ?? DefaultPageSize, 1, MaxPageSize);
        var totalPages = Math.Max(1, (int)Math.Ceiling(entries.Count / (double)size));
        var current = Math.Clamp(page ?? 1, 1, totalPages);

        return Results.Ok(new LocationHistoryPageResponse(
            LocationHistoryBuilder.Summary(data!, entries),
            entries.Skip((current - 1) * size).Take(size).ToList(),
            current,
            size,
            entries.Count,
            totalPages));
    }

    /// <summary>The cards (and the Summary tab) for the period and filters.</summary>
    private static async Task<IResult> GetSummaryAsync(
        string assetId,
        [AsParameters] LocationHistoryQuery query,
        LocationHistoryBuilder builder,
        IRegisteredAssetReader assetReader,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var (data, problem) = await LoadAsync(assetId, query, builder, assetReader, currentUser, cancellationToken);
        return problem ?? Results.Ok(LocationHistoryBuilder.Summary(
            data!, LocationHistoryBuilder.Filter(LocationHistoryBuilder.Entries(data!), query)));
    }

    /// <summary>Values of the Location, Movement Type, Custodian and Event dropdowns for the period.</summary>
    private static async Task<IResult> GetFiltersAsync(
        string assetId,
        DateTime? from,
        DateTime? to,
        string? clientId,
        LocationHistoryBuilder builder,
        IRegisteredAssetReader assetReader,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var query = new LocationHistoryQuery(from, to, null, null, null, null, null, null, clientId);
        var (data, problem) = await LoadAsync(assetId, query, builder, assetReader, currentUser, cancellationToken);
        return problem ?? Results.Ok(LocationHistoryBuilder.Filters(LocationHistoryBuilder.Entries(data!)));
    }

    /// <summary>
    /// The Map &amp; Route tab and the Movement Route (Map) panel: the floor plan (image and zones) and where the asset
    /// stayed on it, in time order. floorPlanId picks the floor; default the floor it was seen on last.
    /// </summary>
    private static async Task<IResult> GetRouteAsync(
        string assetId,
        DateTime? from,
        DateTime? to,
        string? floorPlanId,
        string? clientId,
        LocationHistoryBuilder builder,
        IRegisteredAssetReader assetReader,
        ITrackedLocationReader trackingReader,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var query = new LocationHistoryQuery(from, to, null, null, null, null, null, null, clientId);
        var (data, problem) = await LoadAsync(assetId, query, builder, assetReader, currentUser, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        var (floors, chosen, points) = LocationHistoryBuilder.Route(data!, floorPlanId);
        var plans = await trackingReader.GetFloorPlansAsync(floors.Select(floor => floor.FloorPlanId).ToList(), cancellationToken);
        var map = chosen is null ? null : plans.FirstOrDefault(plan => plan.FloorPlanId == chosen);

        var options = floors
            .Select(floor => plans.FirstOrDefault(plan => plan.FloorPlanId == floor.FloorPlanId) is { } plan
                ? floor with { Name = plan.Name ?? floor.Name, LocationPath = plan.LocationPath }
                : floor)
            .ToList();

        return Results.Ok(new LocationRouteResponse(options, chosen, map, points, Inferred: true));
    }

    /// <param name="utcOffsetMinutes">The user's offset from UTC, so movements per day follow the user's days.</param>
    private static async Task<IResult> GetAnalyticsAsync(
        string assetId,
        [AsParameters] LocationHistoryQuery query,
        int? utcOffsetMinutes,
        LocationHistoryBuilder builder,
        IRegisteredAssetReader assetReader,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var (data, problem) = await LoadAsync(assetId, query, builder, assetReader, currentUser, cancellationToken);
        return problem ?? Results.Ok(LocationHistoryBuilder.Analytics(
            data!, LocationHistoryBuilder.Filter(LocationHistoryBuilder.Entries(data!), query), utcOffsetMinutes));
    }

    /// <summary>The Asset Details panel: the asset now, not limited to the period.</summary>
    private static async Task<IResult> GetAssetDetailsAsync(
        string assetId,
        IRegisteredAssetReader assetReader,
        ITrackedLocationReader trackingReader,
        ICustodyRecordRepository custodyRepository,
        IOwnershipAssignmentRepository assignmentRepository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var asset = await FindAssetAsync(assetId, assetReader, currentUser, cancellationToken);
        if (asset is null)
        {
            return Results.NotFound(new { message = "Asset not found." });
        }

        var tags = await trackingReader.GetTagsAsync(asset, cancellationToken);
        var lastSeen = await trackingReader.GetLastSeenAsync(tags, cancellationToken);

        CustodyRecord? custody = null;
        OwnershipAssignment? assignment = null;
        foreach (var id in new[] { asset.Id, asset.RegistrationId }.OfType<string>().Distinct())
        {
            custody ??= await custodyRepository.GetCurrentForAssetAsync(id, cancellationToken);
            assignment ??= await assignmentRepository.GetActiveForAssetAsync(id, cancellationToken);
        }

        custody = Visible(custody, currentUser) ? custody : null;
        assignment = Visible(assignment, currentUser) ? assignment : null;

        return Results.Ok(new LocationHistoryAssetResponse(
            asset.Id,
            asset.Code,
            asset.AssetTag,
            asset.AssetName,
            asset.Category,
            asset.AssetType,
            asset.Model,
            asset.SerialNumber,
            asset.ImageUrl,
            tags.Select(tag => tag.TagId).ToList(),
            lastSeen?.Location ?? asset.Location,
            lastSeen is null ? "Registered" : "Tracking",
            lastSeen?.LastSeenAt,
            custody?.Custodian.CustodianName,
            custody is null ? "Not In Custody" : custody.CheckOutId is not null ? "Checked-Out" : "In Custody",
            assignment?.AssignedTo.Name ?? asset.Owner,
            asset.LifecycleStatus,
            asset.Condition));
    }

    /// <summary>The timeline with the filters applied, as CSV.</summary>
    private static async Task<IResult> ExportAsync(
        string assetId,
        [AsParameters] LocationHistoryQuery query,
        LocationHistoryBuilder builder,
        IRegisteredAssetReader assetReader,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var (data, problem) = await LoadAsync(assetId, query, builder, assetReader, currentUser, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        var entries = LocationHistoryBuilder.Filter(LocationHistoryBuilder.Entries(data!), query);
        var code = new string(data!.Asset.Code.Select(character => char.IsLetterOrDigit(character) || character == '-' ? character : '-').ToArray());

        return CsvFile.Result(
            $"location-history-{code}-{DateTime.UtcNow:yyyyMMdd}.csv",
            ["#", "Date & Time", "Location", "From", "To", "Movement Type", "Event Source", "Event", "Custodian", "Arrived",
             "Departed", "Dwell Time", "Dwell Seconds", "Reference", "Gateways", "Readings", "Inferred"],
            entries.Select(entry => new[]
            {
                entry.Number.ToString(CultureInfo.InvariantCulture), CsvFile.DateTime(entry.Timestamp), entry.Location,
                entry.FromLocation, entry.ToLocation, entry.MovementType, entry.EventSource, entry.Event, entry.Custodian,
                CsvFile.DateTime(entry.ArrivedAt), CsvFile.DateTime(entry.DepartedAt), entry.Dwell,
                entry.DwellSeconds?.ToString(CultureInfo.InvariantCulture), entry.ReferenceNumber,
                string.Join(" ", entry.GatewayIds), entry.ReadingCount?.ToString(CultureInfo.InvariantCulture),
                entry.Inferred ? "Yes" : "No"
            }));
    }

    private static async Task<(LocationHistoryData? Data, IResult? Problem)> LoadAsync(
        string assetId,
        LocationHistoryQuery query,
        LocationHistoryBuilder builder,
        IRegisteredAssetReader assetReader,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var (from, to, error) = LocationHistoryBuilder.Period(query.From, query.To);
        if (error is not null)
        {
            return (null, Results.ValidationProblem(new Dictionary<string, string[]> { ["Period"] = [error] }));
        }

        var asset = await FindAssetAsync(assetId, assetReader, currentUser, cancellationToken);
        if (asset is null)
        {
            return (null, Results.NotFound(new { message = "Asset not found." }));
        }

        var data = await builder.LoadAsync(asset, from, to, ClientScope(currentUser, query.ClientId), cancellationToken);
        return (data, null);
    }

    /// <summary>By _id or registration id, else by asset tag; null when not found or of another client.</summary>
    private static async Task<RegisteredAsset?> FindAssetAsync(
        string assetId, IRegisteredAssetReader assetReader, ICurrentUserAccessor currentUser, CancellationToken cancellationToken)
    {
        var value = assetId.Trim();
        var asset = await assetReader.FindAsync(value, cancellationToken)
            ?? await assetReader.FindByTagAsync(value, cancellationToken);
        if (asset is null)
        {
            return null;
        }

        var clientId = currentUser.GetCurrentUser()?.ClientId;
        return string.IsNullOrWhiteSpace(clientId) || asset.ClientId is null || asset.ClientId == clientId ? asset : null;
    }
}
