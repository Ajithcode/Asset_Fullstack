using System.Text.Json.Nodes;
using MongoDB.Driver;

namespace A360.SharedPlatform.Api.IntegrationEngine.DataSync;

/// <summary>What handing records to a job did.</summary>
public sealed record SyncBatchResult(int Read, int Created, int Updated, int Unchanged, int Failed, List<SyncRunError> Errors);

/// <summary>
/// Runs sync jobs.
/// <list type="bullet">
/// <item>Inbound pull: calls the job's API (with the last watermark when incremental), takes the list from the answer, maps
/// each record, keeps it once per key (new / changed / unchanged by hash), moves the watermark on and, on a full pull,
/// marks records the system no longer lists as deleted.</item>
/// <item>Inbound push: the same for records a system sends in with an API key.</item>
/// <item>Outbound: records handed to the job are mapped and queued when new or changed; a run sends each to the job's API.</item>
/// </list>
/// Every run is recorded; failed runs are told to people.
/// </summary>
public sealed class SyncService(
    SyncJobRepository jobs, SyncRecordRepository records, SyncRunRepository runs, IntegrationSystemRepository systems, IntegrationEndpointRepository endpoints,
    IntegrationHttp http, IntegrationNumbers numbers, IntegrationNotifier notifier, IntegrationEngineSettings settings, TimeProvider? clock = null)
{
    public const int MaxErrorsKept = 100;
    private const int OutboundTriesBeforeFailed = 3;
    private const int ConsecutiveFailuresBeforeStop = 5;

    private DateTime Now() => (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;

    /// <summary>Runs the scheduled jobs whose time has come; returns how many ran.</summary>
    public async Task<int> RunDueAsync(int limit, CancellationToken cancellationToken)
    {
        var ran = 0;
        while (ran < limit)
        {
            var now = Now();
            if (await jobs.ClaimDueAsync(now, now.AddMinutes(settings.LeaseMinutes), cancellationToken) is not { } job) break;
            await RunClaimedAsync(job, IntegrationTriggers.Schedule, ErpPostingService.WorkerActor, cancellationToken);
            ran++;
        }

        return ran;
    }

    /// <summary>Runs a job now (refused while a run of it is going).</summary>
    public async Task<SyncRun> RunNowAsync(string id, string? clientId, string actor, CancellationToken cancellationToken)
    {
        var job = await jobs.GetVisibleAsync(id, clientId, cancellationToken) ?? throw PlatformException.NotFound("Sync job not found.");
        if (job.Status != SyncJobStatus.Active) throw PlatformException.Conflict($"{job.Code} is inactive.");
        if (SyncJobSetup.Missing(job) is { Count: > 0 } missing) throw PlatformException.Conflict($"{job.Name} isn't set up yet: add {IntegrationText.Join(missing)}.");
        if (!SyncJobSetup.Runnable(job)) throw PlatformException.Conflict($"{job.Name} has no API to pull from: it takes records only when the system pushes them in.");
        var now = Now();
        var claimed = await jobs.ClaimAsync(job.Id, now, now.AddMinutes(settings.LeaseMinutes), cancellationToken)
                      ?? throw PlatformException.Conflict($"{job.Code} is running already.");
        return await RunClaimedAsync(claimed, IntegrationTriggers.Manual, actor, cancellationToken);
    }

    /// <summary>One run of a job this worker holds; always lets the job go and records the run.</summary>
    public async Task<SyncRun> RunClaimedAsync(SyncJob job, string trigger, string actor, CancellationToken cancellationToken)
    {
        var run = await StartAsync(job, trigger, actor, cancellationToken);
        if (trigger == IntegrationTriggers.Schedule && job.FailedRunsInARow > 0 && job.FailedRunsInARow <= job.RetryAttempts) run.Retry = job.FailedRunsInARow;
        var watermark = job.Watermark;
        try
        {
            if (SyncJobSetup.Missing(job) is { Count: > 0 } missing)
            {
                run.Message = $"{job.Code} isn't set up: add {IntegrationText.Join(missing)}.";
            }
            else
            {
                if (IntegrationDirections.TakesIn(job.Direction) && (job.EndpointCode is not null || job.Direction == IntegrationDirections.Inbound))
                {
                    watermark = await PullAsync(job, run, cancellationToken);
                }

                if (IntegrationDirections.SendsOut(job.Direction) && run.Message is null)
                {
                    await SendAsync(job, run, cancellationToken);
                }
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            run.Message ??= $"The run stopped: {exception.Message}";
        }
        finally
        {
            await FinishAsync(job, run, watermark, CancellationToken.None);
        }

        return run;
    }

    /// <summary>Records a system pushed in (inbound jobs).</summary>
    public async Task<SyncRun> IngestAsync(SyncJob job, IReadOnlyList<JsonNode?> items, string trigger, string actor, CancellationToken cancellationToken)
    {
        if (!IntegrationDirections.TakesIn(job.Direction)) throw PlatformException.Conflict($"{job.Code} sends records out; it doesn't take them in.");
        if (SyncJobSetup.Missing(job) is { Count: > 0 } missing) throw PlatformException.Conflict($"{job.Name} isn't set up yet: add {IntegrationText.Join(missing)}.");
        var run = await StartAsync(job, trigger, actor, cancellationToken);
        var watermark = job.Watermark;
        try
        {
            watermark = await KeepAsync(job, run, items, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            run.Message ??= $"The records couldn't be kept: {exception.Message}";
        }

        await FinishRunAsync(run, watermark, CancellationToken.None);
        if (watermark != job.Watermark) await jobs.RaiseWatermarkAsync(job.Id, watermark, CancellationToken.None);
        return run;
    }

    /// <summary>Records to send out (outbound jobs): mapped, and queued when new or changed since last sent.</summary>
    public async Task<SyncBatchResult> StageAsync(SyncJob job, IReadOnlyList<JsonNode?> items, CancellationToken cancellationToken)
    {
        if (!IntegrationDirections.SendsOut(job.Direction)) throw PlatformException.Conflict($"{job.Code} takes records in; hand records only to outbound or bi-directional jobs.");
        if (SyncJobSetup.Missing(job) is { Count: > 0 } missing) throw PlatformException.Conflict($"{job.Name} isn't set up yet: add {IntegrationText.Join(missing)}.");
        var (mapped, errors, skipped) = MapAll(job, items, SyncJobSetup.StageFields(job));
        var now = Now();
        var existing = await records.GetManyAsync(job.Id, mapped.Keys, cancellationToken);
        var inserts = new List<SyncRecord>();
        var replaces = new List<SyncRecord>();
        var unchanged = 0;
        foreach (var (key, (data, hash)) in mapped)
        {
            if (existing.TryGetValue(key, out var record))
            {
                // Unchanged: already waiting, already sent, or (bi-directional) just as the outside system last gave it.
                var alreadyThere = record.Hash == hash && (record.OutboundStatus is null or SyncOutboundStatus.Pending || record.SentHash == hash);
                if (alreadyThere)
                {
                    unchanged++;
                    continue;
                }

                record.Data = IntegrationJson.ToBson(data);
                record.Hash = hash;
                record.Version++;
                record.LastSyncedAt = record.LastChangedAt = now;
                record.OutboundStatus = SyncOutboundStatus.Pending;
                record.OutboundAttempts = 0;
                record.OutboundError = null;
                replaces.Add(record);
            }
            else
            {
                inserts.Add(NewRecord(job, key, data, hash, now, null, SyncOutboundStatus.Pending));
            }
        }

        await records.SaveAsync(inserts, replaces, [], now, null, cancellationToken);
        return new SyncBatchResult(items.Count, inserts.Count, replaces.Count, unchanged + skipped, errors.Count, errors.Take(MaxErrorsKept).ToList());
    }

    private async Task<SyncRun> StartAsync(SyncJob job, string trigger, string actor, CancellationToken cancellationToken)
    {
        var now = Now();
        return await runs.CreateAsync(new SyncRun
        {
            Number = await numbers.RunAsync(job.ClientId, cancellationToken), JobId = job.Id, JobCode = job.Code, Direction = job.Direction, Trigger = trigger,
            StartedAt = now, Status = SyncRunStatus.Running, WatermarkBefore = job.Watermark, ClientId = job.ClientId, TenantId = job.TenantId,
            CreatedAt = now, CreatedBy = actor, UpdatedAt = now, UpdatedBy = actor
        }, cancellationToken);
    }

    private async Task<(IntegrationSystem System, IntegrationEndpoint Endpoint)?> TargetAsync(SyncJob job, SyncRun run, string? endpointCode, CancellationToken cancellationToken)
    {
        if (endpointCode is null)
        {
            run.Message = $"{job.Code} has no API to call: records come only when a system pushes them in.";
            return null;
        }

        var endpoint = await endpoints.GetByCodeAsync(endpointCode, job.ClientId, cancellationToken);
        var system = await systems.GetVisibleAsync(job.SystemId, job.ClientId, cancellationToken);
        if (endpoint is null || system is null)
        {
            run.Message = endpoint is null ? $"API {endpointCode} no longer exists." : $"System {job.SystemCode} no longer exists.";
            return null;
        }

        return (system, endpoint);
    }

    /// <summary>Inbound pull; returns the new watermark.</summary>
    private async Task<string?> PullAsync(SyncJob job, SyncRun run, CancellationToken cancellationToken)
    {
        if (await TargetAsync(job, run, job.EndpointCode, cancellationToken) is not { } target) return job.Watermark;
        var (system, endpoint) = target;
        var incremental = job.Mode == SyncModes.Incremental;
        var query = incremental && job.WatermarkParam is not null && job.Watermark is not null
            ? new Dictionary<string, string> { [job.WatermarkParam] = job.Watermark }
            : null;
        var response = await http.CallAsync(system, endpoint, null, null, query, new IntegrationCall(IntegrationTriggers.Sync, run.Number, job.ClientId), cancellationToken);
        if (!response.Success)
        {
            run.Message = $"{endpoint.Code} failed: {response.Error}";
            return job.Watermark;
        }

        if (IntegrationJson.Get(response.Json, endpoint.ItemsPath) is not JsonArray list)
        {
            run.Message = $"The answer has no list{(endpoint.ItemsPath is null ? "" : $" at {endpoint.ItemsPath}")}.";
            return job.Watermark;
        }

        var items = list.Take(job.MaxRecordsPerRun).ToList();
        var watermark = await KeepAsync(job, run, items, cancellationToken);
        if (!incremental && job.DeleteMissing && list.Count <= job.MaxRecordsPerRun && run.Failed == 0)
        {
            run.Deleted = (int)await records.MarkMissingDeletedAsync(job.Id, run.Number, Now(), cancellationToken);
        }
        else if (list.Count > job.MaxRecordsPerRun)
        {
            AddError(run, null, $"The answer listed {list.Count} records; only the first {job.MaxRecordsPerRun} were taken (missing ones not deleted).");
        }

        return watermark;
    }

    /// <summary>Maps and keeps inbound records; returns the highest watermark (incremental jobs).</summary>
    private async Task<string?> KeepAsync(SyncJob job, SyncRun run, IReadOnlyList<JsonNode?> items, CancellationToken cancellationToken)
    {
        var (mapped, errors, skipped) = MapAll(job, items, job.Fields);
        run.Read += items.Count;
        run.Skipped += skipped;
        foreach (var error in errors) AddError(run, error.Key, error.Message);
        run.Failed += errors.Count;
        var assetWins = job.Direction == IntegrationDirections.BiDirectional && job.ConflictRule == SyncConflictRules.Asset360;

        var now = Now();
        var watermark = job.Watermark;
        foreach (var chunk in mapped.Chunk(1000))
        {
            var existing = await records.GetManyAsync(job.Id, chunk.Select(c => c.Key).ToList(), cancellationToken);
            var inserts = new List<SyncRecord>();
            var replaces = new List<SyncRecord>();
            var touched = new List<string>();
            foreach (var (key, (data, hash)) in chunk)
            {
                if (job.Mode == SyncModes.Incremental && job.WatermarkField is not null
                    && IntegrationJson.Text(IntegrationJson.Get(data, job.WatermarkField)) is { Length: > 0 } mark
                    && (watermark is null || string.CompareOrdinal(mark, watermark) > 0))
                {
                    watermark = mark;
                }

                if (!existing.TryGetValue(key, out var record))
                {
                    inserts.Add(NewRecord(job, key, data, hash, now, run.Number, null));
                }
                else if (record.Hash == hash && !record.Deleted)
                {
                    touched.Add(record.Id);
                }
                else if (record.OutboundStatus == SyncOutboundStatus.Pending && assetWins)
                {
                    // Changed in Asset360 too, and Asset360 wins: its values stay and are sent on.
                    run.Conflicts++;
                    touched.Add(record.Id);
                }
                else
                {
                    if (record.OutboundStatus == SyncOutboundStatus.Pending)
                    {
                        run.Conflicts++;   // the outside system wins: the Asset360 change waiting to go out is dropped
                        record.OutboundStatus = null;
                        record.OutboundError = null;
                    }

                    record.Data = IntegrationJson.ToBson(data);
                    record.Hash = hash;
                    record.Version++;
                    record.LastSyncedAt = record.LastChangedAt = now;
                    record.LastRunNumber = run.Number;
                    record.Deleted = false;
                    record.DeletedAt = null;
                    replaces.Add(record);
                }
            }

            try
            {
                await records.SaveAsync(inserts, replaces, touched, now, run.Number, cancellationToken);
                run.Created += inserts.Count;
                run.Updated += replaces.Count;
                run.Unchanged += touched.Count;
            }
            catch (MongoBulkWriteException<SyncRecord> clash)
            {
                // Another push kept some of these at the same moment: count what was written, report the rest.
                var failed = clash.WriteErrors.Count;
                run.Failed += failed;
                foreach (var error in clash.WriteErrors.Take(10)) AddError(run, null, $"Changed at the same time by another sync; send it again ({error.Category}).");
                run.Created += Math.Max(0, inserts.Count - failed);
                run.Updated += replaces.Count;
                run.Unchanged += touched.Count;
            }
        }

        return watermark;
    }

    /// <summary>Outbound: sends the queued records, one call each.</summary>
    private async Task SendAsync(SyncJob job, SyncRun run, CancellationToken cancellationToken)
    {
        var bi = job.Direction == IntegrationDirections.BiDirectional;
        if (await TargetAsync(job, run, bi ? job.OutboundEndpointCode : job.EndpointCode, cancellationToken) is not { } target) return;
        var (system, endpoint) = target;
        var pending = await records.PendingOutboundAsync(job.Id, job.MaxRecordsPerRun, cancellationToken);
        var sendFields = bi ? SyncJobSetup.SendFields(job) : null;
        if (!bi) run.Read = pending.Count;
        var failuresInARow = 0;
        foreach (var record in pending)
        {
            var data = IntegrationJson.FromBson(record.Data);
            if (sendFields is not null) data = IntegrationMapper.Map(data, sendFields).Output;   // Asset360 record → the outside system's fields
            var response = await http.CallAsync(system, endpoint, data, data, null, new IntegrationCall(IntegrationTriggers.Sync, run.Number, job.ClientId), cancellationToken);
            record.OutboundAttempts++;
            record.LastRunNumber = run.Number;
            if (response.Success)
            {
                record.OutboundStatus = SyncOutboundStatus.Sent;
                record.SentAt = Now();
                record.SentHash = record.Hash;
                record.OutboundError = null;
                run.Sent++;
                failuresInARow = 0;
            }
            else
            {
                record.OutboundError = IntegrationText.Cut(response.Error, 1000);
                record.OutboundStatus = response.Retryable && record.OutboundAttempts < OutboundTriesBeforeFailed ? SyncOutboundStatus.Pending : SyncOutboundStatus.Failed;
                run.Failed++;
                AddError(run, record.Key, response.Error ?? "Failed");
                failuresInARow = response.Retryable ? failuresInARow + 1 : 0;
            }

            await records.ReplaceAsync(record, cancellationToken);
            if (failuresInARow >= ConsecutiveFailuresBeforeStop)
            {
                run.Message = $"Stopped after {failuresInARow} failures in a row: {response.Error}";
                break;
            }
        }
    }

    private static (Dictionary<string, (JsonObject Data, string Hash)> Mapped, List<SyncRunError> Errors, int Skipped) MapAll(
        SyncJob job, IReadOnlyList<JsonNode?> items, IReadOnlyCollection<IntegrationFieldMapping> fields)
    {
        var mapped = new Dictionary<string, (JsonObject, string)>(StringComparer.Ordinal);
        var errors = new List<SyncRunError>();
        var skipped = 0;
        for (var i = 0; i < items.Count; i++)
        {
            var result = IntegrationMapper.Map(items[i], fields);
            var key = IntegrationJson.Text(IntegrationJson.Get(result.Output, job.KeyField))?.Trim();
            if (!result.Ok)
            {
                errors.Add(new SyncRunError { Key = key ?? $"#{i + 1}", Message = string.Join("; ", result.Errors) });
            }
            else if (string.IsNullOrEmpty(key) || key.Length > 300)
            {
                errors.Add(new SyncRunError { Key = $"#{i + 1}", Message = $"No {job.KeyField} (the record's key), or longer than 300 characters" });
            }
            else if (job.Filters.Count > 0 && !SyncFilters.Matches(result.Output, job.Filters))
            {
                skipped++;
            }
            else
            {
                mapped[key] = (result.Output, IntegrationJson.Hash(result.Output));   // the same key twice: the last one wins
            }
        }

        return (mapped, errors, skipped);
    }

    private static SyncRecord NewRecord(SyncJob job, string key, JsonObject data, string hash, DateTime now, string? runNumber, string? outboundStatus) => new()
    {
        ClientId = job.ClientId, JobId = job.Id, JobCode = job.Code, Key = key, Data = IntegrationJson.ToBson(data), Hash = hash, FirstSyncedAt = now,
        LastSyncedAt = now, LastChangedAt = now, LastRunNumber = runNumber, OutboundStatus = outboundStatus
    };

    private static void AddError(SyncRun run, string? key, string message)
    {
        if (run.Errors.Count < MaxErrorsKept) run.Errors.Add(new SyncRunError { Key = key, Message = IntegrationText.Cut(message, 500)! });
    }

    private async Task FinishAsync(SyncJob job, SyncRun run, string? watermark, CancellationToken cancellationToken)
    {
        await FinishRunAsync(run, watermark, cancellationToken);
        var now = Now();
        var next = SyncJobSetup.NextRun(job, now);
        var failedInARow = run.Status == SyncRunStatus.Failed ? job.FailedRunsInARow + 1 : 0;
        if (failedInARow > 0 && failedInARow <= job.RetryAttempts && job.Status == SyncJobStatus.Active)
        {
            // Retry policy: try again after the policy's wait, unless the schedule comes sooner.
            var retryAt = now.AddMinutes(SyncRetryPolicy.Delay(job.RetryDelaysMinutes, failedInARow));
            if (next is null || retryAt < next) next = retryAt;
        }

        await jobs.ReleaseAsync(job.Id, new SyncJobRunResult(run.Number, run.Status!, run.StartedAt, next, watermark, failedInARow), cancellationToken);
    }

    private async Task FinishRunAsync(SyncRun run, string? watermark, CancellationToken cancellationToken)
    {
        var now = Now();
        run.Status = run.Message is not null ? SyncRunStatus.Failed : run.Failed > 0 ? SyncRunStatus.CompletedWithErrors : SyncRunStatus.Succeeded;
        run.FinishedAt = run.UpdatedAt = now;
        run.WatermarkAfter = watermark;
        await runs.UpdateAsync(run.Id, run, cancellationToken);
        if (run.Status == SyncRunStatus.Failed || (run.Status == SyncRunStatus.CompletedWithErrors && run.Trigger == IntegrationTriggers.Schedule))
        {
            await notifier.SyncFailedAsync(run, now, cancellationToken);
        }
    }
}
