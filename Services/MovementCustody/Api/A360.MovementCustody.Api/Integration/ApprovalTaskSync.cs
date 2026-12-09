using System.Net.Http.Json;
using A360.Domain.Entities;
using A360.Domain.Workflows;
using A360.MovementCustody.Domain.Entities;
using A360.MovementCustody.Repository.Repositories;
using A360.Repository.Outbox;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.MovementCustody.Api.Integration;

public sealed class ApprovalTaskSyncSettings
{
    public const string SectionName = "ApprovalTasks";

    public bool WorkerEnabled { get; set; } = true;
    public int WorkerIntervalSeconds { get; set; } = 15;

    /// <summary>On first start, requests changed within this many days are sent.</summary>
    public int BootstrapDays { get; set; } = 7;

    /// <summary>Role whose members approve ownership changes (they have a single level).</summary>
    public string? OwnershipChangeApproverRole { get; set; } = "Asset Manager";

    /// <summary>When on, a level that names a role can only be decided by a holder of that role (administrators always can).</summary>
    public bool EnforceApproverRoles { get; set; } = true;
}

/// <summary>
/// Keeps the Workflows service's task list in step with Movement &amp; Custody approvals: every movement, reservation and
/// ownership change that changed since the last run is queued in the outbox as its full approval state, then sent by
/// <see cref="ApprovalSyncHandler"/>. Polling the records (instead of hooking every status change) also covers changes
/// made by background jobs, and a missed run is caught up by the next.
/// </summary>
public sealed class ApprovalTaskSync(IMongoDatabase database, IOutbox outbox, ApprovalTaskSyncSettings settings, TimeProvider? clock = null)
{
    public const string MessageType = "workflows.approval-sync";
    public const string StateCollection = "movement_custody_worker_state";
    private const string StateId = "approval-task-sync";
    private static readonly TimeSpan Overlap = TimeSpan.FromMinutes(2);

