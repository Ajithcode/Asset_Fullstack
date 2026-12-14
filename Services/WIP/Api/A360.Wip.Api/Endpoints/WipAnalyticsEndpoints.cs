using A360.Security;
using A360.Wip.Api.Contracts;
using A360.Wip.Api.Operations;
using A360.Wip.Domain.Entities;
using A360.Wip.Repository.Repositories;
using A360.Wip.Repository.Repositories.Operations;
using MongoDB.Driver;

namespace A360.Wip.Api.Endpoints;

public sealed record SlaExcludeRequest(string? Reason);

public sealed record WipKpiDefinitionRequest(string? MetricKey, double? Weight, string? DataSource);

public sealed record KpiValue(string Key, string Name, double? Value, string Unit, bool HigherIsBetter, int SampleSize, string Source);

/// <summary>
/// Phase 5 – shared-engine views for WIP: SLA instances &amp; compliance (/api/wip-sla), the WIP KPI library with a
/// normalized weighted composite score (/api/wip-kpis) and the WIP alert feed / rule catalogue (/api/wip-alerts).
/// </summary>
public static class WipAnalyticsEndpoints
{
    public static IEndpointRouteBuilder MapWipAnalyticsEndpoints(this IEndpointRouteBuilder routes)
    {
        var sla = routes.MapGroup("/api/wip-sla").WithTags("WipSla");
        sla.MapGet("/types", () => Results.Ok(WipSlaTypes.All)).WithName("GetWipSlaTypes");
        sla.MapGet("/instances", InstancesAsync).WithName("GetWipSlaInstances");
        sla.MapGet("/summary", SlaSummaryAsync).WithName("GetWipSlaSummary");
        sla.MapPost("/evaluate", EvaluateAsync).WithName("EvaluateWipSla");
        sla.MapPost("/instances/{id}/exclude", ExcludeAsync).WithName("ExcludeWipSlaInstance");

        var kpi = routes.MapGroup("/api/wip-kpis").WithTags("WipKpis");
        kpi.MapGet("/library", () => Results.Ok(WipKpiLibrary.Catalogue)).WithName("GetWipKpiLibrary");
        kpi.MapGet("/values", ValuesAsync).WithName("GetWipKpiValues");
        kpi.MapGet("/score", ScoreAsync).WithName("GetWipKpiScore");
        kpi.MapPatch("/definitions/{id}", KpiDefinitionAsync).WithName("UpdateWipKpiDefinition");

        var alerts = routes.MapGroup("/api/wip-alerts").WithTags("WipAlerts");
        alerts.MapGet("/rules", () => Results.Ok(WipAlertRules)).WithName("GetWipEngineAlertRules");
        alerts.MapGet("/feed", FeedAsync).WithName("GetWipAlertFeed");

        return routes;
    }

    // ------------------------------------------------------------------ SLA

    private static async Task<IResult> InstancesAsync(IWipStore<SlaInstance> store, ICurrentUserAccessor user, CancellationToken ct,
        string? jobOrderId = null, string? type = null, string? state = null, bool openOnly = false, int page = 1, int pageSize = 50)
    {
        var f = store.Filter;
        var filter = store.Scope(user.GetCurrentUser()?.ClientId);
        if (!string.IsNullOrWhiteSpace(jobOrderId)) filter &= f.Eq(x => x.JobOrderId, jobOrderId.Trim());
        if (WipSlaTypes.Normalize(type) is { } t) filter &= f.Eq(x => x.SlaType, t);
        if (!string.IsNullOrWhiteSpace(state)) filter &= f.Eq(x => x.SlaState, state.Trim());
        if (openOnly) filter &= f.Eq(x => x.StoppedAt, null);

        page = Math.Max(1, page);
        pageSize = pageSize is < 1 or > 500 ? 50 : pageSize;
        var items = await store.FindAsync(filter, Builders<SlaInstance>.Sort.Descending(x => x.StartedAt), (page - 1) * pageSize, pageSize, ct);
        var now = DateTime.UtcNow;
        foreach (var i in items.Where(i => i.StoppedAt is null)) SlaClock.Evaluate(i, now);

        return Results.Ok(new { items, totalCount = await store.CountAsync(filter, ct), page, pageSize });
    }

