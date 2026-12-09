using A360.Domain.Entities;
using A360.MovementCustody.Domain.Entities;
using A360.MovementCustody.Integration;
using A360.MovementCustody.Integration.Assets;
using A360.MovementCustody.Integration.Tracking;
using A360.MovementCustody.Repository.Repositories;
using A360.Repository.Activity;
using A360.Repository.Sequences;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.MovementCustody.Api.Integration;

/// <summary>
/// Turns Tracking &amp; IoT signals into Movement &amp; Custody exceptions: an asset read at an exit gate with no approved
/// movement or check-out, and geofence / location-lost alerts. Signals only raise exceptions: they never change
/// assignments, custody, movements or expected locations.
/// </summary>
public sealed class TrackingMonitor(
    IMongoDatabase database,
    IMovementCustodyExceptionRepository exceptions,
    IAssetMovementRepository movements,
    IAssetCheckOutRepository checkOuts,
    IGeofenceAlertFeed alerts,
    IAssetCatalog assets,
    INumberingService numbering,
    IEventLogger eventLogger,
    TrackingSettings settings,
    TimeProvider? clock = null,
    NotificationPublisher? notifications = null)
{
    public const string Actor = "system (Tracking & IoT)";
    private const string EntityName = "MovementCustodyException";
    private const string AlertsStateId = "tracking-geofence-alerts";
    private static readonly TimeSpan Overlap = TimeSpan.FromMinutes(2);

    public bool IsExitGate(string? gatewayOrReader) => settings.IsExitGate(gatewayOrReader);

    /// <summary>The approved / in-transit movement or open check-out that lets the asset leave; null when none.</summary>
    public async Task<string?> ExitAuthorizationAsync(string assetId, CancellationToken cancellationToken)
    {
        var moving = (await movements.GetOpenForAssetsAsync(new HashSet<string> { assetId }, null, cancellationToken))
            .FirstOrDefault(movement => movement.Status is AssetMovementStatus.Approved or AssetMovementStatus.InTransit);
        if (moving is not null)
        {
            return moving.MovementNumber;
        }

        return (await checkOuts.GetOpenForAssetAsync(assetId, cancellationToken))?.TransactionNumber;
    }

    /// <summary>An asset was read at <paramref name="gate"/>: raises Unauthorized Exit unless it may leave.</summary>
    public async Task<bool> CheckGatePassageAsync(
        string assetId, string? assetCode, string? assetName, string? clientId, string gate, DateTime readAt, string? location,
        CancellationToken cancellationToken)
    {
        if (!settings.IsExitGate(gate) || await ExitAuthorizationAsync(assetId, cancellationToken) is not null)
        {
            return false;
        }

        return await RaiseAsync(new MovementCustodyException
        {
            ExceptionType = MovementCustodyExceptionType.UnauthorizedExit,
            Severity = MovementCustodyExceptionSeverity.High,
            AssetId = assetId,
            AssetCode = assetCode,
            AssetName = assetName,
            Title = $"{assetCode ?? assetId} passed exit gate {gate} without an approved movement or check-out",
            SourceModule = SourceModules.Tracking,
            SourceReference = gate,
            Location = location ?? gate,
            DetectedAt = readAt,
            LastDetectedAt = readAt,
            DedupeKey = $"exit:{assetId}:{TrackingSettings.Normalize(gate).ToLowerInvariant()}",
            ClientId = clientId
        }, cancellationToken);
    }

    /// <summary>Reads Tracking's geofence and location-lost alerts raised since the last run.</summary>
    public async Task<int> SyncGeofenceAlertsAsync(CancellationToken cancellationToken)
    {
        var now = (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;
        var state = database.GetCollection<BsonDocument>(ApprovalTaskSync.StateCollection);
        var stored = await state.Find(Builders<BsonDocument>.Filter.Eq("_id", AlertsStateId)).FirstOrDefaultAsync(cancellationToken);
        var since = stored is not null && stored.TryGetValue("since", out var value) && value.IsValidDateTime
            ? value.ToUniversalTime() - Overlap
            : now.AddHours(-Math.Max(0, settings.BootstrapHours));

        var raised = 0;
        var batch = await alerts.GetSinceAsync(since, settings.GeofenceAlertTypes, cancellationToken);
        var found = await assets.GetManyAsync(
            batch.Select(alert => alert.AssetReference).OfType<string>().Distinct().ToList(), cancellationToken);

        foreach (var alert in batch)
        {
            var key = $"iot-alert:{alert.AlertId}";
            if (alert.AssetReference is null || !found.TryGetValue(alert.AssetReference, out var asset)
                || await exceptions.ExistsAsync(key, cancellationToken))
            {
                continue;
            }

            var lost = alert.EventType.Equals("Location Lost", StringComparison.OrdinalIgnoreCase);
            var exit = alert.EventType.Equals("Geofence Exit", StringComparison.OrdinalIgnoreCase);
            if (exit && await ExitAuthorizationAsync(asset.Id, cancellationToken) is not null)
            {
                continue; // leaving the zone is what an approved movement or check-out does
            }

            if (await RaiseAsync(new MovementCustodyException
                {
                    ExceptionType = lost ? MovementCustodyExceptionType.LocationLost : MovementCustodyExceptionType.GeofenceBreach,
                    Severity = SeverityOf(alert.Severity),
                    AssetId = asset.Id,
                    AssetCode = asset.Code,
                    AssetName = asset.Name ?? alert.AssetName,
                    Title = $"{alert.EventType}: {asset.DisplayName}{(alert.GeofenceName is null ? "" : $" ({alert.GeofenceName})")}",
                    Details = alert.Message,
                    SourceModule = SourceModules.Tracking,
                    SourceReference = alert.AlertId,
                    Location = alert.GeofenceName ?? alert.SiteName,
                    DetectedAt = alert.RaisedAt,
                    LastDetectedAt = alert.RaisedAt,
                    DedupeKey = key,
                    ClientId = asset.ClientId
                }, cancellationToken))
            {
                raised++;
            }
        }

        await state.UpdateOneAsync(Builders<BsonDocument>.Filter.Eq("_id", AlertsStateId),
            Builders<BsonDocument>.Update.Set("since", now), new UpdateOptions { IsUpsert = true }, cancellationToken);
        return raised;
    }

    private async Task<bool> RaiseAsync(MovementCustodyException exception, CancellationToken cancellationToken)
    {
        exception.CreatedBy = Actor;
        var id = await exceptions.RaiseAsync(exception,
            token => numbering.NextAsync(MovementCustodyIntegration.Module, "Exception",
                new NumberingDefault("movement_custody_exception_number", next => $"EXC-{next:D6}"), exception.ClientId, token),
            cancellationToken);
        if (id is null)
        {
            return false;
        }

        await eventLogger.LogWithReasonAsync(EntityName, id, exception.Title, EventAction.Created, exception.ExceptionType,
            exception.Details, new EventActor(null, Actor, exception.ClientId), cancellationToken);
        if (notifications is not null)
        {
            await notifications.ExceptionRaisedAsync(id, exception, cancellationToken);
        }

        return true;
    }

    private static string SeverityOf(string? severity) => severity?.Trim().ToLowerInvariant() switch
    {
        "critical" => MovementCustodyExceptionSeverity.Critical,
        "high" => MovementCustodyExceptionSeverity.High,
        "low" or "info" => MovementCustodyExceptionSeverity.Low,
        _ => MovementCustodyExceptionSeverity.Medium
    };
}

public sealed class TrackingMonitorWorker(IServiceScopeFactory scopes, TrackingSettings settings, ILogger<TrackingMonitorWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!settings.WorkerEnabled)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<TrackingMonitor>().SyncGeofenceAlertsAsync(stoppingToken);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(exception, "Reading Tracking alerts failed; retrying next run.");
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(Math.Max(5, settings.WorkerIntervalSeconds)), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }
}
