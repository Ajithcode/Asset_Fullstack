namespace A360.Dashboard.Repository.IotTracking;

/// <summary>
/// Read-only access to the records behind the IoT &amp; Tracking Overview dashboard: the client's records and those shared by
/// every client (no client_id); a null client reads everything. Deleted records are left out.
/// </summary>
public interface IIotTrackingRepository
{
    /// <summary>Tags linked to an asset, without the deactivated ones.</summary>
    Task<IReadOnlyList<IotTag>> GetLinkedTagsAsync(string? clientId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<IotDevice>> GetDevicesAsync(string? clientId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<IotFirmware>> GetLatestFirmwareAsync(string? clientId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<IotSensor>> GetSensorsAsync(string? clientId, CancellationToken cancellationToken = default);

    /// <summary>Alerts raised in [from, to), newest first.</summary>
    Task<IReadOnlyList<IotAlertRecord>> GetAlertsAsync(string? clientId, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default);

    /// <summary>The network readings of these tags and devices per UTC day. Network readings carry no client, so only the given ids are read.</summary>
    Task<IReadOnlyList<IotHeardDay>> GetHeardAsync(IReadOnlyCollection<string> ids, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<IotTelemetryDay>> GetTelemetryAsync(string? clientId, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<IotLocationDay>> GetLocationEventsAsync(string? clientId, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<IotUtilization>> GetUtilizationAsync(string? clientId, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default);
}