    /// <summary>
    /// Compliance per SLA type over closed instances (Met ÷ (Met + Missed)). "Breached now" counts running SLA instances,
    /// not SLA definitions, so it can never be confused with the number of definitions.
    /// </summary>
    private static async Task<IResult> SlaSummaryAsync(IWipStore<SlaInstance> store, IWipStore<SlaMaster> definitions, ICurrentUserAccessor user, CancellationToken ct,
        DateTime? from = null, DateTime? to = null)
    {
        var clientId = user.GetCurrentUser()?.ClientId;
        var f = store.Filter;
        var filter = store.Scope(clientId);
        if (from is { } a) filter &= f.Gte(x => x.StartedAt, a);
        if (to is { } b) filter &= f.Lt(x => x.StartedAt, b);

        var all = await store.FindAsync(filter, cancellationToken: ct);
        var now = DateTime.UtcNow;
        foreach (var i in all.Where(i => i.StoppedAt is null)) SlaClock.Evaluate(i, now);

        var closed = all.Where(i => i.SlaState is "Met" or "MissedClosed").ToList();
        var defs = await definitions.FindAsync(definitions.Scope(clientId), cancellationToken: ct);

        return Results.Ok(new
        {
            definitions = defs.Count,
            definitionsExpiringIn30Days = defs.Count(d => d.ExpiresOn is { } e && e >= now && e <= now.AddDays(30)),
            instances = all.Count,
            running = all.Count(i => i.StoppedAt is null && i.SlaState != "Excluded"),
            warningNow = all.Count(i => i.StoppedAt is null && i.SlaState == "Warning"),
            breachedNow = all.Count(i => i.StoppedAt is null && i.SlaState == "Breached"),
            met = closed.Count(i => i.SlaState == "Met"),
            missed = closed.Count(i => i.SlaState == "MissedClosed"),
            excluded = all.Count(i => i.SlaState == "Excluded"),
            overallCompliance = closed.Count == 0 ? (double?)null : Math.Round(100.0 * closed.Count(i => i.SlaState == "Met") / closed.Count, 1),
            byType = WipSlaTypes.All.Select(t =>
            {
                var c = closed.Where(i => i.SlaType == t).ToList();
                return new
                {
                    type = t,
                    running = all.Count(i => i.SlaType == t && i.StoppedAt is null),
                    breachedNow = all.Count(i => i.SlaType == t && i.StoppedAt is null && i.SlaState == "Breached"),
                    closed = c.Count,
                    compliance = c.Count == 0 ? (double?)null : Math.Round(100.0 * c.Count(i => i.SlaState == "Met") / c.Count, 1),
                    averageBreachMinutes = c.Where(i => i.BreachMinutes > 0).Select(i => i.BreachMinutes).DefaultIfEmpty().Average()
                };
            })
        });
    }

    private static async Task<IResult> EvaluateAsync(WipMonitorService monitor, ICurrentUserAccessor user, CancellationToken ct) =>
        Results.Ok(new { updated = await monitor.EvaluateSlaAsync(user.GetCurrentUser()?.ClientId, DateTime.UtcNow, ct) });

    private static async Task<IResult> ExcludeAsync(string id, SlaExcludeRequest request, IWipStore<SlaInstance> store, ICurrentUserAccessor user, CancellationToken ct)
    {
        if (OperationText.Clean(request.Reason) is not { } reason) return Results.ValidationProblem(new Dictionary<string, string[]> { ["Reason"] = ["Give an exclusion reason."] });

        var sla = await store.GetScopedAsync(id, user.GetCurrentUser()?.ClientId, ct);
        if (sla is null) return Results.NotFound();

        sla.SlaState = "Excluded";
        sla.Status = "Excluded";
        sla.ExclusionReason = reason;
        sla.UpdatedBy = user.GetCurrentUser()?.UserName;
        sla.UpdatedAt = DateTime.UtcNow;
        await store.UpdateAsync(sla.Id, sla, ct);
        return Results.Ok(sla);
    }

