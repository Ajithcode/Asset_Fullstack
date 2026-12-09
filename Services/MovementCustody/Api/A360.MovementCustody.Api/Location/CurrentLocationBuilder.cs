using A360.Domain.Policies;
using A360.MovementCustody.Api.Contracts;
using A360.MovementCustody.Integration.Administration;
using A360.MovementCustody.Integration.Tracking;
using A360.MovementCustody.Domain.Entities;
using A360.MovementCustody.Repository.Repositories;

namespace A360.MovementCustody.Api.Location;

/// <summary>Assets, their current locations, open custody and tags, loaded once per request and indexed by asset.</summary>
public sealed class CurrentLocationSnapshot
{
    private readonly Dictionary<string, RegisteredAsset> _assetsByKey = new(StringComparer.OrdinalIgnoreCase);

    public CurrentLocationSnapshot(
        IReadOnlyList<RegisteredAsset> assets,
        IEnumerable<AssetCurrentLocation> locations,
        IEnumerable<CustodyRecord> openCustody,
        IEnumerable<TagMapping> tags,
        PolicySet? freshness = null)
    {
        Assets = assets;
        Freshness = freshness;
        foreach (var asset in assets)
        {
            _assetsByKey[asset.Id] = asset;
            if (asset.RegistrationId is not null) _assetsByKey.TryAdd(asset.RegistrationId, asset);
            if (asset.AssetTag is not null) _assetsByKey.TryAdd(asset.AssetTag, asset);
        }

        Locations = locations.ToDictionary(location => location.AssetId);
        Custody = openCustody
            .Where(record => _assetsByKey.ContainsKey(record.AssetId))
            .GroupBy(record => _assetsByKey[record.AssetId].Id)
            .ToDictionary(group => group.Key, group => group.MaxBy(record => record.CheckedOutAt)!);
        TagIds = tags
            .Where(tag => _assetsByKey.ContainsKey(tag.AssetReference))
            .GroupBy(tag => _assetsByKey[tag.AssetReference].Id)
            .ToDictionary(group => group.Key, group => (IReadOnlyList<string>)group.Select(tag => tag.TagId).Distinct(StringComparer.OrdinalIgnoreCase).ToList());
    }

    public IReadOnlyList<RegisteredAsset> Assets { get; }
    public IReadOnlyDictionary<string, AssetCurrentLocation> Locations { get; }
    public IReadOnlyDictionary<string, CustodyRecord> Custody { get; }
    public IReadOnlyDictionary<string, IReadOnlyList<string>> TagIds { get; }

    /// <summary>Administration's Location Freshness policies; null or empty means the configured settings apply.</summary>
    public PolicySet? Freshness { get; }

    /// <summary>By _id, registration id or asset tag.</summary>
    public RegisteredAsset? Find(string reference) => _assetsByKey.GetValueOrDefault(reference.Trim());
}

