using System.Text.Json.Nodes;
using MongoDB.Driver;

namespace A360.SharedPlatform.Api.IntegrationEngine.DataSync;

/// <summary>What handing records to a job did.</summary>
/// <summary>Running every job of a system at once: the runs, and jobs that couldn't run with the reason.</summary>
public sealed record SyncSystemResult(List<SyncRun> Runs, List<string> NotRun);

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
    IntegrationHttp http, IntegrationNumbers numbers, IntegrationNotifier notifier, IntegrationEngineSettings settings, TimeProvider? clock = null,
    IntegrationOptionsRepository? options = null)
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

    /// <summary>Runs every active job of a system that is set up, one after the other.</summary>
    public async Task<SyncSystemResult> RunForSystemAsync(string systemId, string name, string? clientId, string actor, CancellationToken cancellationToken)
    {
        var all = await jobs.ForSystemsAsync(clientId, [systemId], cancellationToken);
        if (all.Count == 0) throw PlatformException.Conflict($"{name} has no sync jobs yet: create one on the Data Sync page.");
        var result = new SyncSystemResult([], []);
        foreach (var job in all)
        {
            if (job.Status != SyncJobStatus.Active) result.NotRun.Add($"{job.Name} is paused");
            else if (SyncJobSetup.Missing(job) is { Count: > 0 } missing) result.NotRun.Add($"{job.Name} needs {IntegrationText.Join(missing)}");
            else if (!SyncJobSetup.Runnable(job)) result.NotRun.Add($"{job.Name} waits for the system to push records in");
            else
            {
                try
                {
                    result.Runs.Add(await RunNowAsync(job.Id, clientId, actor, cancellationToken));
                }
                catch (PlatformException busy) when (busy.StatusCode == StatusCodes.Status409Conflict)
                {
                    result.NotRun.Add(busy.Message);
                }
            }
        }

        return result.Runs.Count > 0 ? result : throw PlatformException.Conflict($"Nothing to run for {name}: {string.Join("; ", result.NotRun)}.");
    }

    /// <summary>Settles a record changed on both sides: Asset360's version goes out, or the outside one is taken.</summary>
    public async Task<SyncRecord> ResolveAsync(SyncJob job, string recordId, bool keepAsset360, CancellationToken cancellationToken)
    {
        var record = await records.GetAsync(job.Id, recordId, cancellationToken) ?? throw PlatformException.NotFound("Record not found.");
        if (record.OutboundStatus != SyncOutboundStatus.Conflict || record.ConflictData is null) throw PlatformException.Conflict($"{record.Key} has been settled already.");
        var outside = IntegrationJson.FromBson(record.ConflictData);
        if (keepAsset360)
        {
            record.DismissedHash = IntegrationJson.Hash(outside);
            record.OutboundStatus = SyncOutboundStatus.Pending;
            record.OutboundAttempts = 0;
        }
        else
        {
            record.Data = record.ConflictData;
            record.Hash = IntegrationJson.Hash(outside);
            record.Version++;
            record.LastChangedAt = Now();
            record.OutboundStatus = null;
        }

        record.OutboundError = null;
        record.ConflictData = null;
        record.ConflictAt = null;
        await records.ReplaceAsync(record, cancellationToken);
        return record;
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
        var stageFields = SyncJobSetup.StageFields(job);
        var (mapped, errors, skipped) = MapAll(job, items, stageFields, await LookupAsync(job, stageFields, items, cancellationToken));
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
                var alreadyThere = record.Hash == hash && (record.OutboundStatus is null or SyncOutboundStatus.Pending or SyncOutboundStatus.Conflict || record.SentHash == hash);
                if (alreadyThere)
                {
                    unchanged++;
                    continue;
                }

                record.Data = IntegrationJson.ToBson(data);
                record.Hash = hash;
                record.Version++;
                record.LastSyncedAt = record.LastChangedAt = now;
                if (record.OutboundStatus != SyncOutboundStatus.Conflict) record.OutboundStatus = SyncOutboundStatus.Pending;   // a conflict still waits for a person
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
        var (mapped, errors, skipped) = MapAll(job, items, job.Fields, await LookupAsync(job, job.Fields, items, cancellationToken));
        run.Read += items.Count;
        run.Skipped += skipped;
        foreach (var error in errors) AddError(run, error.Key, error.Message);
        run.Failed += errors.Count;

        var now = Now();
        var watermark = job.Watermark;
        foreach (var chunk in mapped.Chunk(1000))
        {
            var existing = await records.GetManyAsync(job.Id, chunk.Select(c => c.Key).ToList(), cancellationToken);
            var inserts = new List<SyncRecord>();
            var replaces = new List<SyncRecord>();
            var held = new List<SyncRecord>();   // kept as they are, but noted on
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
                    if (record.OutboundStatus == SyncOutboundStatus.Conflict)
                    {
                        Settle(record, null);   // both sides say the same now
                        held.Add(record);
                    }
                    else touched.Add(record.Id);
                }
                else if (record.OutboundStatus is SyncOutboundStatus.Pending or SyncOutboundStatus.Conflict && Winner(job, record, data, hash, now) is var winner
                         && winner != SyncConflictRules.SourceSystem)
                {
                    // Changed in Asset360 too: its values stay, and are sent on or held until a person chooses.
                    if (winner == SyncConflictRules.Asset360)
                    {
                        if (record.DismissedHash != hash) run.Conflicts++;
                        if (record.OutboundStatus == SyncOutboundStatus.Conflict)
                        {
                            Settle(record, SyncOutboundStatus.Pending);
                            held.Add(record);
                        }
                        else touched.Add(record.Id);
                    }
                    else
                    {
                        if (record.ConflictData is null || IntegrationJson.Hash(IntegrationJson.FromBson(record.ConflictData)) != hash)
                        {
                            run.Conflicts++;
                            record.ConflictAt = now;
                            record.ConflictData = IntegrationJson.ToBson(data);
                        }

                        record.OutboundStatus = SyncOutboundStatus.Conflict;
                        held.Add(record);
                    }
                }
                else
                {
                    if (record.OutboundStatus is SyncOutboundStatus.Pending or SyncOutboundStatus.Conflict)
                    {
                        run.Conflicts++;   // the outside system wins: the Asset360 change waiting to go out is dropped
                        Settle(record, null);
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

            foreach (var record in held) (record.LastSyncedAt, record.LastRunNumber) = (now, run.Number);
            try
            {
                await records.SaveAsync(inserts, [.. replaces, .. held], touched, now, run.Number, cancellationToken);
                run.Created += inserts.Count;
                run.Updated += replaces.Count;
                run.Unchanged += touched.Count + held.Count;
            }
            catch (MongoBulkWriteException<SyncRecord> clash)
            {
                // Another push kept some of these at the same moment: count what was written, report the rest.
                var failed = clash.WriteErrors.Count;
                run.Failed += failed;
                foreach (var error in clash.WriteErrors.Take(10)) AddError(run, null, $"Changed at the same time by another sync; send it again ({error.Category}).");
                run.Created += Math.Max(0, inserts.Count - failed);
                run.Updated += replaces.Count;
                run.Unchanged += touched.Count + held.Count;
            }
        }

        return watermark;
    }

    private static void Settle(SyncRecord record, string? outboundStatus)
    {
        record.OutboundStatus = outboundStatus;
        record.OutboundError = null;
        record.ConflictData = null;
        record.ConflictAt = null;
    }

    /// <summary>Which side a record changed on both sides follows: SourceSystem, Asset360, or ManualReview (nobody yet).</summary>
    private static string Winner(SyncJob job, SyncRecord record, JsonObject outside, string hash, DateTime now)
    {
        if (job.Direction != IntegrationDirections.BiDirectional) return SyncConflictRules.SourceSystem;
        if (job.ConflictRule == SyncConflictRules.ManualReview) return record.DismissedHash == hash ? SyncConflictRules.Asset360 : SyncConflictRules.ManualReview;
        if (job.ConflictRule != SyncConflictRules.LatestUpdate) return job.ConflictRule;
        var text = job.WatermarkField is null ? null : IntegrationJson.Text(IntegrationJson.Get(outside, job.WatermarkField));
        var changed = DateTimeOffset.TryParse(text, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var at) ? at.UtcDateTime : now;
        return changed >= record.LastChangedAt ? SyncConflictRules.SourceSystem : SyncConflictRules.Asset360;
    }

    /// <summary>Reads the records the job's Lookup rows point at (other sync jobs' records, by key) before mapping.</summary>
    private async Task<Func<IntegrationFieldMapping, string, JsonNode?>?> LookupAsync(
        SyncJob job, IReadOnlyCollection<IntegrationFieldMapping> fields, IReadOnlyList<JsonNode?> items, CancellationToken cancellationToken)
    {
        var tables = new Dictionary<string, Dictionary<string, SyncRecord>>(StringComparer.OrdinalIgnoreCase);
        var rows = fields.Where(f => f.Transform == IntegrationTransforms.Lookup).Select(f => (Field: f, Target: IntegrationMapper.LookupTarget(f.Value))).Where(r => r.Target is not null).ToList();
        foreach (var group in rows.GroupBy(r => r.Target!.Value.Job, StringComparer.OrdinalIgnoreCase))
        {
            var table = tables[group.Key] = new Dictionary<string, SyncRecord>(StringComparer.Ordinal);
            if (await jobs.GetByCodeAsync(group.Key, job.ClientId, cancellationToken) is not { } other) continue;
            var keys = group.SelectMany(r => items.Select(i => IntegrationJson.Text(IntegrationJson.Get(i, r.Field.Source))?.Trim())).OfType<string>().Where(k => k.Length > 0).Distinct();
            foreach (var chunk in keys.Chunk(1000))
                foreach (var (key, record) in await records.GetManyAsync(other.Id, chunk, cancellationToken))
                    if (!record.Deleted) table[key] = record;
        }

        return rows.Count == 0 ? null : (field, key) => IntegrationMapper.LookupTarget(field.Value) is { } target && tables[target.Job].TryGetValue(key, out var record)
            ? IntegrationJson.Get(IntegrationJson.FromBson(record.Data), target.Field)?.DeepClone() : null;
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
        var setAside = options is null || (await options.InForceAsync(job.ClientId, cancellationToken)).DeadLetter;
        var holdAgain = Now().AddMinutes(1);
        foreach (var record in pending)
        {
            if (Now() >= holdAgain)
            {
                await jobs.ExtendAsync(job.Id, Now().AddMinutes(settings.LeaseMinutes), cancellationToken);   // a long queue: keep hold of the job
                holdAgain = Now().AddMinutes(1);
            }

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
                record.OutboundStatus = !setAside || (response.Retryable && record.OutboundAttempts < OutboundTriesBeforeFailed) ? SyncOutboundStatus.Pending : SyncOutboundStatus.Failed;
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
        SyncJob job, IReadOnlyList<JsonNode?> items, IReadOnlyCollection<IntegrationFieldMapping> fields, Func<IntegrationFieldMapping, string, JsonNode?>? lookup)
    {
        var mapped = new Dictionary<string, (JsonObject, string)>(StringComparer.Ordinal);
        var errors = new List<SyncRunError>();
        var skipped = 0;
        for (var i = 0; i < items.Count; i++)
        {
            var result = IntegrationMapper.Map(items[i], fields, lookup);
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