    // ------------------------------------------------------------------ KPI

    private static async Task<IResult> ValuesAsync(WipKpiCalculator calculator, ICurrentUserAccessor user, CancellationToken ct, DateTime? from = null, DateTime? to = null)
    {
        var end = to ?? DateTime.UtcNow;
        var start = from ?? end.AddDays(-30);
        return Results.Ok(new { from = start, to = end, values = await calculator.ComputeAsync(user.GetCurrentUser()?.ClientId, start, end, ct) });
    }

    /// <summary>
    /// Composite performance score over the KPI Configuration screen's System KPIs (those with a metric key). Each KPI's
    /// calculated value is posted as a KPI reading (source System) — rated green / amber / red against its target, and
    /// raising an alert when red — then normalized to 0–100 (KpiMath.Score: value ÷ target, inverted for lower-is-better,
    /// capped at 100) and weight-averaged (weight null = 1). KPIs without data are skipped and reported, never scored 0.
    /// </summary>
    private static async Task<IResult> ScoreAsync(
        WipKpiCalculator calculator, IKpiMasterRepository kpis, IKpiReadingRepository readings, IAlertMasterRepository alerts,
        IAlertChannelSettingsRepository channels, ICurrentUserAccessor user, CancellationToken ct,
        DateTime? from = null, DateTime? to = null, bool post = true)
    {
        var me = user.GetCurrentUser();
        var clientId = me?.ClientId;
        var end = to ?? DateTime.UtcNow;
        var start = from ?? end.AddDays(-30);
        var values = (await calculator.ComputeAsync(clientId, start, end, ct)).ToDictionary(v => v.Key);
        var all = (await kpis.GetAllForClientAsync(clientId, null, ct)).Where(k => !k.IsDeleted).ToList();
        var defs = all.Where(k => k.MetricKey is not null && KpiStatuses.Of(k.Status) == KpiStatuses.Active).ToList();

        var rows = new List<object>();
        double weighted = 0, weights = 0;

        foreach (var d in defs)
        {
            values.TryGetValue(d.MetricKey!, out var v);
            var lower = KpiDefaults.IsLowerBetter(d);

            if (v?.Value is not { } value || v.SampleSize < 1)
            {
                rows.Add(new { d.Id, d.KpiId, d.KpiName, d.MetricKey, value = (double?)null, target = d.ThresholdGreen, weight = d.Weight ?? 1, score = (double?)null, performance = KpiPerformance.NoData, status = "No data → skipped" });
                continue;
            }

            string? readingId = null;
            if (post)
            {
                var reading = await KpiMasterEndpoints.PostReadingAsync(d, value, end > DateTime.UtcNow ? DateTime.UtcNow : end, "System",
                    $"{v.Name}, {start:yyyy-MM-dd} – {end:yyyy-MM-dd} (n = {v.SampleSize})", me?.UserName ?? "system", kpis, readings, alerts, channels, ct);
                readingId = reading.Id;
            }

            var score = KpiMath.Score(value, d.ThresholdGreen, lower);
            var weight = d.Weight is > 0 ? d.Weight.Value : 1;

            if (score is { } sc)
            {
                weighted += Math.Max(0, sc) * weight;
                weights += weight;
            }

            rows.Add(new
            {
                d.Id, d.KpiId, d.KpiName, d.MetricKey, value = Math.Round(value, 2), target = d.ThresholdGreen, weight, higherIsBetter = !lower,
                score = score is { } x ? Math.Round(x, 1) : (double?)null,
                performance = KpiMath.PerformanceOf(value, d.ThresholdGreen, d.ThresholdAmber, lower),
                sampleSize = v.SampleSize,
                readingId,
                status = "Calculated"
            });
        }

        return Results.Ok(new
        {
            from = start,
            to = end,
            overallScore = weights > 0 ? Math.Round(weighted / weights, 1) : (double?)null,
            method = "Σ(weight × normalized score) ÷ Σ(weight); normalized score = min(100, value ÷ target × 100), inverted for lower-is-better KPIs",
            kpisScored = rows.Count,
            kpisWithoutMetricKey = all.Count(k => k.MetricKey is null),
            kpis = rows
        });
    }

