using A360.MovementCustody.Api.Reservations;
using A360.MovementCustody.Api.Workflow;
using A360.MovementCustody.Domain.Entities;
using A360.MovementCustody.Integration.Assets;
using A360.MovementCustody.Repository.Repositories;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Repository.Transactions;
using MongoDB.Driver;

namespace A360.MovementCustody.Api.Integration;

public sealed class AssetLifecycleSettings
{
    public const string SectionName = "AssetLifecycle";

    public bool WorkerEnabled { get; set; } = true;

    public int WorkerIntervalSeconds { get; set; } = 60;
}

/// <summary>What one enforcement run changed.</summary>
public sealed record LifecycleEnforcementResult(
    IReadOnlyList<string> CancelledReservations,
    IReadOnlyList<string> TrimmedReservations,
    IReadOnlyList<string> CancelledMovements,
    IReadOnlyList<string> TrimmedMovements,
    IReadOnlyList<string> NeedsAttention);

/// <summary>
/// When the Assets module marks an asset Retired, Disposed or Lost, its open bookings are cancelled: reservations not
/// yet in use and movements not yet dispatched. A booking for several assets loses only the affected assets and is
/// cancelled when none remain. Reservations in use and movements in transit cannot be undone automatically and are
/// reported for follow-up. The Assets module publishes no events, so open bookings are compared with current asset
/// state on every run; each booking is changed in its own transaction.
/// </summary>
public sealed class AssetLifecycleEnforcer(
    IMongoClient client,
    IAssetCatalog assets,
    IAssetReservationRepository reservations,
    IAssetMovementRepository movements,
    IEventLogger eventLogger,
    ILogger<AssetLifecycleEnforcer> logger)
{
    public const string Actor = "system (asset lifecycle)";

    private static readonly string[] CancellableReservations =
        [ReservationStatus.Draft, ReservationStatus.PendingApproval, ReservationStatus.Approved, ReservationStatus.Booked];

    private static readonly string[] CancellableMovements =
        [AssetMovementStatus.Draft, AssetMovementStatus.Requested, AssetMovementStatus.Approved];

    public async Task<LifecycleEnforcementResult> RunAsync(CancellationToken cancellationToken)
    {
        var openReservations = await reservations.GetByStatusesAsync([.. CancellableReservations, ReservationStatus.InUse], cancellationToken);
        var openMovements = await movements.GetByStatusesAsync([.. CancellableMovements, AssetMovementStatus.InTransit], cancellationToken);

        var assetIds = openReservations.SelectMany(reservation => reservation.Items.Select(item => item.AssetId))
            .Concat(openMovements.SelectMany(movement => movement.Assets.Select(asset => asset.AssetId)))
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var current = await assets.GetManyAsync(assetIds, cancellationToken);
        var ended = current.Values.Where(asset => !asset.IsTransactable)
            .SelectMany(asset => new[] { asset.Id, asset.Code, asset.AssetTag }
                .Where(key => key is not null)
                .Select(key => (Key: key!, Asset: asset)))
            .GroupBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First().Asset, StringComparer.OrdinalIgnoreCase);

        var result = new LifecycleEnforcementResult(new List<string>(), new List<string>(), new List<string>(), new List<string>(), new List<string>());
        if (ended.Count == 0)
        {
            return result;
        }

        foreach (var reservation in openReservations.Where(r => r.Items.Any(item => ended.ContainsKey(item.AssetId))))
        {
            await ReservationAsync(reservation, ended, result, cancellationToken);
        }

        foreach (var movement in openMovements.Where(m => m.Assets.Any(asset => ended.ContainsKey(asset.AssetId))))
        {
            await MovementAsync(movement, ended, result, cancellationToken);
        }

        return result;
    }

    private async Task ReservationAsync(
        AssetReservation reservation, IReadOnlyDictionary<string, AssetSnapshot> ended, LifecycleEnforcementResult result,
        CancellationToken cancellationToken)
    {
        var affected = reservation.Items.Where(item => ended.ContainsKey(item.AssetId)).ToList();
        var reason = Reason(affected.Select(item => ended[item.AssetId]));
        if (reservation.Status == ReservationStatus.InUse)
        {
            Attention(result, $"{reservation.ReservationNumber} is in use with {reason}");
            return;
        }

        var now = DateTime.UtcNow;
        var cancel = affected.Count == reservation.Items.Count;
        if (cancel)
        {
            ReservationWorkflow.SkipRemaining(reservation);
            reservation.Status = ReservationStatus.Cancelled;
            reservation.CancelledBy = Actor;
            reservation.CancelledAt = now;
            reservation.CancellationReason = $"Cancelled automatically: {reason}";
        }
        else
        {
            reservation.Items.RemoveAll(item => ended.ContainsKey(item.AssetId));
        }

        reservation.Changes.Add(new ReservationChange
        {
            ChangedBy = Actor,
            ChangedAt = now,
            Summary = cancel ? "Cancelled" : $"Removed {string.Join(", ", affected.Select(item => item.AssetCode ?? item.AssetId))}",
            Reason = reason
        });
        reservation.UpdatedBy = Actor;
        reservation.UpdatedAt = now;

        var saved = await InTransactionAsync(() => reservations.SaveAsync(reservation, cancellationToken), cancellationToken);
        if (!saved)
        {
            // Changed by someone else since it was read: the next run sees the new revision and tries again.
            logger.LogInformation("Reservation {Number} changed while its assets were being retired; retrying next run.", reservation.ReservationNumber);
            return;
        }

        ((List<string>)(cancel ? result.CancelledReservations : result.TrimmedReservations)).Add(reservation.ReservationNumber);
        await LogAsync("Reservation", reservation.Id, $"{reservation.ReservationNumber}: {(cancel ? "Cancelled" : "Assets removed")} ({reason})", cancellationToken);
    }

    private async Task MovementAsync(
        AssetMovement movement, IReadOnlyDictionary<string, AssetSnapshot> ended, LifecycleEnforcementResult result,
        CancellationToken cancellationToken)
    {
        var affected = movement.Assets.Where(asset => ended.ContainsKey(asset.AssetId)).ToList();
        var reason = Reason(affected.Select(asset => ended[asset.AssetId]));
        if (movement.Status == AssetMovementStatus.InTransit)
        {
            Attention(result, $"{movement.MovementNumber} is in transit with {reason}");
            return;
        }

        var cancel = affected.Count == movement.Assets.Count;
        if (cancel)
        {
            movement.Status = AssetMovementStatus.Cancelled;
            movement.CancellationReason = $"Cancelled automatically: {reason}";
            MovementWorkflow.SkipRemaining(movement);
        }
        else
        {
            movement.Assets.RemoveAll(asset => ended.ContainsKey(asset.AssetId));
            movement.Remarks = string.Join(" ", new[] { movement.Remarks, $"[{DateTime.UtcNow:yyyy-MM-dd}] Removed: {reason}." }
                .Where(text => !string.IsNullOrWhiteSpace(text)));
        }

        movement.UpdatedBy = Actor;
        movement.UpdatedAt = DateTime.UtcNow;

        if (!await InTransactionAsync(() => movements.UpdateAsync(movement.Id, movement, cancellationToken), cancellationToken))
        {
            return;
        }

        ((List<string>)(cancel ? result.CancelledMovements : result.TrimmedMovements)).Add(movement.MovementNumber);
        await LogAsync("AssetMovement", movement.Id, $"{movement.MovementNumber}: {(cancel ? "Cancelled" : "Assets removed")} ({reason})", cancellationToken);
    }

    private async Task<bool> InTransactionAsync(Func<Task<bool>> write, CancellationToken cancellationToken)
    {
        using var session = await client.StartSessionAsync(cancellationToken: cancellationToken);
        try
        {
            return await session.WithTransactionAsync(async (transaction, _) =>
            {
                using var scope = MongoAmbientSession.Enter(transaction);
                return await write();
            }, cancellationToken: cancellationToken);
        }
        catch (MongoException exception) when (exception.Message.Contains("replica set member", StringComparison.OrdinalIgnoreCase))
        {
            return await write();
        }
    }

    private void Attention(LifecycleEnforcementResult result, string message)
    {
        ((List<string>)result.NeedsAttention).Add(message);
        logger.LogWarning("Asset lifecycle: {Message}; it needs to be closed by hand.", message);
    }

    private Task LogAsync(string entityType, string id, string name, CancellationToken cancellationToken) =>
        eventLogger.LogAsync(entityType, id, name, EventAction.Updated, new EventActor(null, Actor), cancellationToken);

    private static string Reason(IEnumerable<AssetSnapshot> assets) =>
        string.Join(", ", assets.DistinctBy(asset => asset.Id).Select(asset => $"asset {asset.Code} is {asset.Lifecycle}"));
}

/// <summary>Runs <see cref="AssetLifecycleEnforcer"/> every AssetLifecycle:WorkerIntervalSeconds.</summary>
public sealed class AssetLifecycleWorker(
    IServiceScopeFactory scopeFactory,
    AssetLifecycleSettings settings,
    ILogger<AssetLifecycleWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!settings.WorkerEnabled)
        {
            return;
        }

        var interval = TimeSpan.FromSeconds(Math.Max(10, settings.WorkerIntervalSeconds));
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopeFactory.CreateScope();
                await scope.ServiceProvider.GetRequiredService<AssetLifecycleEnforcer>().RunAsync(stoppingToken);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(exception, "Asset lifecycle check failed; retrying in {Interval}.", interval);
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
