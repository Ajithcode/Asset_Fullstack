using A360.Wip.Domain.Entities;
using A360.Wip.Repository.Repositories;
using A360.Wip.Repository.Repositories.Operations;
using MongoDB.Driver;

namespace A360.Wip.Api.Operations;

public sealed record MonitorRunResult(int StagesChecked, int ItemsChecked, int IssuesRaised, int SlaInstancesUpdated, int PermitAlerts, IReadOnlyList<string> Findings);

/// <summary>
/// Periodic WIP checks: queue time and dwell time per stage (against the stage's MaxQueue / MaxDwell), item dwell per
/// station (against the station's MaxDwell), SLA clocks (job / stage / queue / dwell / issue) and permits that expire
/// during execution. Breaches raise de-duplicated Issues with a delay interval; permit expiry applies the suspension
/// workflow (job On Hold) only when the job is running.
/// </summary>
public sealed class WipMonitorService
{
    private readonly IWipStore<JobStageInstance> _stages;
    private readonly IWipStore<WipItem> _items;
    private readonly IWipStore<WorkCenter> _workCenters;
    private readonly IWipStore<SlaInstance> _sla;
    private readonly IJobOrderRepository _orders;
    private readonly JobExecutionService _engine;
    private readonly IssueService _issues;
    private readonly PermitGuard _permits;
    private readonly WipScreenSync _sync;

    public WipMonitorService(
        IWipStore<JobStageInstance> stages,
        IWipStore<WipItem> items,
        IWipStore<WorkCenter> workCenters,
        IWipStore<SlaInstance> sla,
        IJobOrderRepository orders,
        JobExecutionService engine,
        IssueService issues,
        PermitGuard permits,
        WipScreenSync sync)
    {
        _stages = stages;
        _items = items;
        _workCenters = workCenters;
        _sla = sla;
        _orders = orders;
        _engine = engine;
        _issues = issues;
        _permits = permits;
        _sync = sync;
    }