    /// <summary>Links a KPI (KPI Configuration screen) to a WIP metric so the engine calculates it; clears the link with an empty key.</summary>
    private static async Task<IResult> KpiDefinitionAsync(string id, WipKpiDefinitionRequest r, IKpiMasterRepository store, ICurrentUserAccessor user, CancellationToken ct)
    {
        var me = user.GetCurrentUser();
        var def = await store.GetByIdAsync(id, ct);
        if (def is null || def.IsDeleted || (me?.ClientId is { } c && def.ClientId is not null && def.ClientId != c)) return Results.NotFound();

        var key = r.MetricKey?.Trim();
        var errors = new Dictionary<string, string[]>();
        if (!string.IsNullOrEmpty(key) && WipKpiLibrary.Catalogue.All(x => x.Key != key)) errors["MetricKey"] = ["Unknown metric key; see /api/wip-kpis/library."];
        if (r.Weight is < 0) errors["Weight"] = ["Weight cannot be negative."];
        if (r.DataSource is { } ds && !KpiDefaults.DataSources.Contains(ds.Trim(), StringComparer.OrdinalIgnoreCase)) errors["DataSource"] = [$"Data source must be one of: {string.Join(", ", KpiDefaults.DataSources)}."];
        if (errors.Count > 0) return Results.ValidationProblem(errors);

        if (key is not null)
        {
            def.MetricKey = key.Length == 0 ? null : key;
            var library = WipKpiLibrary.Catalogue.FirstOrDefault(x => x.Key == key);
            if (library is not null)
            {
                def.DataSource = "System";
                def.Unit ??= library.Unit;
            }
            else
            {
                def.DataSource = "Manual";
            }
        }

        if (r.DataSource is { } source) def.DataSource = KpiDefaults.DataSources.First(x => string.Equals(x, source.Trim(), StringComparison.OrdinalIgnoreCase));
        def.Weight = r.Weight ?? def.Weight;
        def.UpdatedBy = me?.UserName;
        def.UpdatedAt = DateTime.UtcNow;
        await store.UpdateAsync(def.Id, def, ct);

        return Results.Ok(new { def.Id, def.KpiId, def.KpiName, def.MetricKey, def.Weight, def.DataSource, def.Unit, def.Direction, target = def.ThresholdGreen });
    }

    // ------------------------------------------------------------------ alerts

    private static readonly object[] WipAlertRules =
    [
        new { rule = "Job overdue", trigger = "Job Order / SLA", implementedBy = "Schedule health + JobCompletion SLA instance (Breached)" },
        new { rule = "Job not started", trigger = "Scheduler", implementedBy = "Schedule health At Risk / Overdue on released orders" },
        new { rule = "Stage execution delayed", trigger = "Workflow engine", implementedBy = "Stage SLA instance + monitor dwell check" },
        new { rule = "Excessive WIP dwell time", trigger = "IoT & Tracking", implementedBy = "WIP monitor (stage MaxDwell, station MaxDwell) → Issue" },
        new { rule = "Incorrect station movement", trigger = "Routing + IoT", implementedBy = "Device ZoneEnter / scan at off-route station → RoutingException + Issue" },
        new { rule = "Missing WIP item", trigger = "Tracking engine", implementedBy = "ItemMissing device event → Issue" },
        new { rule = "Unauthorized item transfer", trigger = "Asset linking", implementedBy = "Second active carrier link refused (unique index) – 409" },
        new { rule = "Material shortage", trigger = "Inventory", implementedBy = "Operator / manual issue with MaterialShortageItem (Inventory API pending)" },
        new { rule = "Resource unavailable", trigger = "Resource Management", implementedBy = "Allocation refused: leave / maintenance / certification / conflict" },
        new { rule = "Production target not achieved", trigger = "Production / Output", implementedBy = "KPI production_attainment_pct vs target (KPI score band)" },
        new { rule = "Quality failure", trigger = "Inspection", implementedBy = "Stage fail / TestFail → rework route, Hold or Scrap" },
        new { rule = "Permit expired", trigger = "Permit Management", implementedBy = "WIP monitor permit check → Critical issue + job On Hold" },
        new { rule = "Traceability incomplete", trigger = "Traceability", implementedBy = "/api/traceability/completeness exceptions" },
        new { rule = "Work center capacity exceeded", trigger = "Operational Locations", implementedBy = "/api/live-wip/stations overCapacity flag" }
    ];

