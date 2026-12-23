using MongoDB.Driver;

namespace A360.SharedPlatform.Api.IotEngine.DataProcessing;

public sealed record IotKeeperResult(int HoursRolledUp, long ReadingsDeleted, long RollupsDeleted, long EventsArchived, long EventsDeleted);

/// <summary>
/// Data Storage: brings the hourly and daily roll-ups up to date with readings that arrived since the last run, deletes what
/// is past each client's retention, and moves resolved events to the archive. Running it twice changes nothing more.
/// </summary>
public sealed class IotDataKeeper(
    IotClientSettingsRepository clients, IotReadingRepository readings, IotRollupRepository rollups, IotEventRepository events, IotEngineSettings service, TimeProvider? clock = null)
{
    public async Task<IotKeeperResult> RunAsync(CancellationToken cancellationToken)
    {
        var now = (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;
        var all = await clients.AllAsync(cancellationToken);

        // Roll-ups first, so nothing is deleted before it was counted. An hour whose first readings may already be gone keeps its figures.
        var without = all.Where(c => !c.Processing.Aggregate).Select(c => c.ClientId).ToList();
        var last = await rollups.LastRunAsync(cancellationToken);
        var shortest = all.Select(c => c.Processing.HotDays ?? service.ReadingRetentionDays).Append(service.ReadingRetentionDays).Min();
        var oldest = last is null ? DateTime.MinValue : now.AddDays(-shortest).AddHours(1);
        var hours = (await rollups.HoursTouchedAsync(last?.AddMinutes(-2) ?? now.AddDays(-service.ReadingRetentionDays), now.AddMinutes(1), cancellationToken)).Where(h => h >= oldest).ToList();
        foreach (var hour in hours) await rollups.RollUpHourAsync(hour, without, cancellationToken);
        foreach (var day in hours.Select(h => h.Date).Distinct()) await rollups.RollUpDayAsync(DateTime.SpecifyKind(day, DateTimeKind.Utc), without, cancellationToken);
        await rollups.SetLastRunAsync(now, cancellationToken);

        long gone = 0, rolled = 0, archived = 0, deleted = 0;
        foreach (var client in all)
        {
            var p = client.Processing;
            if (p.HotDays is { } hot && hot < service.ReadingRetentionDays) gone += await readings.DeleteBeforeAsync(client.ClientId, now.AddDays(-hot), cancellationToken);
            rolled += await rollups.DeleteBeforeAsync(IotRollupRepository.Hours, client.ClientId, now.AddDays(-p.WarmDays), cancellationToken);
            rolled += await rollups.DeleteBeforeAsync(IotRollupRepository.Days, client.ClientId, now.AddDays(-p.ColdDays), cancellationToken);
            archived += await events.ArchiveResolvedAsync(IotEventRepository.Of(client.ClientId), now.AddDays(-client.Events.OnlineDays), now, cancellationToken);
            deleted += await events.DeleteArchivedAsync(client.ClientId, now.AddDays(-client.Events.ArchiveDays), cancellationToken);
        }

        return new IotKeeperResult(hours.Count, gone, rolled, archived, deleted);
    }
}

public sealed class IotKeeperWorker(IServiceScopeFactory scopes, IotEngineSettings settings, ILogger<IotKeeperWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!settings.MonitorEnabled) return;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                var result = await scope.ServiceProvider.GetRequiredService<IotDataKeeper>().RunAsync(stoppingToken);
                if (result.ReadingsDeleted + result.EventsArchived + result.EventsDeleted > 0) logger.LogInformation("IoT data kept up to date: {Result}", result);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(exception, "IoT roll-ups and retention failed; retrying next run.");
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(Math.Max(10, settings.KeeperScanSeconds)), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }
}