    /// <param name="clientId">Blank = every client (background run).</param>
    public async Task<MonitorRunResult> RunAsync(string? clientId, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var findings = new List<string>();
        var raised = 0;
        var ctx = new OpContext("system:wip-monitor", EventSources.Backend);

        // ---- stage queue & dwell
        var open = await _stages.FindAsync(_stages.Scope(clientId)
            & _stages.Filter.In(x => x.Status, [StageStatuses.Queued, StageStatuses.InProgress, StageStatuses.Rework]), cancellationToken: ct);

        var orderCache = new Dictionary<string, JobOrder?>();

        async Task<JobOrder?> OrderAsync(string id)
        {
            if (!orderCache.TryGetValue(id, out var o)) orderCache[id] = o = await _orders.GetByIdAsync(id, ct);
            return o is { IsDeleted: false } ? o : null;
        }

        foreach (var stage in open)
        {
            var order = await OrderAsync(stage.JobOrderId);
            if (order is null || JobLifecycle.Terminal.Contains(JobExecutionService.LifecycleOf(order))) continue;

            if (stage.Status == StageStatuses.Queued && stage.ArrivedAt is { } arrived && stage.Definition.MaxQueueMinutes is { } maxQueue
                && (now - arrived).TotalMinutes > maxQueue)
            {
                var waited = (now - arrived).TotalMinutes;
                var (_, created) = await _issues.RaiseAsync(order, order.ClientId, order.TenantId, new RaiseIssueCommand(
                    $"Queue time exceeded at {stage.StageName}", "Delay", $"{order.JobOrderNo} waited {waited:0} min at {stage.StationId ?? stage.StageName} (limit {maxQueue} min).",
                    "Medium", null, "Sla", stage.Id, stage.StageNo, stage.StationId, null, null, waited - maxQueue, true, null, null, null, null,
                    $"queue:{order.Id}:{stage.StageNo}", 60), ctx with { EventTime = arrived.AddMinutes(maxQueue) }, ct);
                if (created) { raised++; findings.Add($"Queue: {order.JobOrderNo} / {stage.StageName}"); }
            }

            if (stage.Status != StageStatuses.Queued && stage.ActualStart is { } started && stage.Definition.MaxDwellMinutes is { } maxDwell
                && (now - (stage.ArrivedAt ?? started)).TotalMinutes > maxDwell)
            {
                var dwell = (now - (stage.ArrivedAt ?? started)).TotalMinutes;
                var (_, created) = await _issues.RaiseAsync(order, order.ClientId, order.TenantId, new RaiseIssueCommand(
                    $"Excessive dwell at {stage.StageName}", "Delay", $"{order.JobOrderNo} has been at {stage.StageName} for {dwell:0} min (limit {maxDwell} min).",
                    "High", null, "Sla", stage.Id, stage.StageNo, stage.StationId, null, null, dwell - maxDwell, true, null, null, null, null,
                    $"dwell:{order.Id}:{stage.StageNo}", 60), ctx with { EventTime = (stage.ArrivedAt ?? started).AddMinutes(maxDwell) }, ct);
                if (created) { raised++; findings.Add($"Dwell: {order.JobOrderNo} / {stage.StageName}"); }
            }
        }

        // ---- item dwell per station (e.g. a trolley sitting in a buffer for over 2 hours)
        var stationLimits = (await _workCenters.FindAsync(_workCenters.Scope(clientId), cancellationToken: ct))
            .SelectMany(w => w.Stations.Select(s => (w.ClientId, s)))
            .Where(x => x.s.MaxDwellMinutes is > 0)
            .GroupBy(x => (x.ClientId, x.s.StationCode))
            .ToDictionary(g => g.Key, g => g.First().s);

        var items = stationLimits.Count == 0 ? [] : await _items.FindAsync(_items.Scope(clientId)
            & _items.Filter.In(x => x.WipStatus, WipItemStatuses.Active) & _items.Filter.Ne(x => x.CurrentStationId, null), cancellationToken: ct);

        foreach (var group in items.Where(i => i.StageEntryAt is not null).GroupBy(i => (i.ClientId, i.CurrentStationId!, i.CarrierId)))
        {
            if (!stationLimits.TryGetValue((group.Key.ClientId, group.Key.Item2), out var station)) continue;

            var oldest = group.OrderBy(i => i.StageEntryAt).First();
            var dwell = (now - oldest.StageEntryAt!.Value).TotalMinutes;
            if (dwell <= station.MaxDwellMinutes!.Value) continue;

            var order = oldest.JobOrderId is null ? null : await OrderAsync(oldest.JobOrderId);
            var subject = group.Key.CarrierId is null ? WipTrackingService.Label(oldest) : $"Carrier {group.Key.CarrierId} ({group.Count()} items)";
            var (_, created) = await _issues.RaiseAsync(order, group.Key.ClientId, oldest.TenantId, new RaiseIssueCommand(
                $"WIP dwell exceeded at {station.StationName}", "Delay", $"{subject} has been at {station.StationName} for {dwell:0} min (limit {station.MaxDwellMinutes} min).",
                "High", null, "IoT", oldest.Id, oldest.CurrentStageNo, station.StationCode, oldest.LastLocationId, group.Key.CarrierId,
                dwell - station.MaxDwellMinutes.Value, true, null, null, group.Sum(i => i.Quantity), null,
                $"itemdwell:{group.Key.Item2}:{group.Key.CarrierId ?? oldest.Id}", 60), ctx, ct);
            if (created) { raised++; findings.Add($"Item dwell: {subject} at {station.StationCode}"); }
        }

        var slaUpdated = await EvaluateSlaAsync(clientId, now, ct);
        var permitAlerts = await CheckPermitsAsync(clientId, now, ctx, findings, ct);

        return new MonitorRunResult(open.Count, items.Count, raised, slaUpdated, permitAlerts, findings);
    }

    /// <summary>Updates running SLA clocks: elapsed (minus paused time), remaining, warning / breach state.</summary>
    public async Task<int> EvaluateSlaAsync(string? clientId, DateTime now, CancellationToken ct)
    {
        var running = await _sla.FindAsync(_sla.Scope(clientId) & _sla.Filter.In(x => x.SlaState, ["Running", "Warning", "Breached"])
            & _sla.Filter.Eq(x => x.StoppedAt, null), cancellationToken: ct);

        foreach (var sla in running)
        {
            var before = sla.SlaState;
            SlaClock.Evaluate(sla, now);
            await _sla.UpdateAsync(sla.Id, sla, ct);

            // Shared alert engine: a clock that has just breached raises an SLA / Delay alert.
            if (sla.SlaState == "Breached" && before != "Breached")
            {
                var subject = sla.StageNo is null ? sla.JobOrderNo : $"{sla.JobOrderNo} stage {sla.StageNo}";
                await _sync.AlertAsync(sla.ClientId, sla.TenantId, $"{sla.SlaName} breached",
                    $"{subject}: {sla.ElapsedMinutes:0} min against a target of {sla.TargetMinutes:0} min ({sla.SlaType}).",
                    "SLA / Delay", sla.SlaType == WipSlaTypes.JobCompletion ? "Critical" : "High",
                    "Job Order", sla.JobOrderId, sla.JobOrderNo, null, new OpContext("system:wip-monitor", EventSources.Backend), ct);
            }
        }

        return running.Count;
    }