/// <summary>
/// Builds the Current Location screen: each registered asset with where it was last seen (tag readings, kept up to
/// date by <see cref="CurrentLocationWorker"/>) or verified by a person, whichever is newer; else its registered
/// location. Custodian from Custody Management.
/// </summary>
public sealed class CurrentLocationBuilder(
    IRegisteredAssetReader assetReader,
    IAssetCurrentLocationRepository locationRepository,
    ICustodyRecordRepository custodyRepository,
    ITrackedLocationReader trackingReader,
    CurrentLocationSettings settings,
    IPolicyProvider? policies = null,
    TrackingSettings? tracking = null)
{
    private const string AllValue = "All";
    private const string Separator = " › ";

    public async Task<CurrentLocationSnapshot> LoadAsync(string? clientId, CancellationToken cancellationToken)
    {
        var assets = await assetReader.GetAllAsync(clientId, cancellationToken);
        var locations = await locationRepository.GetAllAsync(cancellationToken);
        var custody = await custodyRepository.SearchAsync(
            new CustodyRecordFilter(null, CustodyStatus.CheckedOut, null, null, false, clientId), cancellationToken);
        var tags = await trackingReader.GetTagMappingsAsync(cancellationToken);
        var freshness = policies is null ? null : await policies.LoadAsync(MovementCustodyPolicyTypes.LocationFreshness, clientId, cancellationToken);

        return new CurrentLocationSnapshot(assets, locations, custody, tags, freshness);
    }

    public CurrentLocationRow Row(CurrentLocationSnapshot snapshot, RegisteredAsset asset, DateTime now)
    {
        var location = snapshot.Locations.GetValueOrDefault(asset.Id);
        var custody = snapshot.Custody.GetValueOrDefault(asset.Id);
        var tagIds = snapshot.TagIds.GetValueOrDefault(asset.Id) ?? (location?.TagId is { } tag ? [tag] : []);

        var tracked = location?.LastSeenAt;
        var verified = location?.VerifiedAt;
        var useVerified = verified is not null && (tracked is null || verified > tracked);
        var lastSeen = useVerified ? verified : tracked;
        var current = useVerified ? location!.VerifiedLocation : tracked is not null ? location!.LocationPath : null;
        var source = useVerified ? location!.VerificationMethod ?? "Manual"
            : tracked is not null ? location!.Technology ?? "Tracking"
            : "Registered";

        // A Location Freshness policy (company → site → category → asset) wins over the configured settings.
        var policy = snapshot.Freshness is { IsEmpty: false } set
            ? set.For(asset.SiteId, asset.Category, new[] { asset.Id, asset.RegistrationId, asset.AssetTag }.OfType<string>().ToList()).Rules
            : null;
        var freshness = policy?.FreshnessHours is > 0 and var hours ? TimeSpan.FromHours(hours) : settings.FreshnessFor(asset.AssetType);
        var movingWithin = policy?.MovingWithinMinutes is > 0 and var minutes ? minutes : settings.MovingWithinMinutes;
        var moving = !useVerified && tracked is not null && location!.PreviousLocationPath is not null
            && location.PlaceSince >= now.AddMinutes(-Math.Max(1, movingWithin));

        string status;
        if (lastSeen is not null)
        {
            status = now - lastSeen.Value <= freshness ? (moving ? CurrentLocationStatus.InMovement : CurrentLocationStatus.Located) : CurrentLocationStatus.Stale;
        }
        else
        {
            status = tagIds.Count > 0 ? CurrentLocationStatus.NotLocated : CurrentLocationStatus.NotTracked;
        }

        var movement = useVerified || tracked is null ? MovementStatuses.Unknown : moving ? MovementStatuses.Moving : MovementStatuses.Stationary;

        return new CurrentLocationRow(
            asset.Id,
            asset.Code,
            asset.AssetTag,
            asset.AssetName,
            asset.Category,
            asset.AssetType,
            asset.Model,
            asset.SerialNumber,
            tagIds,
            current ?? asset.Location,
            source,
            asset.Location,
            current is not null && Mismatch(current, asset.Location),
            custody?.Custodian.CustodianName,
            custody?.Id,
            lastSeen,
            status,
            status == CurrentLocationStatus.Stale ? $"Last Seen > {FormatHours(freshness)}" : status,
            movement,
            useVerified ? verified : location?.PlaceSince,
            useVerified ? null : location?.FloorPlanId,
            useVerified ? null : location?.ZoneName,
            location?.LastSeenAt is null ? null : DeviceConnectivity.Of(location.LastSeenAt, location.DeviceStatus, now, tracking ?? new TrackingSettings()),
            location?.Battery,
            BatteryState.Of(location?.Battery, tracking ?? new TrackingSettings()),
            location?.Latitude,
            location?.Longitude,
            location?.SpeedKmh);
    }

    public List<CurrentLocationRow> Rows(CurrentLocationSnapshot snapshot, CurrentLocationQuery query)
    {
        var now = DateTime.UtcNow;
        var search = query.Search?.Trim();
        var location = IsAll(query.Location) ? null : query.Location!.Trim();
        var status = IsAll(query.Status) ? null : NormalizeStatus(query.Status!.Trim());

        var rows = snapshot.Assets
            .Select(asset => Row(snapshot, asset, now))
            .Where(row => Matches(row.AssetType, query.AssetType)
                && Matches(row.Category, query.Category)
                && Matches(row.Custodian, query.Custodian))
            .Where(row => status is null
                || row.Status == status
                || (status == CurrentLocationStatus.Located && row.Status == CurrentLocationStatus.InMovement))
            .Where(row => location is null || StartsWithLocation(row.CurrentLocation, location))
            .Where(row => string.IsNullOrEmpty(search) || new[] { row.AssetCode, row.AssetTag, row.AssetName, row.SerialNumber, row.Model }
                .Concat(row.TagIds)
                .Any(value => value?.Contains(search, StringComparison.OrdinalIgnoreCase) == true));

        return (query.Sort?.Trim().ToLowerInvariant() switch
        {
            "asset" => rows.OrderBy(row => row.AssetCode, StringComparer.OrdinalIgnoreCase),
            "location" => rows.OrderBy(row => row.CurrentLocation, StringComparer.OrdinalIgnoreCase).ThenBy(row => row.AssetCode, StringComparer.OrdinalIgnoreCase),
            _ => rows.OrderByDescending(row => row.LastSeenAt.HasValue).ThenByDescending(row => row.LastSeenAt).ThenBy(row => row.AssetCode, StringComparer.OrdinalIgnoreCase)
        }).ToList();
    }

    public CurrentLocationSummaryResponse Summary(IReadOnlyCollection<CurrentLocationRow> rows)
    {
        var located = rows.Count(row => row.Status is CurrentLocationStatus.Located or CurrentLocationStatus.InMovement);
        var notTracked = rows.Count(row => row.Status == CurrentLocationStatus.NotTracked);
        var tracked = rows.Count - notTracked;

        return new CurrentLocationSummaryResponse(
            rows.Count,
            located,
            Percent(located, rows.Count),
            rows.Count(row => row.Status == CurrentLocationStatus.Stale),
            rows.Count(row => row.Status == CurrentLocationStatus.NotLocated),
            notTracked,
            rows.Count(row => row.Status == CurrentLocationStatus.InMovement),
            rows.Count(row => row.Custodian is not null),
            tracked,
            Percent(located, tracked),
            rows.Count(row => row.LocationMismatch && row.Status is CurrentLocationStatus.Located or CurrentLocationStatus.InMovement),
            settings.FreshnessHours);
    }

    public static CurrentLocationFiltersResponse Filters(IReadOnlyCollection<CurrentLocationRow> rows)
    {
        // Each location and every level above it ("Plant A", "Plant A › Shop Floor", ...), so a site can be picked.
        var locations = rows
            .Select(row => row.CurrentLocation)
            .OfType<string>()
            .SelectMany(path =>
            {
                var levels = path.Split('›', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                return Enumerable.Range(1, levels.Length).Select(count => string.Join(Separator, levels.Take(count)));
            });

        return new CurrentLocationFiltersResponse(
            Distinct(rows.Select(row => row.AssetType)),
            Distinct(rows.Select(row => row.Category)),
            Distinct(locations),
            Distinct(rows.Select(row => row.Custodian)),
            CurrentLocationStatus.All);
    }

    public static (IReadOnlyList<RouteFloorOption> Floors, string? FloorPlanId, IReadOnlyList<CurrentLocationMarker> Markers) Map(
        CurrentLocationSnapshot snapshot, IReadOnlyCollection<CurrentLocationRow> rows, string? floorPlanId)
    {
        var placed = rows
            .Where(row => row.FloorPlanId is not null && row.Status is CurrentLocationStatus.Located or CurrentLocationStatus.InMovement or CurrentLocationStatus.Stale)
            .Select(row => (Row: row, Location: snapshot.Locations[row.AssetId]))
            .Where(item => item.Location.X is not null && item.Location.Y is not null)
            .ToList();

        var floors = placed
            .GroupBy(item => item.Row.FloorPlanId!)
            .Select(group => new RouteFloorOption(group.Key, group.First().Location.FloorName, null, group.Count()))
            .OrderByDescending(floor => floor.VisitCount)
            .ToList();

        var chosen = !string.IsNullOrWhiteSpace(floorPlanId) ? floorPlanId.Trim() : floors.FirstOrDefault()?.FloorPlanId;
        var markers = placed
            .Where(item => item.Row.FloorPlanId == chosen)
            .Select(item => new CurrentLocationMarker(
                item.Row.AssetId, item.Row.AssetCode, item.Row.AssetName, item.Location.X!.Value, item.Location.Y!.Value,
                item.Row.ZoneName, item.Row.Status, item.Row.LastSeenAt))
            .ToList();

        return (floors, chosen, markers);
    }

    public static CurrentLocationDetailsResponse Details(
        CurrentLocationRow row, RegisteredAsset asset, AssetCurrentLocation? location, CustodyRecord? custody, DateTime now)
    {
        var movement = row.MovementStatus switch
        {
            MovementStatuses.Moving => "Moving",
            MovementStatuses.Stationary when row.PlaceSince is { } since => $"Stationary (since {Age(now - since)})",
            _ => "Unknown"
        };

        var assetPath = Uri.EscapeDataString(asset.Id);
        var actions = new List<CustodyActionInfo>
        {
            new("move-asset", "Move Asset", true, null, "POST", "/api/asset-movements"),
            custody is null
                ? new("transfer-custody", "Transfer Custody", true, null, "POST", "/api/custody-records")
                : custody.CheckOutId is not null
                    ? new("transfer-custody", "Transfer Custody", false,
                        $"Checked out ({custody.CheckOutNumber}); check it in first", "POST", $"/api/custody-records/{custody.Id}/handover")
                    : new("transfer-custody", "Transfer Custody", true, null, "POST", $"/api/custody-records/{custody.Id}/handover"),
            new("location-history", "Location History", true, null, "GET", $"/api/location-history/{assetPath}"),
            new("verify-location", "Verify Location", true, null, "POST", $"/api/current-locations/{assetPath}/verify")
        };

        return new CurrentLocationDetailsResponse(
            row,
            asset.ImageUrl,
            asset.Condition,
            asset.LifecycleStatus,
            custody is null ? "Not In Custody" : custody.CheckOutId is not null ? "Checked-Out" : "In Custody",
            movement,
            location?.PreviousLocationPath,
            location?.PreviousLeftAt,
            location?.LastSeenAt is null ? null : new CurrentLocationTracking(
                location.TagId, location.Technology, location.GatewayId, location.GatewayName, location.LocationPath,
                location.FirstSeenAt, location.LastSeenAt, location.Rssi, location.Battery),
            location?.VerifiedAt is null ? null : new CurrentLocationVerification(
                location.VerifiedLocation, location.VerifiedLocationId, location.VerificationMethod, location.VerifiedBy,
                location.VerifiedAt, location.VerificationRemarks),
            actions);
    }

    /// <summary>"30d", "4h", "12m".</summary>
    private static string Age(TimeSpan span) =>
        span.TotalDays >= 1 ? $"{(int)span.TotalDays}d" : span.TotalHours >= 1 ? $"{(int)span.TotalHours}h" : $"{Math.Max(0, (int)span.TotalMinutes)}m";

    private static string FormatHours(TimeSpan freshness) =>
        freshness.TotalHours % 24 == 0 && freshness.TotalHours >= 48 ? $"{freshness.TotalDays:0}d" : $"{freshness.TotalHours:0}h";

    /// <summary>Different first level (site) when both are known.</summary>
    private static bool Mismatch(string observed, string? registered)
    {
        if (string.IsNullOrWhiteSpace(registered))
        {
            return false;
        }

        string Site(string path) => path.Split('›', 2)[0].Trim();
        return !observed.Contains('›') ? false : !string.Equals(Site(observed), Site(registered), StringComparison.OrdinalIgnoreCase);
    }

    private static bool StartsWithLocation(string? path, string wanted) =>
        path is not null
        && (string.Equals(path, wanted, StringComparison.OrdinalIgnoreCase)
            || path.StartsWith(wanted + " ›", StringComparison.OrdinalIgnoreCase));

    private static string? NormalizeStatus(string status) =>
        status.StartsWith("Last Seen", StringComparison.OrdinalIgnoreCase)
            ? CurrentLocationStatus.Stale
            : CurrentLocationStatus.All.FirstOrDefault(value => string.Equals(value, status, StringComparison.OrdinalIgnoreCase)) ?? status;

    private static decimal Percent(int part, int total) => total == 0 ? 0 : Math.Round(part * 100m / total, 2);

    private static bool IsAll(string? wanted) =>
        string.IsNullOrWhiteSpace(wanted) || wanted.StartsWith(AllValue, StringComparison.OrdinalIgnoreCase);

    private static bool Matches(string? value, string? wanted) =>
        IsAll(wanted) || string.Equals(value, wanted!.Trim(), StringComparison.OrdinalIgnoreCase);

    private static List<string> Distinct(IEnumerable<string?> values) =>
        values.OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();
}