    /// <summary>WIP view over the alert sources: automatic issues, warning / breached SLAs and recent routing exceptions.</summary>
    private static async Task<IResult> FeedAsync(IWipStore<IssueMaster> issues, IWipStore<SlaInstance> sla, IWipStore<JobExecutionEvent> events,
        ICurrentUserAccessor user, CancellationToken ct, int hours = 24)
    {
        var clientId = user.GetCurrentUser()?.ClientId;
        var since = DateTime.UtcNow.AddHours(-Math.Clamp(hours, 1, 24 * 30));

        var auto = await issues.FindAsync(issues.Scope(clientId) & issues.Filter.Ne(x => x.IssueSource, null) & issues.Filter.Ne(x => x.IssueSource, "Manual")
            & issues.Filter.Gte(x => x.DetectedAt, since), Builders<IssueMaster>.Sort.Descending(x => x.DetectedAt), limit: 500, cancellationToken: ct);
        var slas = await sla.FindAsync(sla.Scope(clientId) & sla.Filter.In(x => x.SlaState, ["Warning", "Breached"]) & sla.Filter.Eq(x => x.StoppedAt, null), limit: 500, cancellationToken: ct);
        var routing = await events.FindAsync(events.Scope(clientId) & events.Filter.Eq(x => x.EventType, ExecutionEventTypes.RoutingException) & events.Filter.Gte(x => x.EventTime, since),
            Builders<JobExecutionEvent>.Sort.Descending(x => x.EventTime), limit: 500, cancellationToken: ct);

        var feed = auto.Select(i => new { kind = "Issue", id = i.Id, reference = (string?)i.IssueId, title = (string?)(i.Title ?? i.Description), category = i.IssueSource, severity = i.Severity, related = i.JobId, location = i.StationId ?? i.LocationId, time = i.DetectedAt ?? i.CreatedAt, status = i.Status })
            .Concat(slas.Select(s => new { kind = "SLA", id = s.Id, reference = s.SlaName, title = (string?)$"{s.SlaType} SLA {s.SlaState} ({s.ElapsedMinutes:0}/{s.TargetMinutes:0} min)", category = (string?)"SLA", severity = (string?)(s.SlaState == "Breached" ? "High" : "Medium"), related = s.JobOrderNo, location = s.SubjectRef, time = (DateTime?)s.StartedAt, status = (string?)s.SlaState }))
            .Concat(routing.Select(e => new { kind = "Routing", id = e.Id, reference = (string?)e.JobOrderNo, title = (string?)e.Remarks, category = (string?)"Routing", severity = (string?)"High", related = e.JobOrderNo, location = e.StationId, time = (DateTime?)e.EventTime, status = (string?)"Raised" }))
            .OrderByDescending(x => x.time)
            .ToList();

        return Results.Ok(new
        {
            since,
            total = feed.Count,
            bySeverity = feed.GroupBy(x => x.severity ?? "Unknown").ToDictionary(g => g.Key, g => g.Count()),
            byKind = feed.GroupBy(x => x.kind).ToDictionary(g => g.Key, g => g.Count()),
            items = feed
        });
    }
}

// ============================================================================================
// KPI library
// ============================================================================================

public sealed record WipKpiDefinition(string Key, string Name, string Unit, bool HigherIsBetter, string DataSource, string Formula);