    /// <summary>Running jobs whose required permit expired / was suspended: raise an alert-issue and suspend (hold) the job.</summary>
    private async Task<int> CheckPermitsAsync(string? clientId, DateTime now, OpContext ctx, List<string> findings, CancellationToken ct)
    {
        var running = (await _orders.SearchAsync(new JobOrderQuery(clientId, null, JobOrderStatuses.InProgress, null, null, null, null, null, null, null), 1, 2000, ct)).Items;
        var count = 0;

        foreach (var order in running.Where(o => o.Permits.Any(p => p.IsMandatory)))
        {
            var check = await _permits.CheckJobAsync(order, null, now, ct);
            if (check.Passed) continue;

            var (issue, created) = await _issues.RaiseAsync(order, order.ClientId, order.TenantId, new RaiseIssueCommand(
                "Permit no longer valid during execution", "Compliance", check.Summary, "Critical", "Critical", "Compliance", null, order.CurrentStageNo,
                order.StationId, order.LocationId, order.AssetId, null, true, null, null, null, null, $"permit:{order.Id}", 30), ctx, ct);

            if (!created) continue;

            count++;
            findings.Add($"Permit: {order.JobOrderNo} – {check.Summary}");

            if (JobLifecycle.CanMove(JobExecutionService.LifecycleOf(order), JobLifecycle.OnHold))
            {
                await _engine.TransitionAsync(order, JobLifecycle.OnHold, $"Permit suspension ({issue.IssueId}): {check.Summary}", ctx, ct);
            }
        }

        return count;
    }
}

/// <summary>SLA clock arithmetic shared by the monitor and the SLA endpoints.</summary>
public static class SlaClock
{
    public static void Evaluate(SlaInstance sla, DateTime now)
    {
        var end = sla.StoppedAt ?? now;
        sla.ElapsedMinutes = Math.Round(Math.Max(0, (end - sla.StartedAt).TotalMinutes - sla.PausedMinutes), 1);
        sla.RemainingMinutes = Math.Round(Math.Max(0, sla.TargetMinutes - sla.ElapsedMinutes), 1);
        sla.BreachMinutes = Math.Round(Math.Max(0, sla.ElapsedMinutes - sla.TargetMinutes), 1);
        sla.LastEvaluatedAt = now;

        if (sla.SlaState == "Excluded") return;

        if (sla.StoppedAt is not null)
        {
            sla.SlaState = sla.BreachMinutes > 0 ? "MissedClosed" : "Met";
        }
        else if (sla.BreachMinutes > 0)
        {
            sla.SlaState = "Breached";
        }
        else if (sla.TargetMinutes > 0 && sla.ElapsedMinutes >= sla.TargetMinutes * sla.WarningThresholdPercent / 100)
        {
            sla.SlaState = "Warning";
        }
        else
        {
            sla.SlaState = "Running";
        }

        sla.Status = sla.SlaState;
    }
}

/// <summary>Runs <see cref="WipMonitorService"/> on a schedule (Wip:Monitor:Enabled, Wip:Monitor:IntervalMinutes; default on, every 5 minutes).</summary>
public sealed class WipMonitorHostedService : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<WipMonitorHostedService> _logger;
    private readonly bool _enabled;
    private readonly TimeSpan _interval;

    public WipMonitorHostedService(IServiceScopeFactory scopes, IConfiguration configuration, ILogger<WipMonitorHostedService> logger)
    {
        _scopes = scopes;
        _logger = logger;
        _enabled = configuration.GetValue("Wip:Monitor:Enabled", true);
        _interval = TimeSpan.FromMinutes(Math.Max(1, configuration.GetValue("Wip:Monitor:IntervalMinutes", 5)));
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_enabled) return;

        using var timer = new PeriodicTimer(_interval);

        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                using var scope = _scopes.CreateScope();
                var result = await scope.ServiceProvider.GetRequiredService<WipMonitorService>().RunAsync(null, stoppingToken);

                if (result.IssuesRaised + result.PermitAlerts > 0)
                {
                    _logger.LogInformation("WIP monitor raised {Issues} issue(s), {Permits} permit alert(s).", result.IssuesRaised, result.PermitAlerts);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "WIP monitor run failed.");
            }
        }
    }
}
