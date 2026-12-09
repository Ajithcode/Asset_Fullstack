using A360.MovementCustody.Domain.Entities;
using A360.MovementCustody.Integration.Tracking;
using A360.MovementCustody.Repository.Repositories;

namespace A360.MovementCustody.Api.Integration;

/// <param name="Connectivity">Online, Idle, Offline or Unknown (never heard).</param>
/// <param name="DistanceKm">From the last GPS fix to the destination; null without a fix or destination coordinates.</param>
public sealed record MovementAssetTracking(
    string AssetId,
    string? AssetTag,
    string? ObservedLocation,
    DateTime? LastSeenAt,
    string Connectivity,
    double? Battery,
    string? BatteryState,
    double? Latitude,
    double? Longitude,
    DateTime? FixAt,
    double? SpeedKmh,
    double? DistanceKm,
    DateTime? Eta);

/// <param name="Eta">When the last asset should arrive (In Transit only).</param>
public sealed record MovementTrackingResponse(
    string MovementId,
    string MovementNumber,
    string Status,
    string? Destination,
    double? DestinationLatitude,
    double? DestinationLongitude,
    DateTime? Eta,
    IReadOnlyList<MovementAssetTracking> Assets);

/// <summary>
/// Where the assets of a movement are now (observed by Tracking &amp; IoT), with distance and ETA to the destination
/// while In Transit: from the last GPS fix, at the reported speed or <see cref="TrackingSettings.DefaultTransitSpeedKmh"/>.
/// Read only: observations never change the movement.
/// </summary>
public sealed class MovementTracking(IAssetCurrentLocationRepository locations, ISiteCoordinates coordinates, TrackingSettings settings)
{
    /// <summary>Below this a reported speed is treated as standing still.</summary>
    private const double MovingKmh = 5;

    public async Task<MovementTrackingResponse> GetAsync(AssetMovement movement, DateTime now, CancellationToken cancellationToken)
    {
        var to = movement.ToLocation;
        var destination = await coordinates.GetAsync(to?.SiteId, to?.BuildingId, cancellationToken);
        var observed = (await locations.GetManyAsync(movement.Assets.Select(asset => asset.AssetId), cancellationToken))
            .ToDictionary(location => location.AssetId);
        var inTransit = movement.Status == AssetMovementStatus.InTransit;

        var rows = movement.Assets.Select(asset =>
        {
            var location = observed.GetValueOrDefault(asset.AssetId);
            var fix = GeoPoint.From(location?.Latitude, location?.Longitude);
            double? distance = fix is { } point && destination is { } target ? Math.Round(point.DistanceKmTo(target), 2) : null;
            DateTime? eta = null;
            if (inTransit && distance is { } km && location?.FixAt is { } fixAt)
            {
                var speed = location.SpeedKmh is >= MovingKmh ? location.SpeedKmh.Value : Math.Max(1, settings.DefaultTransitSpeedKmh);
                var arrival = fixAt.AddHours(km / speed);
                eta = arrival < now ? now : arrival;
            }

            return new MovementAssetTracking(
                asset.AssetId,
                asset.AssetTag,
                location?.LocationPath,
                location?.LastSeenAt,
                DeviceConnectivity.Of(location?.LastSeenAt, location?.DeviceStatus, now, settings),
                location?.Battery,
                BatteryState.Of(location?.Battery, settings),
                location?.Latitude,
                location?.Longitude,
                location?.FixAt,
                location?.SpeedKmh,
                distance,
                eta);
        }).ToList();

        return new MovementTrackingResponse(
            movement.Id,
            movement.MovementNumber,
            movement.Status,
            new[] { to?.SiteName, to?.BuildingName, to?.FloorName, to?.ZoneName, to?.RoomName }.Where(part => !string.IsNullOrWhiteSpace(part)) is var parts && parts.Any()
                ? string.Join(" › ", parts)
                : null,
            destination?.Latitude,
            destination?.Longitude,
            rows.Select(row => row.Eta).Max(),
            rows);
    }
}
