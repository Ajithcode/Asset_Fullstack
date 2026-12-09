using A360.MovementCustody.Api.Integration;
using A360.MovementCustody.Domain.Entities;
using A360.MovementCustody.Integration.Tracking;
using A360.MovementCustody.Repository.Repositories;

namespace A360.MovementCustody.Api.Location;

/// <summary>Current Location settings (section CurrentLocation).</summary>
public sealed class CurrentLocationSettings
{
    public const string SectionName = "CurrentLocation";

    /// <summary>Runs the worker that keeps asset_current_locations up to date from tag readings.</summary>
    public bool WorkerEnabled { get; set; } = true;

    public int WorkerIntervalSeconds { get; set; } = 30;

    /// <summary>On the first run, readings this far back are read so assets heard recently get a location.</summary>
    public int BootstrapDays { get; set; } = 30;

    /// <summary>Readings are read in windows of at most this many hours, so catching up never runs one huge query.</summary>
    public int MaxWindowHours { get; set; } = 6;

    /// <summary>A location older than this is "Last Seen &gt; N h" instead of Located.</summary>
    public int FreshnessHours { get; set; } = 24;

    /// <summary>Freshness per asset type, e.g. { "Vehicle": 1, "Laptop": 168 }; FreshnessHours for other types.</summary>
    public Dictionary<string, int> FreshnessHoursByAssetType { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>An asset whose place changed within this many minutes is In Movement.</summary>
    public int MovingWithinMinutes { get; set; } = 5;

    public TimeSpan FreshnessFor(string? assetType) =>
        TimeSpan.FromHours(assetType is not null && FreshnessHoursByAssetType.TryGetValue(assetType, out var hours) && hours > 0
            ? hours
            : Math.Max(1, FreshnessHours));
}

/// <summary>
/// Applies new tag readings to asset_current_locations: for each asset heard since the last run, its newest reading
/// becomes its tracked (observed) location. A place change keeps the previous place, so the screen can tell In
/// Movement. A reading is applied only when newer than the stored one (duplicates and late readings change nothing),
/// and only the tracked fields are written: never what a person verified, custody, assignments or movements.
/// A read at an exit gate is checked by <see cref="TrackingMonitor"/>.
/// </summary>
public sealed class CurrentLocationUpdater(
    ITrackedLocationReader trackingReader,
    IRegisteredAssetReader assetReader,
    IAssetCurrentLocationRepository repository,
    CurrentLocationSettings settings,
    ILogger<CurrentLocationUpdater> logger,
    TrackingMonitor? monitor = null)
{
    // Readings written a little late are still picked up by the next run.
    private static readonly TimeSpan Overlap = TimeSpan.FromMinutes(2);

    /// <summary>Applies everything read since the last run, window by window. Returns the number of assets updated.</summary>
    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var processed = await repository.GetProcessedUntilAsync(cancellationToken);
        var from = (processed ?? now.AddDays(-Math.Max(1, settings.BootstrapDays))) - Overlap;
        var window = TimeSpan.FromHours(Math.Max(1, settings.MaxWindowHours));
        var updated = 0;

        while (from < now && !cancellationToken.IsCancellationRequested)
        {
            var end = from + window < now ? from + window : now;
            updated += await ApplyAsync(from, end, cancellationToken);
            await repository.SetProcessedUntilAsync(end, cancellationToken);
            from = end;
        }

        return updated;
    }

    /// <summary>The tracked fields after <paramref name="reading"/>, from what is stored now (<paramref name="current"/>).</summary>
    public static AssetCurrentLocation Observe(
        AssetCurrentLocation current, string assetId, string tagId, string? technology, LatestTagReading reading, GatewayPlot? plot)
    {
        var place = TrackedLocationReader.PlaceKey(plot, reading.GatewayId);
        var moved = current.PlaceKey != place;
        var observed = new AssetCurrentLocation
        {
            AssetId = assetId,
            TagId = tagId,
            Technology = technology,
            GatewayId = reading.GatewayId,
            GatewayName = plot?.GatewayName ?? (reading.Source == "RFID Read" ? reading.GatewayId : null),
            FloorPlanId = plot?.FloorPlanId,
            FloorName = plot?.FloorName,
            ZoneId = plot?.ZoneId,
            ZoneName = plot?.ZoneName,
            LocationPath = plot?.LocationPath ?? plot?.ZoneName ?? reading.LocationName ?? plot?.GatewayName ?? reading.GatewayId,
            X = plot?.X,
            Y = plot?.Y,
            Rssi = reading.Rssi,
            Battery = reading.Battery ?? current.Battery,
            DeviceStatus = reading.Status,
            Source = reading.Source,
            PlaceKey = place,
            PlaceSince = moved ? reading.Timestamp : current.PlaceSince,
            PreviousLocationPath = moved && current.PlaceKey is not null ? current.LocationPath : current.PreviousLocationPath,
            PreviousLeftAt = moved && current.PlaceKey is not null ? current.LastSeenAt : current.PreviousLeftAt,
            FirstSeenAt = current.FirstSeenAt ?? reading.Timestamp,
            LastSeenAt = reading.Timestamp,
            // GPS: keep the last fix; speed from the previous fix when the new reading has one.
            Latitude = current.Latitude,
            Longitude = current.Longitude,
            FixAt = current.FixAt,
            SpeedKmh = current.SpeedKmh
        };

        if (GeoPoint.From(reading.Latitude, reading.Longitude) is { } fix)
        {
            if (GeoPoint.From(current.Latitude, current.Longitude) is { } previous && current.FixAt is { } previousAt
                && reading.Timestamp > previousAt && reading.Timestamp - previousAt <= TimeSpan.FromHours(1))
            {
                observed.SpeedKmh = Math.Round(previous.DistanceKmTo(fix) / (reading.Timestamp - previousAt).TotalHours, 1);
            }

            observed.Latitude = fix.Latitude;
            observed.Longitude = fix.Longitude;
            observed.FixAt = reading.Timestamp;
        }

        return observed;
    }

