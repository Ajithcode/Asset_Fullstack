namespace A360.MovementCustody.Integration.Tracking;

public sealed class TrackingSettings
{
    public const string SectionName = "Tracking";

    /// <summary>Gateway ids or RFID reader names at exits: an asset read there without an approved movement or a check-out raises an exception.</summary>
    public List<string> ExitGates { get; set; } = [];

    /// <summary>A device heard within this many minutes (and reporting online) is Online.</summary>
    public int OnlineWithinMinutes { get; set; } = 2;

    /// <summary>Heard within this many minutes: Idle; older: Offline.</summary>
    public int IdleWithinMinutes { get; set; } = 10;

    public double LowBatteryPercent { get; set; } = 20;
    public double CriticalBatteryPercent { get; set; } = 10;

    /// <summary>ETA speed when the device reports none (or stands still).</summary>
    public double DefaultTransitSpeedKmh { get; set; } = 40;

    /// <summary>IoT alert types that become Movement &amp; Custody exceptions.</summary>
    public List<string> GeofenceAlertTypes { get; set; } = ["Geofence Exit", "Unauthorized Entry", "Location Lost"];

    public bool WorkerEnabled { get; set; } = true;
    public int WorkerIntervalSeconds { get; set; } = 30;

    /// <summary>On first start, IoT alerts raised within this many hours are read.</summary>
    public int BootstrapHours { get; set; } = 24;

    public bool IsExitGate(string? gatewayOrReader) =>
        !string.IsNullOrWhiteSpace(gatewayOrReader)
        && ExitGates.Any(gate => string.Equals(Normalize(gate), Normalize(gatewayOrReader), StringComparison.OrdinalIgnoreCase));

    /// <summary>Ids are compared as Tracking does: case-insensitive, without ':', '-' or spaces.</summary>
    public static string Normalize(string value) =>
        new(value.Trim().Where(c => c is not (':' or '-' or ' ')).ToArray());
}

public static class DeviceConnectivity
{
    public const string Online = "Online";
    public const string Idle = "Idle";
    public const string Offline = "Offline";
    public const string Unknown = "Unknown";

    /// <summary>Same rules as Tracking's telemetry overview: recent and reporting online, else Idle, else Offline.</summary>
    public static string Of(DateTime? lastSeenAt, string? deviceStatus, DateTime now, TrackingSettings settings)
    {
        if (lastSeenAt is null)
        {
            return Unknown;
        }

        var age = now - lastSeenAt.Value;
        if (deviceStatus is not null && !deviceStatus.Equals("online", StringComparison.OrdinalIgnoreCase))
        {
            return Offline;
        }

        return age <= TimeSpan.FromMinutes(settings.OnlineWithinMinutes) ? Online
            : age <= TimeSpan.FromMinutes(settings.IdleWithinMinutes) ? Idle
            : Offline;
    }
}

public static class BatteryState
{
    public const string Ok = "OK";
    public const string Low = "Low";
    public const string Critical = "Critical";

    public static string? Of(double? percent, TrackingSettings settings) =>
        percent is null ? null
        : percent < settings.CriticalBatteryPercent ? Critical
        : percent < settings.LowBatteryPercent ? Low
        : Ok;
}

public readonly record struct GeoPoint(double Latitude, double Longitude)
{
    public bool IsValid => Latitude is >= -90 and <= 90 && Longitude is >= -180 and <= 180 && !(Latitude == 0 && Longitude == 0);

    /// <summary>Great-circle distance in km (haversine).</summary>
    public double DistanceKmTo(GeoPoint other)
    {
        const double earthRadiusKm = 6371.0;
        static double Rad(double degrees) => degrees * Math.PI / 180;
        var dLat = Rad(other.Latitude - Latitude);
        var dLon = Rad(other.Longitude - Longitude);
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2)
                + Math.Cos(Rad(Latitude)) * Math.Cos(Rad(other.Latitude)) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return 2 * earthRadiusKm * Math.Asin(Math.Min(1, Math.Sqrt(a)));
    }

    public static GeoPoint? From(double? latitude, double? longitude) =>
        latitude is { } lat && longitude is { } lon && new GeoPoint(lat, lon) is { IsValid: true } point ? point : null;
}

/// <summary>An alert Tracking's zone / geofence engine raised (IoTAlert).</summary>
public sealed record GeofenceAlert(
    string AlertId,
    DateTime RaisedAt,
    string? AssetReference,
    string? AssetName,
    string EventType,
    string? GeofenceName,
    string? SiteName,
    string? Severity,
    string? Message);

/// <summary>Read-only port to Tracking &amp; IoT alerts.</summary>
public interface IGeofenceAlertFeed
{
    /// <summary>Alerts of the given types raised at or after <paramref name="sinceUtc"/>, oldest first.</summary>
    Task<IReadOnlyList<GeofenceAlert>> GetSinceAsync(DateTime sinceUtc, IReadOnlyCollection<string> eventTypes, CancellationToken cancellationToken = default);
}

/// <summary>Coordinates of sites and buildings from Master Data (for distance and ETA).</summary>
public interface ISiteCoordinates
{
    /// <summary>The building's coordinates, else its site's; null when neither has them.</summary>
    Task<GeoPoint?> GetAsync(string? siteId, string? buildingId, CancellationToken cancellationToken = default);
}
