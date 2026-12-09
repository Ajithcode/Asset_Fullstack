using A360.Domain.Entities;
using A360.MovementCustody.Domain.Entities;
using A360.MovementCustody.Integration;
using A360.MovementCustody.Integration.Assets;
using A360.MovementCustody.Integration.Audit;
using A360.MovementCustody.Repository.Repositories;
using A360.Repository.Activity;
using A360.Repository.Sequences;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.MovementCustody.Api.Integration;

public sealed record AuditSyncResult(int Verified, int MissingRaised, int MissingResolved);

/// <summary>
/// Applies Audit &amp; Compliance results: Found / Misplaced / Damaged set the asset's verified location (never over a
/// newer verification) and resolve its open Missing Asset exception; Missing opens one. Results are read since the
/// last run and each is applied once (a processed marker per result version), so a rerun changes nothing.
/// </summary>
public sealed class AuditMonitor(
    IMongoDatabase database,
    IAuditResultFeed feed,
    IAssetCatalog assets,
    IAssetCurrentLocationRepository locations,
    IMovementCustodyExceptionRepository exceptions,
    INumberingService numbering,
    IEventLogger eventLogger,
    AuditIntegrationSettings settings,
    TimeProvider? clock = null,
    NotificationPublisher? notifications = null)
{
    public const string Actor = "system (Audit & Compliance)";
    public const string ProcessedCollection = "movement_custody_audit_processed";
    private const string StateId = "audit-results";
    private const string EntityName = "MovementCustodyException";
    private const int BatchSize = 200;
    private static readonly TimeSpan Overlap = TimeSpan.FromMinutes(2);

    private static readonly string[] Severities =
    [
        MovementCustodyExceptionSeverity.Low, MovementCustodyExceptionSeverity.Medium,
        MovementCustodyExceptionSeverity.High, MovementCustodyExceptionSeverity.Critical
    ];

    public static string MissingKey(string assetId) => $"audit-missing:{assetId}";

    public async Task<AuditSyncResult> SyncAsync(CancellationToken cancellationToken)
    {
        var now = (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;
        var state = database.GetCollection<BsonDocument>(ApprovalTaskSync.StateCollection);
        var stored = await state.Find(Builders<BsonDocument>.Filter.Eq("_id", StateId)).FirstOrDefaultAsync(cancellationToken);
        var since = stored is not null && stored.TryGetValue("since", out var value) && value.IsValidDateTime
            ? value.ToUniversalTime() - Overlap
            : now.AddHours(-Math.Max(0, settings.BootstrapHours));

        var processed = database.GetCollection<BsonDocument>(ProcessedCollection);
        int verified = 0, raised = 0, resolved = 0;
        var latest = stored is not null && stored.TryGetValue("since", out var last) && last.IsValidDateTime ? last.ToUniversalTime() : (DateTime?)null;

        while (true)
        {
            var batch = await feed.GetRecordedSinceAsync(since, BatchSize, cancellationToken);
            if (batch.Count == 0)
            {
                break;
            }

            var found = await assets.GetManyAsync(batch.Select(result => result.AssetReference).Distinct().ToList(), cancellationToken);
            foreach (var result in batch)
            {
                if (!await MarkAsync(processed, result, now, cancellationToken))
                {
                    continue; // already applied
                }

                if (!found.TryGetValue(result.AssetReference, out var asset))
                {
                    continue;
                }

                if (result.IsMissing)
                {
                    raised += settings.RaiseMissingExceptions && await RaiseMissingAsync(asset, result, cancellationToken) ? 1 : 0;
                    continue;
                }

                if (await VerifyAsync(asset, result, cancellationToken))
                {
                    verified++;
                }

                if (settings.ResolveMissingWhenFound)
                {
                    resolved += await ResolveMissingAsync(asset, result, now, cancellationToken);
                }
            }

            var newest = batch.Max(result => result.RecordedAt);
            latest = latest is null || newest > latest ? newest : latest;
            if (batch.Count < BatchSize || newest <= since)
            {
                break;
            }

            since = newest;
        }

        if (latest is not null)
        {
            await state.UpdateOneAsync(Builders<BsonDocument>.Filter.Eq("_id", StateId),
                Builders<BsonDocument>.Update.Set("since", latest.Value), new UpdateOptions { IsUpsert = true }, cancellationToken);
        }

        return new AuditSyncResult(verified, raised, resolved);
    }

    /// <summary>Records that this version of the result was applied; false when it already was.</summary>
    private static async Task<bool> MarkAsync(IMongoCollection<BsonDocument> processed, AuditVerification result, DateTime now, CancellationToken cancellationToken)
    {
        try
        {
            await processed.InsertOneAsync(new BsonDocument
            {
                { "_id", $"{result.ResultId}:{result.RecordedAt.Ticks}" },
                { "asset", result.AssetReference },
                { "result", result.Result },
                { "processed_at", now }
            }, cancellationToken: cancellationToken);
            return true;
        }
        catch (MongoWriteException error) when (error.WriteError.Category == ServerErrorCategory.DuplicateKey)
        {
            return false;
        }
    }

    private async Task<bool> VerifyAsync(AssetSnapshot asset, AuditVerification result, CancellationToken cancellationToken)
    {
        var current = await locations.GetAsync(asset.Id, cancellationToken);
        if (current?.VerifiedAt is { } newer && newer >= result.VerifiedAt)
        {
            return false; // a newer verification is already stored
        }

        await locations.SetVerificationAsync(asset.Id, new AssetCurrentLocation
        {
            AssetId = asset.Id,
            VerifiedLocation = result.VerifiedLocation,
            VerifiedLocationId = result.VerifiedLocationId,
            VerificationMethod = result.VerificationMethod ?? "Audit",
            VerifiedBy = result.VerifiedBy ?? Actor,
            VerifiedAt = result.VerifiedAt,
            VerificationRemarks = $"Audit {result.AuditReference}: {result.Result}{(result.Remarks is null ? "" : $" ({result.Remarks})")}"
        }, asset.ClientId, cancellationToken);
        return true;
    }

    private async Task<bool> RaiseMissingAsync(AssetSnapshot asset, AuditVerification result, CancellationToken cancellationToken)
    {
        var exception = new MovementCustodyException
        {
            ExceptionType = MovementCustodyExceptionType.MissingAsset,
            Severity = Severities.FirstOrDefault(s => s.Equals(settings.MissingSeverity, StringComparison.OrdinalIgnoreCase))
                       ?? MovementCustodyExceptionSeverity.High,
            AssetId = asset.Id,
            AssetCode = asset.Code,
            AssetName = asset.Name,
            Title = $"{asset.DisplayName} was not found in audit {result.AuditReference}",
            Details = result.Remarks,
            SourceModule = SourceModules.AuditCompliance,
            SourceReference = result.AuditReference,
            DetectedAt = result.VerifiedAt,
            LastDetectedAt = result.VerifiedAt,
            DedupeKey = MissingKey(asset.Id),
            ClientId = asset.ClientId,
            CreatedBy = Actor
        };
        var id = await exceptions.RaiseAsync(exception,
            token => numbering.NextAsync(MovementCustodyIntegration.Module, "Exception",
                new NumberingDefault("movement_custody_exception_number", next => $"EXC-{next:D6}"), exception.ClientId, token),
            cancellationToken);
        if (id is null)
        {
            return false; // already open for this asset: counted as one more occurrence
        }

        await eventLogger.LogWithReasonAsync(EntityName, id, exception.Title, EventAction.Created, exception.ExceptionType,
            exception.Details, new EventActor(null, Actor, exception.ClientId), cancellationToken);
        if (notifications is not null)
        {
            await notifications.ExceptionRaisedAsync(id, exception, cancellationToken);
        }

        return true;
    }

    private async Task<int> ResolveMissingAsync(AssetSnapshot asset, AuditVerification result, DateTime now, CancellationToken cancellationToken)
    {
        var resolution = $"{result.Result} in audit {result.AuditReference}{(result.VerifiedLocation is null ? "" : $" at {result.VerifiedLocation}")}";
        var closed = await exceptions.ResolveActiveAsync(MissingKey(asset.Id), Actor, resolution, now, cancellationToken);
        foreach (var exception in closed)
        {
            await eventLogger.LogWithReasonAsync(EntityName, exception.Id, $"{exception.ExceptionNumber}: Resolved", EventAction.Updated, resolution,
                null, new EventActor(null, Actor, exception.ClientId), cancellationToken);
        }

        return closed.Count;
    }
}

public sealed class AuditMonitorWorker(IServiceScopeFactory scopes, AuditIntegrationSettings settings, ILogger<AuditMonitorWorker> logger) : BackgroundService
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
                await scope.ServiceProvider.GetRequiredService<AuditMonitor>().SyncAsync(stoppingToken);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(exception, "Reading audit results failed; retrying next run.");
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(Math.Max(10, settings.WorkerIntervalSeconds)), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }
}