    public async Task<int> ApplyAsync(DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken)
    {
        var readings = await trackingReader.GetLatestPerTagAsync(fromUtc, toUtc, cancellationToken);
        if (readings.Count == 0)
        {
            return 0;
        }

        // Tag → asset reference: Tag Management mappings, else the asset's own tag.
        var mappings = await trackingReader.GetTagMappingsAsync(cancellationToken);
        var byKey = new Dictionary<string, TagMapping>(StringComparer.OrdinalIgnoreCase);
        foreach (var mapping in mappings)
        {
            foreach (var key in mapping.Keys)
            {
                byKey.TryAdd(key, mapping);
            }
        }

        var unmapped = readings.Select(reading => reading.TagKey).Where(key => !byKey.ContainsKey(key)).Distinct().ToList();
        var ownTags = await assetReader.ResolveAsync(unmapped, cancellationToken);

        var heard = new List<(string Reference, string TagId, string? Technology, LatestTagReading Reading)>();
        foreach (var reading in readings)
        {
            if (byKey.TryGetValue(reading.TagKey, out var mapping))
            {
                heard.Add((mapping.AssetReference, mapping.TagId, mapping.Technology, reading));
            }
            else if (ownTags.TryGetValue(reading.TagKey, out var asset))
            {
                heard.Add((asset.Id, asset.AssetTag ?? reading.TagKey, null, reading));
            }
        }

        if (heard.Count == 0)
        {
            return 0;
        }

        var assets = await assetReader.ResolveAsync(heard.Select(item => item.Reference).Distinct().ToList(), cancellationToken);
        var newest = heard
            .Where(item => assets.ContainsKey(item.Reference))
            .GroupBy(item => assets[item.Reference].Id)
            .Select(group => (Asset: assets[group.First().Reference], Item: group.MaxBy(item => item.Reading.Timestamp)))
            .ToList();

        var plots = await trackingReader.GetGatewayPlotsAsync(
            newest.Select(item => item.Item.Reading.GatewayId).Distinct().ToList(), cancellationToken);
        var existing = (await repository.GetManyAsync(newest.Select(item => item.Asset.Id), cancellationToken))
            .ToDictionary(item => item.AssetId);

        var updated = 0;
        foreach (var (asset, item) in newest)
        {
            var reading = item.Reading;
            var location = existing.GetValueOrDefault(asset.Id) ?? new AssetCurrentLocation { AssetId = asset.Id };
            if (location.LastSeenAt >= reading.Timestamp)
            {
                continue;
            }

            var plot = plots.GetValueOrDefault(reading.GatewayId);
            var observed = Observe(location, asset.Id, item.TagId, item.Technology, reading, plot);
            observed.ClientId = asset.ClientId;

            if (!await repository.TryApplyObservationAsync(observed, cancellationToken))
            {
                continue; // a newer reading was stored meanwhile
            }

            updated++;
        }

        // Every read at an exit gate counts, even when a later reading elsewhere became the asset's location.
        if (monitor is not null)
        {
            foreach (var (reference, _, _, reading) in heard.Where(item => monitor.IsExitGate(item.Reading.GatewayId)))
            {
                if (assets.TryGetValue(reference, out var asset))
                {
                    await monitor.CheckGatePassageAsync(asset.Id, asset.Code, asset.AssetName, asset.ClientId,
                        reading.GatewayId, reading.Timestamp, reading.LocationName, cancellationToken);
                }
            }
        }

        if (updated > 0)
        {
            logger.LogDebug("Current location: {Count} assets updated from readings {From:o} - {To:o}", updated, fromUtc, toUtc);
        }

        return updated;
    }
}

/// <summary>Runs <see cref="CurrentLocationUpdater"/> every WorkerIntervalSeconds while the service is up.</summary>
public sealed class CurrentLocationWorker(
    IServiceScopeFactory scopeFactory,
    CurrentLocationSettings settings,
    ILogger<CurrentLocationWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!settings.WorkerEnabled)
        {
            logger.LogInformation("Current location worker is disabled (CurrentLocation:WorkerEnabled).");
            return;
        }

        var interval = TimeSpan.FromSeconds(Math.Max(5, settings.WorkerIntervalSeconds));
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopeFactory.CreateScope();
                await scope.ServiceProvider.GetRequiredService<CurrentLocationUpdater>().RunAsync(stoppingToken);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(exception, "Current location update failed; retrying in {Interval}.", interval);
            }

            try
            {
                await Task.Delay(interval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }
}