    public async Task<int> RunOnceAsync(CancellationToken cancellationToken)
    {
        var now = (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;
        var state = database.GetCollection<BsonDocument>(StateCollection);
        var stored = await state.Find(Builders<BsonDocument>.Filter.Eq("_id", StateId)).FirstOrDefaultAsync(cancellationToken);
        var since = stored is not null && stored.TryGetValue("since", out var value) && value.IsValidDateTime
            ? value.ToUniversalTime() - Overlap
            : now.AddDays(-Math.Max(0, settings.BootstrapDays));

        var queued = 0;
        foreach (var movement in await ChangedAsync<AssetMovement>(AssetMovementRepository.CollectionName, since, cancellationToken))
        {
            queued += await QueueAsync(Of(movement), cancellationToken);
        }

        foreach (var reservation in await ChangedAsync<AssetReservation>(AssetReservationRepository.CollectionName, since, cancellationToken))
        {
            queued += await QueueAsync(Of(reservation), cancellationToken);
        }

        foreach (var change in await ChangedAsync<OwnershipChangeRequest>(OwnershipChangeRequestRepository.CollectionName, since, cancellationToken))
        {
            queued += await QueueAsync(Of(change, settings.OwnershipChangeApproverRole), cancellationToken);
        }

        await state.UpdateOneAsync(Builders<BsonDocument>.Filter.Eq("_id", StateId),
            Builders<BsonDocument>.Update.Set("since", now), new UpdateOptions { IsUpsert = true }, cancellationToken);
        return queued;
    }

    private async Task<int> QueueAsync(ApprovalSyncRequest? sync, CancellationToken cancellationToken)
    {
        if (sync is null)
        {
            return 0;
        }

        // Same state → same key → queued once.
        await outbox.EnqueueAsync(MessageType, $"approval-sync:{sync.SourceType}:{sync.SourceId}:{sync.Version}", sync, cancellationToken);
        return 1;
    }

    private Task<List<T>> ChangedAsync<T>(string collection, DateTime since, CancellationToken cancellationToken) where T : BaseEntity
    {
        var filter = Builders<T>.Filter;
        return database.GetCollection<T>(collection)
            .Find(filter.Gte(entity => entity.UpdatedAt, since) | filter.Gte(entity => entity.CreatedAt, since))
            .ToListAsync(cancellationToken);
    }

    private static long VersionOf(BaseEntity entity) => (entity.UpdatedAt ?? entity.CreatedAt ?? DateTime.UnixEpoch).Ticks;

    /// <summary>A draft is nobody's task yet; requests without levels have nothing to send.</summary>
    public static ApprovalSyncRequest? Of(AssetMovement movement) =>
        movement.Status == AssetMovementStatus.Draft || movement.ApprovalSteps.Count == 0
            ? null
            : new ApprovalSyncRequest(
                MovementCustodyIntegration.Module, "Asset Movement", movement.Id, movement.MovementNumber,
                movement.Title ?? movement.MovementType, movement.Status, movement.Status == AssetMovementStatus.Requested,
                movement.RequestedByName ?? movement.RequestedBy, movement.Priority, movement.RequiredBy,
                $"/api/asset-movements/{movement.Id}", VersionOf(movement), movement.ClientId, movement.TenantId,
                Steps(movement.ApprovalSteps));

    public static ApprovalSyncRequest? Of(AssetReservation reservation) =>
        reservation.ApprovalSteps.Count == 0 || string.IsNullOrEmpty(reservation.ReservationNumber)
            ? null
            : new ApprovalSyncRequest(
                MovementCustodyIntegration.Module, "Reservation", reservation.Id, reservation.ReservationNumber,
                reservation.Purpose, reservation.Status, reservation.Status == ReservationStatus.PendingApproval,
                reservation.RequestedBy, null, reservation.StartAt,
                $"/api/reservations/{reservation.Id}", VersionOf(reservation), reservation.ClientId, reservation.TenantId,
                Steps(reservation.ApprovalSteps));

    public static ApprovalSyncRequest Of(OwnershipChangeRequest change, string? approverRole)
    {
        var status = change.Status switch
        {
            OwnershipChangeStatus.Approved => ApprovalTaskStatus.Approved,
            OwnershipChangeStatus.Rejected => ApprovalTaskStatus.Rejected,
            OwnershipChangeStatus.PendingApproval => ApprovalTaskStatus.Pending,
            _ => ApprovalTaskStatus.Skipped
        };

        return new ApprovalSyncRequest(
            MovementCustodyIntegration.Module, "Ownership Change", change.Id, change.RequestNumber,
            $"{change.AssetTag ?? change.AssetId}: {change.FromOwner} → {change.ToOwner}", change.Status,
            change.Status == OwnershipChangeStatus.PendingApproval, change.RequestedBy, null, change.EffectiveDate,
            $"/api/ownership-changes/{change.Id}", VersionOf(change), change.ClientId, change.TenantId,
            [new ApprovalSyncStep(1, approverRole, null, null, status, change.DecidedBy, change.DecidedAt, change.DecisionRemarks)]);
    }

    private static List<ApprovalSyncStep> Steps(IEnumerable<MovementApprovalStep> steps) =>
        steps.Select(step => new ApprovalSyncStep(step.Level, step.Role, step.UserName, step.Name, step.Status, step.ActedBy, step.ActedAt, step.Remarks))
            .ToList();
}

/// <summary>Sends one queued approval state to Workflows (PUT /api/workflow-approval-tasks/by-source) with the service token.</summary>
public sealed class ApprovalSyncHandler(IHttpClientFactory httpClientFactory) : IOutboxHandler
{
    public const string ClientName = "Workflows";

    public string Type => ApprovalTaskSync.MessageType;

    public async Task HandleAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        var client = httpClientFactory.CreateClient(ClientName);
        using var request = new HttpRequestMessage(HttpMethod.Put, "api/workflow-approval-tasks/by-source")
        {
            Content = JsonContent.Create(message.PayloadAs<ApprovalSyncRequest>())
        };
        request.Headers.Add("Idempotency-Key", message.Id);

        using var response = await client.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"Workflows answered {(int)response.StatusCode} {response.ReasonPhrase}");
        }
    }
}

public sealed class ApprovalTaskSyncWorker(IServiceScopeFactory scopes, ApprovalTaskSyncSettings settings, ILogger<ApprovalTaskSyncWorker> logger)
    : BackgroundService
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
                await scope.ServiceProvider.GetRequiredService<ApprovalTaskSync>().RunOnceAsync(stoppingToken);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(exception, "Approval task sync failed; retrying next run.");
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