public static class WipKpiLibrary
{
    public static readonly IReadOnlyList<WipKpiDefinition> Catalogue =
    [
        new("active_wip_qty", "Active WIP quantity", "units", false, "WIP Item Register", "Σ quantity of active WIP items (snapshot)"),
        new("jobs_on_time_pct", "Jobs completed on time", "%", true, "Job Order", "Completed with actual end ≤ due ÷ completed"),
        new("job_completion_rate_pct", "Job completion rate", "%", true, "Job Order", "Completed ÷ due in period"),
        new("avg_job_cycle_minutes", "Average job cycle time", "min", false, "Progress Log", "Avg(actual end − actual start) of completed jobs"),
        new("avg_stage_cycle_minutes", "Average stage cycle time", "min", false, "Stage execution", "Avg(stage end − stage start)"),
        new("avg_wip_dwell_minutes", "WIP dwell time", "min", false, "Stage execution / IoT", "Avg(stage end − arrival)"),
        new("avg_queue_wait_minutes", "Queue waiting time", "min", false, "Stage execution", "Avg(stage start − arrival)"),
        new("resource_utilization_pct", "Resource utilization", "%", true, "Resource allocations", "Productive hours ÷ available hours × 100"),
        new("material_variance_pct", "Material consumption variance", "%", false, "Material consumption", "(consumed − planned) ÷ planned × 100, absolute"),
        new("production_attainment_pct", "Production plan attainment", "%", true, "Production / Output", "Actual total ÷ planned × 100"),
        new("first_pass_yield_pct", "First Pass Yield", "%", true, "Production / Output", "First-pass good ÷ units entering × 100"),
        new("quality_yield_pct", "Quality yield", "%", true, "Production / Output", "Good ÷ total processed × 100"),
        new("reject_rate_pct", "Reject rate", "%", false, "Production / Output", "Rejected ÷ total processed × 100"),
        new("rework_rate_pct", "Rework rate", "%", false, "Production / Output", "Rework ÷ total processed × 100"),
        new("oee_pct", "OEE", "%", true, "Machine telemetry / MES", "Availability × Performance × Quality (only with machine data)"),
        new("sla_compliance_pct", "SLA compliance", "%", true, "SLA instances", "Met ÷ (met + missed) closed instances"),
        new("traceability_completeness_pct", "Traceability completeness", "%", true, "Traceability", "Completed items with process + output trace ÷ completed items"),
        new("routing_compliance_pct", "Routing compliance", "%", true, "Workflow / IoT", "1 − routing exceptions ÷ stage arrivals"),
        new("avg_issue_resolution_minutes", "Average issue resolution time", "min", false, "Issues & Delays", "Avg(closed − detected)"),
        new("wip_aging_avg_hours", "WIP aging", "h", false, "WIP Item Register", "Avg age of active WIP items")
    ];
}

/// <summary>Computes the WIP KPI library over a period from the execution data.</summary>
public sealed class WipKpiCalculator
{
    private readonly IJobOrderRepository _orders;
    private readonly IWipStore<JobStageInstance> _stages;
    private readonly IWipStore<WipItem> _items;
    private readonly IWipStore<ResourceAllocation> _allocations;
    private readonly IWipStore<ResourceMaster> _resources;
    private readonly IWipStore<MaterialConsumption> _materials;
    private readonly IWipStore<ProductionOutput> _outputs;
    private readonly IWipStore<SlaInstance> _sla;
    private readonly IWipStore<TraceabilityEvent> _trace;
    private readonly IWipStore<JobExecutionEvent> _events;
    private readonly IWipStore<IssueMaster> _issues;

    public WipKpiCalculator(IJobOrderRepository orders, IWipStore<JobStageInstance> stages, IWipStore<WipItem> items, IWipStore<ResourceAllocation> allocations,
        IWipStore<ResourceMaster> resources, IWipStore<MaterialConsumption> materials, IWipStore<ProductionOutput> outputs, IWipStore<SlaInstance> sla,
        IWipStore<TraceabilityEvent> trace, IWipStore<JobExecutionEvent> events, IWipStore<IssueMaster> issues)
    {
        _orders = orders;
        _stages = stages;
        _items = items;
        _allocations = allocations;
        _resources = resources;
        _materials = materials;
        _outputs = outputs;
        _sla = sla;
        _trace = trace;
        _events = events;
        _issues = issues;
    }

