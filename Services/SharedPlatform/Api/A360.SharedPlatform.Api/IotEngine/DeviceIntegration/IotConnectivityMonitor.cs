namespace A360.SharedPlatform.Api.IotEngine.DeviceIntegration;

public sealed record IotConnectivityScanResult(int WentOffline, int EventsRaised);

/// <summary>
/// Device connectivity: an active device that has sent nothing for its offline limit is marked Offline (unless a
/// message slipped in meanwhile) and the Offline rules watching it raise their events. Coming back online is handled by
/// the ingest pipeline.
/// </summary>
public sealed class IotConnectivityMonitor(IotDeviceRepository devices, IotEventService eventService, TimeProvider? clock = null)
{
    public const int BatchSize = 500;

    public async Task<IotConnectivityScanResult> ScanAsync(CancellationToken cancellationToken)
    {
        var now = (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;
        int offline = 0, raised = 0;
        foreach (var device in await devices.OverdueOnlineAsync(now, BatchSize, cancellationToken))
        {
            if (!await devices.MarkOfflineAsync(device.Id, device.OfflineDueAt, now, cancellationToken))
            {
                continue;
            }

            offline++;
            device.Connectivity = IotConnectivity.Offline;
            device.WentOfflineAt = now;
            raised += (await eventService.DeviceOfflineAsync(device, cancellationToken)).Count;
        }

        return new IotConnectivityScanResult(offline, raised);
    }
}

public sealed class IotMonitorWorker(IServiceScopeFactory scopes, IotEngineSettings settings, ILogger<IotMonitorWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!settings.MonitorEnabled)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                var result = await scope.ServiceProvider.GetRequiredService<IotConnectivityMonitor>().ScanAsync(stoppingToken);
                if (result.WentOffline > 0)
                {
                    logger.LogInformation("IoT monitor: {Offline} device(s) went offline, {Events} event(s) raised.", result.WentOffline, result.EventsRaised);
                }

                var escalated = await scope.ServiceProvider.GetRequiredService<IotEscalationService>().ScanAsync(stoppingToken);
                if (escalated > 0) logger.LogInformation("IoT monitor: {Count} event(s) escalated.", escalated);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(exception, "IoT monitor scan failed; retrying next run.");
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(Math.Max(10, settings.MonitorScanSeconds)), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }
}
