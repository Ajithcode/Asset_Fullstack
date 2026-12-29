using System.Globalization;
using A360.Wip.Api.Contracts;
using A360.Wip.Api.Endpoints;
using A360.Wip.Domain.Entities;
using A360.Wip.Repository.Repositories;
using A360.Wip.Repository.Repositories.Operations;
using MongoDB.Driver;

namespace A360.Wip.Api.Operations;

/// <summary>
/// Dashboard › WIP / Operations Overview, worked out from the WIP screens' own records:
/// <list type="bullet">
/// <item>jobs of the period = Job Orders created before its end and not completed / cancelled before its start, by their status now;</item>
/// <item>production, quality and OEE = the runs of Production / Output, dated and calculated as on that screen;</item>
/// <item>utilization = productive ÷ available hours, as /api/resource-allocations/utilization.</item>
/// </list>
/// A figure without data is null, never 0 or an assumed value.
/// </summary>
public sealed class WipDashboardService(
    IWipStore<JobOrder> orders,
    IWipStore<JobStageInstance> stages,
    IWipStore<JobExecutionEvent> events,
    IWipStore<ResourceMaster> resources,
    IWipStore<ResourceAllocation> allocations,
    IWipStore<ProductionOutput> outputs,
    IWipStore<ReworkOrder> reworks,
    IProductionRecordRepository production)
{
    public const string Delayed = "Delayed";
    private const int WidgetRows = 5;
    private const int UpcomingDays = 7;
    private const double OverUtilized = 90;

    /// <summary>The Resource Utilization bars, in the widget's order.</summary>
    private static readonly (string Name, string Type)[] ResourceGroups =
        [("Machines", ResourceTypes.Equipment), ("Technicians", ResourceTypes.Person), ("Workstations", ResourceTypes.Facility), ("Tools & Fixtures", ResourceTypes.Tool)];

    public async Task<WipDashboardResponse> GetAsync(string? clientId, WipDashboardScope scope, WipDashboardPeriod period, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var jobs = await JobsAsync(clientId, scope, ct);
        var current = jobs.Where(j => InPeriod(j, period)).ToList();
        var open = jobs.Where(IsOpen).ToList();

        var runs = await RunsAsync(clientId, scope, jobs, ct);
        var runsNow = runs.Where(r => period.Contains(DateOf(r))).ToList();
        var runsBefore = runs.Where(r => period.Previous.Contains(DateOf(r))).ToList();
        var usage = await UsageAsync(clientId, scope, period, now, ct);

        return new WipDashboardResponse(
            period.From,
            period.To,
            now,
            await CardsAsync(clientId, jobs, current, period, now, ct),
            new WipDashboardStatusWidget(current.Count,
                new[] { JobOrderStatuses.Completed, JobOrderStatuses.InProgress, JobOrderStatuses.OnHold, JobOrderStatuses.NotStarted, JobOrderStatuses.Cancelled }
                    .Select(s => (Name: s, Count: current.Count(j => StatusOf(j) == s)))
                    .Select(s => new WipDashboardSlice(s.Name, s.Count, Percent(s.Count, current.Count) ?? 0)).ToList()),
            Output(runsNow, period),
            Utilization(usage),
            await StagesAsync(clientId, open, ct),
            ActiveJobs(jobs, now).Take(WidgetRows).ToList(),
            await QualityAsync(clientId, scope, jobs, runsNow, period, ct),
            OperationalKpis(jobs, runsNow, runsBefore, period, now),
            AtRiskJobs(jobs, now).Take(WidgetRows).ToList(),
            await AlertsAsync(clientId, scope, jobs, current, open, usage, now, ct));
    }

    /// <summary>Job Progress by Product / Order: every job being worked on.</summary>
    public async Task<List<WipDashboardJob>> ActiveJobsAsync(string? clientId, WipDashboardScope scope, CancellationToken ct) =>
        ActiveJobs(await JobsAsync(clientId, scope, ct), DateTime.UtcNow).ToList();

    /// <summary>Upcoming / At-Risk Jobs: open jobs that are overdue, due within 7 days, or not expected to finish by their due date.</summary>
    public async Task<List<WipDashboardJob>> AtRiskJobsAsync(string? clientId, WipDashboardScope scope, CancellationToken ct) =>
        AtRiskJobs(await JobsAsync(clientId, scope, ct), DateTime.UtcNow).ToList();

    // ------------------------------------------------------------------ data

    /// <summary>All the client's job orders in scope, without the template snapshots the dashboard does not use.</summary>
    private async Task<List<JobOrder>> JobsAsync(string? clientId, WipDashboardScope scope, CancellationToken ct)
    {
        var light = Builders<JobOrder>.Projection
            .Exclude(x => x.Tasks).Exclude(x => x.Resources).Exclude(x => x.Materials).Exclude(x => x.Permits)
            .Exclude(x => x.Description).Exclude(x => x.Remarks);
        var all = await orders.Collection.Find(orders.Scope(clientId)).Project<JobOrder>(light).ToListAsync(ct);
        return all.Where(scope.Covers).ToList();
    }

    private async Task<List<ProductionRecord>> RunsAsync(string? clientId, WipDashboardScope scope, List<JobOrder> jobs, CancellationToken ct)
    {
        var ofJobs = JobFilter(scope, jobs);
        return (await production.GetAllForClientAsync(clientId, null, ct))
            .Where(r => ProductionMath.StoredStatus(r) != ProductionStatuses.Cancelled && ofJobs(r.JobId, r.JobOrderNo))
            .ToList();
    }

    /// <summary>Whether a record's job is in scope; with no organization or site chosen every record is, also one without a job.</summary>
    private static Func<string?, string?, bool> JobFilter(WipDashboardScope scope, List<JobOrder> jobs)
    {
        if (scope.IsEverything) return (_, _) => true;
        var ids = jobs.Select(j => j.Id).ToHashSet();
        var numbers = jobs.Select(j => j.JobOrderNo).Where(n => n is not null).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return (id, no) => (id is not null && ids.Contains(id)) || (no is not null && numbers.Contains(no));
    }

    // ------------------------------------------------------------------ jobs

    private static string StatusOf(JobOrder job) => JobOrderText.StatusOf(job);

    private static bool IsOpen(JobOrder job) => !JobOrderStatuses.Closed.Contains(StatusOf(job));

    private static bool IsActive(JobOrder job) => StatusOf(job) is JobOrderStatuses.InProgress or JobOrderStatuses.OnHold;

    /// <summary>When a completed or cancelled job left the shop floor; null while it is open.</summary>
    private static DateTime? ClosedAt(JobOrder job) => StatusOf(job) switch
    {
        JobOrderStatuses.Completed => job.ActualEndDate ?? job.ClosedAt ?? job.UpdatedAt ?? job.CreatedAt ?? DateTime.MinValue,
        JobOrderStatuses.Cancelled => job.StatusHistory.LastOrDefault(h => h.Status == JobLifecycle.Cancelled)?.ChangedAt ?? job.UpdatedAt ?? job.CreatedAt ?? DateTime.MinValue,
        _ => null
    };

    private static bool InPeriod(JobOrder job, WipDashboardPeriod period) =>
        (job.CreatedAt is not { } created || created < period.To) && (ClosedAt(job) is not { } closed || closed >= period.From);

    /// <summary>Whether the job was being worked on at that moment.</summary>
    private static bool ActiveAt(JobOrder job, DateTime at) => job.ActualStartDate < at && (ClosedAt(job) is not { } closed || closed >= at);

    private static List<JobOrder> CompletedIn(List<JobOrder> jobs, WipDashboardPeriod period) =>
        jobs.Where(j => StatusOf(j) == JobOrderStatuses.Completed && period.Contains(j.ActualEndDate)).ToList();

    private async Task<WipDashboardCards> CardsAsync(string? clientId, List<JobOrder> jobs, List<JobOrder> current, WipDashboardPeriod period, DateTime now, CancellationToken ct)
    {
        WipDashboardKpi Share(int count, bool higherIsBetter = true) => new(count, "jobs", Percent(count, current.Count), HigherIsBetter: higherIsBetter);
        double? OnTime(WipDashboardPeriod p)
        {
            var done = CompletedIn(jobs, p);
            return Percent(done.Count(j => j.PlannedEndDate is null || j.ActualEndDate <= j.PlannedEndDate), done.Count);
        }

        var before = jobs.Count(j => InPeriod(j, period.Previous));
        var progress = Average(current.Where(IsActive).Select(j => j.ProgressPercentage));

        return new WipDashboardCards(
            new WipDashboardKpi(current.Count, "jobs", null, Change(current.Count, before), "%"),
            Share(current.Count(IsActive)),
            Share(current.Count(j => StatusOf(j) == JobOrderStatuses.Completed)),
            Share(current.Count(j => JobOrderText.IsOverdue(j, now)), higherIsBetter: false),
            Points(progress, await ProgressAtAsync(clientId, jobs, period.From, ct)),
            Points(OnTime(period), OnTime(period.Previous)));
    }

    /// <summary>Average progress, at that moment, of the jobs then being worked on, from their recorded progress changes.</summary>
    private async Task<double?> ProgressAtAsync(string? clientId, List<JobOrder> jobs, DateTime at, CancellationToken ct)
    {
        var ids = jobs.Where(j => ActiveAt(j, at)).Select(j => j.Id).ToList();
        if (ids.Count == 0) return null;

        var f = events.Filter;
        var changes = await events.FindAsync(
            events.Scope(clientId) & f.In(x => x.JobOrderId, ids) & f.Lt(x => x.EventTime, at) & f.Ne(x => x.NewProgress, null)
            & f.In(x => x.EventType, [ExecutionEventTypes.ProgressUpdated, ExecutionEventTypes.ProgressOverride]), cancellationToken: ct);
        return Average(changes.GroupBy(e => e.JobOrderId).Select(g => g.MaxBy(e => e.EventTime)!.NewProgress!.Value));
    }

    private static IEnumerable<WipDashboardJob> ActiveJobs(List<JobOrder> jobs, DateTime now) =>
        ByDueDate(jobs.Where(IsActive)).Select(j => Row(j, now));

    private static IEnumerable<WipDashboardJob> AtRiskJobs(List<JobOrder> jobs, DateTime now) =>
        ByDueDate(jobs.Where(j => IsOpen(j) && j.PlannedEndDate is { } due
            && (due <= now.AddDays(UpcomingDays) || JobExecutionService.HealthOf(j, now) == ScheduleHealth.AtRisk))).Select(j => Row(j, now));

    /// <summary>Earliest due date first (none last), then the higher priority.</summary>
    private static IEnumerable<JobOrder> ByDueDate(IEnumerable<JobOrder> jobs) => jobs
        .OrderBy(j => j.PlannedEndDate ?? DateTime.MaxValue)
        .ThenByDescending(j => Array.IndexOf(JobTemplatePriorities.All, JobTemplatePriorities.Normalize(j.Priority)))
        .ThenBy(j => j.JobOrderNo, StringComparer.OrdinalIgnoreCase);

    private static WipDashboardJob Row(JobOrder job, DateTime now) => new(
        job.Id,
        job.JobOrderNo,
        job.JobName,
        WipScreenSupport.Clean(job.ProductName) ?? job.JobName,
        job.CurrentStageName,
        Math.Round(job.ProgressPercentage, 1),
        JobOrderText.IsOverdue(job, now) ? Delayed : StatusOf(job),
        JobTemplatePriorities.Normalize(job.Priority) ?? "Medium",
        job.PlannedEndDate,
        JobExecutionService.HealthOf(job, now));

    /// <summary>Open jobs by the stage they are at, in process order; those not started come first.</summary>
    private async Task<List<WipDashboardStage>> StagesAsync(string? clientId, List<JobOrder> open, CancellationToken ct)
    {
        const string none = "No Stage";
        string StageOf(JobOrder j) => StatusOf(j) == JobOrderStatuses.NotStarted ? JobOrderStatuses.NotStarted : WipScreenSupport.Clean(j.CurrentStageName) ?? none;

        var ids = open.Select(j => j.Id).ToList();
        var sequence = (await stages.FindAsync(stages.Scope(clientId) & stages.Filter.In(x => x.JobOrderId, ids), cancellationToken: ct))
            .Where(s => !string.IsNullOrWhiteSpace(s.StageName))
            .GroupBy(s => s.StageName.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Average(s => s.Sequence), StringComparer.OrdinalIgnoreCase);

        return open.GroupBy(StageOf, StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g.Key == JobOrderStatuses.NotStarted ? 0 : g.Key == none ? 2 : 1)
            .ThenBy(g => sequence.TryGetValue(g.Key, out var at) ? at : g.Min(j => j.CurrentStageNo) ?? int.MaxValue)
            .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .Select(g => new WipDashboardStage(g.Key, g.Count()))
            .ToList();
    }

    // ------------------------------------------------------------------ production & quality

    /// <summary>The date the Production / Output screen filters a run by.</summary>
    private static DateTime? DateOf(ProductionRecord run) => run.StartedAt ?? run.PlannedStart ?? run.CreatedAt;

    private static WipDashboardOutputWidget Output(List<ProductionRecord> runs, WipDashboardPeriod period)
    {
        var days = period.Length.TotalDays;
        var interval = days <= 14 ? "Day" : days <= 120 ? "Week" : "Month";
        var points = new List<WipDashboardOutputPoint>();

        for (var from = period.From; from < period.To;)
        {
            var next = interval switch
            {
                "Day" => from.AddDays(1),
                "Week" => from.AddDays(7),
                _ => new DateTime(from.Year, from.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddMonths(1)
            };
            var bucket = new WipDashboardPeriod(from, next < period.To ? next : period.To);
            var mine = runs.Where(r => bucket.Contains(DateOf(r))).ToList();
            var label = interval switch
            {
                "Day" => from.ToString("dd MMM", CultureInfo.InvariantCulture),
                "Week" => $"W{points.Count + 1}",
                _ => from.ToString("MMM yyyy", CultureInfo.InvariantCulture)
            };
            points.Add(new WipDashboardOutputPoint(label, bucket.From, bucket.To, mine.Sum(r => r.ActualQty), mine.Sum(r => r.PlannedQty),
                Percent(mine.Sum(r => r.ActualQty), mine.Sum(r => r.PlannedQty))));
            from = bucket.To;
        }

        var actual = runs.Sum(r => r.ActualQty);
        var target = runs.Sum(r => r.PlannedQty);
        return new WipDashboardOutputWidget(interval, actual, target, Percent(actual, target), points);
    }

    /// <summary>Passed and rejected units of the runs; reworked units are only on the shop-floor postings, and are not in a run's quantities.</summary>
    private async Task<WipDashboardQualityWidget> QualityAsync(string? clientId, WipDashboardScope scope, List<JobOrder> jobs, List<ProductionRecord> runs, WipDashboardPeriod period, CancellationToken ct)
    {
        var f = outputs.Filter;
        var ofJobs = JobFilter(scope, jobs);
        var postings = await outputs.FindAsync(outputs.Scope(clientId) & f.Gt(x => x.ReworkQuantity, 0) & f.Gte(x => x.CreatedAt, period.From) & f.Lt(x => x.CreatedAt, period.To), cancellationToken: ct);

        var passed = runs.Sum(Good);
        var rework = postings.Where(o => ofJobs(o.JobOrderId, o.JobOrderNo)).Sum(o => o.ReworkQuantity);
        var rejected = runs.Sum(r => r.RejectQty);
        var total = passed + rework + rejected;

        return new WipDashboardQualityWidget(Percent(passed, total), total,
        [
            new WipDashboardQuality("Passed", passed, Percent(passed, total)),
            new WipDashboardQuality("Rework", rework, Percent(rework, total)),
            new WipDashboardQuality("Rejected", rejected, Percent(rejected, total))
        ]);
    }

    private static double Good(ProductionRecord run) => Math.Max(0, run.ActualQty - run.RejectQty);

    private static WipDashboardOperationalKpis OperationalKpis(List<JobOrder> jobs, List<ProductionRecord> runs, List<ProductionRecord> runsBefore, WipDashboardPeriod period, DateTime now)
    {
        double? Cycle(WipDashboardPeriod p) => Average(CompletedIn(jobs, p).Where(j => j.ActualStartDate <= j.ActualEndDate).Select(j => (j.ActualEndDate!.Value - j.ActualStartDate!.Value).TotalHours));
        double? Oee(List<ProductionRecord> rows) => Average(rows.Select(r => ProductionMath.Of(r, now).Oee).OfType<double>());

        double? units = runs.Count == 0 ? null : runs.Sum(Good);
        double? unitsBefore = runsBefore.Count == 0 ? null : runsBefore.Sum(Good);
        var cycle = Cycle(period);
        var aging = Average(jobs.Where(j => IsActive(j) && (j.ActualStartDate ?? j.CreatedAt) is not null).Select(j => (now - (j.ActualStartDate ?? j.CreatedAt)!.Value).TotalDays));
        var agingBefore = Average(jobs.Where(j => ActiveAt(j, period.From)).Select(j => (period.From - j.ActualStartDate!.Value).TotalDays));

        return new WipDashboardOperationalKpis(
            new WipDashboardKpi(units, "units", null, Change(units, unitsBefore), "%"),
            new WipDashboardKpi(Round(cycle), "hrs", null, Change(cycle, Cycle(period.Previous)), "%", false),
            new WipDashboardKpi(Round(aging), "days", null, Change(aging, agingBefore), "%", false),
            Points(Oee(runs), Oee(runsBefore)));
    }

    // ------------------------------------------------------------------ resources

    private sealed record Usage(string? Type, double Productive, double Available);

    /// <summary>Productive and available hours of each active resource, up to now.</summary>
    private async Task<List<Usage>> UsageAsync(string? clientId, WipDashboardScope scope, WipDashboardPeriod period, DateTime now, CancellationToken ct)
    {
        var end = period.To < now ? period.To : now;
        var days = Math.Max(1, (end - period.From).TotalDays);
        var f = allocations.Filter;
        var booked = (await allocations.FindAsync(allocations.Scope(clientId) & f.Ne(x => x.Status, AllocationStatuses.Cancelled)
            & f.Lt(x => x.PlannedStart, end) & f.Gt(x => x.PlannedEnd, period.From), cancellationToken: ct)).ToLookup(a => a.ResourceMasterId);

        double Worked(ResourceAllocation a)
        {
            if (a.ProductiveHours is { } hours) return hours;
            if (a.ActualStart is not { } start) return 0;
            var stop = a.ActualEnd ?? now;
            return Math.Max(0, ((stop < end ? stop : end) - (start > period.From ? start : period.From)).TotalHours - (a.IdleHours ?? 0));
        }

        return (await resources.FindAsync(resources.Scope(clientId), cancellationToken: ct))
            .Where(r => ResourceStatuses.Normalize(r.Status) != ResourceStatuses.Inactive && scope.Covers(r))
            .Select(r => new Usage(TypeOf(r), booked[r.Id].Sum(Worked), (r.AvailableHoursPerDay ?? 8) * days * Math.Max(1, r.Capacity ?? 1)))
            .ToList();
    }

    /// <summary>The resource's type; older records hold a category there (e.g. Technician), which tells the type.</summary>
    private static string? TypeOf(ResourceMaster resource) =>
        ResourceTypes.Normalize(resource.ResourceType)
        ?? ResourceTypes.Categories.FirstOrDefault(c => WipScreenSupport.OneOf(c.Value, resource.ResourceType) is not null).Key;

    private static List<WipDashboardUtilization> Utilization(List<Usage> usage) => ResourceGroups.Select(g =>
    {
        var mine = usage.Where(u => u.Type == g.Type).ToList();
        var productive = mine.Sum(u => u.Productive);
        var available = mine.Sum(u => u.Available);
        return new WipDashboardUtilization(g.Name, g.Type, mine.Count, Math.Round(productive, 1), Math.Round(available, 1), Percent(productive, available));
    }).ToList();

    // ------------------------------------------------------------------ alerts

    private async Task<List<WipDashboardAlert>> AlertsAsync(string? clientId, WipDashboardScope scope, List<JobOrder> jobs, List<JobOrder> current, List<JobOrder> open, List<Usage> usage, DateTime now, CancellationToken ct)
    {
        var ofJobs = JobFilter(scope, jobs);
        var waiting = (await reworks.FindAsync(reworks.Scope(clientId) & reworks.Filter.Eq(x => x.ReworkStatus, "Awaiting Re-inspection"), cancellationToken: ct))
            .Where(r => ofJobs(null, r.JobOrderNo)).Select(r => r.JobOrderNo ?? r.ReworkNo).Distinct(StringComparer.OrdinalIgnoreCase).Count();

        var delayed = current.Count(j => JobOrderText.IsOverdue(j, now));
        var onHold = current.Count(j => StatusOf(j) == JobOrderStatuses.OnHold);
        var atRisk = open.Count(j => j.PlannedEndDate <= now.AddDays(UpcomingDays) && JobExecutionService.HealthOf(j, now) == ScheduleHealth.AtRisk);
        var over = usage.Count(u => u.Available > 0 && 100 * u.Productive / u.Available > OverUtilized);

        static string Of(int count, string one, string many) => count == 1 ? one : many;

        return new List<WipDashboardAlert>
        {
            new("delayed", "High", delayed, $"{Of(delayed, "job is", "jobs are")} delayed ({(Percent(delayed, current.Count) ?? 0).ToString("0.#", CultureInfo.InvariantCulture)}% of total)"),
            new("on-hold", "Medium", onHold, $"{Of(onHold, "job is", "jobs are")} on hold (requires action)"),
            new("at-risk", "Medium", atRisk, $"{Of(atRisk, "job", "jobs")} at risk of missing target (next {UpcomingDays} days)"),
            new("over-utilized", "Medium", over, $"{Of(over, "resource is", "resources are")} over {OverUtilized}% utilization"),
            new("re-inspection", "Low", waiting, $"{Of(waiting, "job", "jobs")} due for quality re-inspection")
        }.Where(a => a.Count > 0).ToList();
    }

    // ------------------------------------------------------------------ math

    private static double? Round(double? value) => value is { } v ? Math.Round(v, 1) : null;

    private static double? Average(IEnumerable<double> values) => values.ToList() is { Count: > 0 } list ? list.Average() : null;

    private static double? Percent(double part, double whole) => whole > 0 ? Math.Round(100 * part / whole, 1) : null;

    private static double? Change(double? value, double? before) => value is { } v && before is > 0 ? Math.Round(100 * (v - before.Value) / before.Value, 1) : null;

    private static WipDashboardKpi Points(double? value, double? before) => new(Round(value), "%", null, Round(value - before), "pts");
}