    public async Task<List<KpiValue>> ComputeAsync(string? clientId, DateTime from, DateTime to, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var values = new List<KpiValue>();
        void Add(string key, double? value, int sample)
        {
            var d = WipKpiLibrary.Catalogue.First(c => c.Key == key);
            values.Add(new KpiValue(key, d.Name, value is null ? null : Math.Round(value.Value, 2), d.Unit, d.HigherIsBetter, sample, d.DataSource));
        }

        static double? Avg(IEnumerable<double> xs) { var l = xs.ToList(); return l.Count == 0 ? null : l.Average(); }
        static double? Pct(int n, int d) => d == 0 ? null : 100.0 * n / d;

        var active = await _items.FindAsync(_items.Scope(clientId) & _items.Filter.In(x => x.WipStatus, WipItemStatuses.Active), cancellationToken: ct);
        Add("active_wip_qty", active.Sum(i => i.Quantity), active.Count);
        Add("wip_aging_avg_hours", Avg(active.Where(i => i.CreatedAt is not null).Select(i => (now - i.CreatedAt!.Value).TotalHours)), active.Count);

        var orders = (await _orders.SearchAsync(new JobOrderQuery(clientId, null, null, null, null, null, null, null, null, null), 1, int.MaxValue, ct)).Items;
        var completed = orders.Where(o => o.ActualEndDate >= from && o.ActualEndDate < to && JobLifecycle.ToAnalyticsStatus(JobExecutionService.LifecycleOf(o)) == JobOrderStatuses.Completed).ToList();
        var due = orders.Where(o => o.PlannedEndDate >= from && o.PlannedEndDate < to && JobExecutionService.LifecycleOf(o) != JobLifecycle.Cancelled).ToList();
        Add("jobs_on_time_pct", Pct(completed.Count(o => o.PlannedEndDate is null || o.ActualEndDate <= o.PlannedEndDate), completed.Count), completed.Count);
        Add("job_completion_rate_pct", Pct(due.Count(o => o.ActualEndDate is not null && o.ActualEndDate <= to), due.Count), due.Count);
        Add("avg_job_cycle_minutes", Avg(completed.Where(o => o.ActualStartDate is not null).Select(o => (o.ActualEndDate!.Value - o.ActualStartDate!.Value).TotalMinutes)), completed.Count);

        var stages = await _stages.FindAsync(_stages.Scope(clientId) & _stages.Filter.Gte(x => x.ActualEnd, from) & _stages.Filter.Lt(x => x.ActualEnd, to), cancellationToken: ct);
        var started = await _stages.FindAsync(_stages.Scope(clientId) & _stages.Filter.Gte(x => x.ActualStart, from) & _stages.Filter.Lt(x => x.ActualStart, to), cancellationToken: ct);
        Add("avg_stage_cycle_minutes", Avg(stages.Where(s => s.ActualStart is not null).Select(s => (s.ActualEnd!.Value - s.ActualStart!.Value).TotalMinutes)), stages.Count);
        Add("avg_wip_dwell_minutes", Avg(stages.Where(s => s.ArrivedAt is not null).Select(s => (s.ActualEnd!.Value - s.ArrivedAt!.Value).TotalMinutes)), stages.Count);
        Add("avg_queue_wait_minutes", Avg(started.Where(s => s.ArrivedAt is not null).Select(s => Math.Max(0, (s.ActualStart!.Value - s.ArrivedAt!.Value).TotalMinutes))), started.Count);

        var allocations = await _allocations.FindAsync(_allocations.Scope(clientId) & _allocations.Filter.Lt(x => x.PlannedStart, to) & _allocations.Filter.Gt(x => x.PlannedEnd, from)
            & _allocations.Filter.Ne(x => x.Status, AllocationStatuses.Cancelled), cancellationToken: ct);
        var resourceCount = (int)await _resources.CountAsync(_resources.Scope(clientId), ct);
        var available = resourceCount * 8 * Math.Max(1, (to - from).TotalDays);
        Add("resource_utilization_pct", available > 0 && allocations.Count > 0 ? 100 * allocations.Sum(a => a.ProductiveHours ?? 0) / available : null, allocations.Count);

        var lines = await _materials.FindAsync(_materials.Scope(clientId) & _materials.Filter.Gte(x => x.ConsumedOn, from) & _materials.Filter.Lt(x => x.ConsumedOn, to)
            & _materials.Filter.Ne(x => x.QuantityPlanned, null), cancellationToken: ct);
        var planned = lines.Sum(l => l.QuantityPlanned ?? 0);
        Add("material_variance_pct", planned > 0 ? 100 * Math.Abs(lines.Sum(l => (l.QuantityUsed ?? 0) + (l.QuantityScrap ?? 0)) - planned) / planned : null, lines.Count);

        var outputs = await _outputs.FindAsync(_outputs.Scope(clientId) & _outputs.Filter.Gte(x => x.CreatedAt, from) & _outputs.Filter.Lt(x => x.CreatedAt, to), cancellationToken: ct);
        var m = ProductionMetrics.Compute(outputs);
        Add("production_attainment_pct", m.ProductionAttainment, outputs.Count);
        Add("first_pass_yield_pct", m.FirstPassYield, outputs.Count(o => o.FirstPassQuantity is not null));
        Add("quality_yield_pct", m.QualityYield, outputs.Count);
        Add("reject_rate_pct", m.RejectRate, outputs.Count);
        Add("rework_rate_pct", m.ReworkRate, outputs.Count);
        Add("oee_pct", m.Oee, m.Oee is null ? 0 : outputs.Count(o => o.RunTimeMinutes is > 0));

        var closedSla = await _sla.FindAsync(_sla.Scope(clientId) & _sla.Filter.Gte(x => x.StoppedAt, from) & _sla.Filter.Lt(x => x.StoppedAt, to)
            & _sla.Filter.In(x => x.SlaState, ["Met", "MissedClosed"]), cancellationToken: ct);
        Add("sla_compliance_pct", Pct(closedSla.Count(s => s.SlaState == "Met"), closedSla.Count), closedSla.Count);

        var done = await _items.FindAsync(_items.Scope(clientId) & _items.Filter.Gte(x => x.CompletedAt, from) & _items.Filter.Lt(x => x.CompletedAt, to), cancellationToken: ct);
        var dims = (await _trace.FindAsync(_trace.Scope(clientId) & _trace.Filter.In(x => x.WipItemId, done.Select(i => i.Id)), cancellationToken: ct))
            .GroupBy(e => e.WipItemId!).ToDictionary(g => g.Key, g => g.Select(e => e.Dimension).ToHashSet());
        Add("traceability_completeness_pct", Pct(done.Count(i => dims.TryGetValue(i.Id, out var d) && d.Contains(TraceDimensions.Process) && d.Contains(TraceDimensions.Output)), done.Count), done.Count);

        var arrivals = await _events.CountAsync(_events.Scope(clientId) & _events.Filter.Eq(x => x.EventType, ExecutionEventTypes.StageArrived)
            & _events.Filter.Gte(x => x.EventTime, from) & _events.Filter.Lt(x => x.EventTime, to), ct);
        var exceptions = await _events.CountAsync(_events.Scope(clientId) & _events.Filter.Eq(x => x.EventType, ExecutionEventTypes.RoutingException)
            & _events.Filter.Gte(x => x.EventTime, from) & _events.Filter.Lt(x => x.EventTime, to), ct);
        Add("routing_compliance_pct", arrivals + exceptions == 0 ? null : 100.0 * arrivals / (arrivals + exceptions), (int)(arrivals + exceptions));

        var resolved = await _issues.FindAsync(_issues.Scope(clientId) & _issues.Filter.Gte(x => x.ClosedDate, from) & _issues.Filter.Lt(x => x.ClosedDate, to)
            & _issues.Filter.Ne(x => x.DetectedAt, null), cancellationToken: ct);
        Add("avg_issue_resolution_minutes", Avg(resolved.Select(i => (i.ClosedDate!.Value - i.DetectedAt!.Value).TotalMinutes)), resolved.Count);

        return values;
    }
}
