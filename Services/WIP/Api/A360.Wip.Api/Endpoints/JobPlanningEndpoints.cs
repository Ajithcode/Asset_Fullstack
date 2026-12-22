using A360.Repository.Activity;
using A360.Domain.Entities;
using A360.Security;
using A360.Wip.Domain.Entities;
using A360.Wip.Repository.Repositories.Operations;
using MongoDB.Driver;
using static A360.Wip.Api.Endpoints.WipScreenSupport;

namespace A360.Wip.Api.Endpoints;

public sealed record ScheduleJobRequest(
    string? JobOrderId,
    string? WorkCenterCode,
    DateTime? Start,
    double? DurationHours,
    List<string>? ResourceIds = null,
    string? PredecessorJobNo = null,
    string? PermitNo = null,
    string? Source = null,
    string? ExternalRef = null,
    string? Remarks = null);

public sealed record ShiftBarRequest(double? Hours);

public sealed record SaveResourceBlockRequest(string? ResourceId, DateTime? From, DateTime? To, string? Reason, string? Reference);

public sealed record WorkCenterCapacityRequest(double? HoursPerDay);

public sealed record PlanConflict(string Type, string Severity, string BarId, string JobOrderNo, string Message, string? OtherBarId = null, string? ResourceId = null);

public sealed record ScheduleBarRow(
    string Id, string BarNo, string JobOrderId, string JobOrderNo, string? JobName, string WorkCenterCode, string? WorkCenterName, DateTime Start, DateTime End,
    double DurationHours, string Status, IReadOnlyList<PlanResourceRef> Resources, string? PredecessorJobNo, string? PermitNo, string Source, string? ExternalRef,
    string? Remarks, int ConflictCount, IReadOnlyList<PlanConflict> Conflicts);

public sealed record PlanResourceRef(string Id, string Name, string Kind, string? Reference, string? Role);

/// <summary>
/// WIP / Operations › Job Planning &amp; Scheduling (/api/job-planning): job orders scheduled as bars on work centers,
/// with resource / asset reservations, finish-to-start dependencies, permit windows and conflict detection
/// (double-booked or unavailable resources, over-capacity days, predecessors not finished, permits not valid).
/// Scheduling a job also sets the job order's planned start and end.
/// </summary>
public static class JobPlanningEndpoints
{
    public const string Root = "/api/job-planning";
    public const string DefaultSource = "FE";
    public const double DefaultCapacity = 16;
    public static readonly string[] Sources = ["FE", "EXT"];
    public static readonly string[] BlockReasons = ["Leave", "Maintenance"];
    public static readonly string[] BarStatuses = ["Scheduled", "Not Started", "In Progress", "On Hold", "Blocked", "Completed", "Cancelled"];

    public static IEndpointRouteBuilder MapJobPlanningEndpoints(this IEndpointRouteBuilder routes)
    {
        var g = routes.MapGroup(Root).WithTags("JobPlanning");
        g.MapGet("/summary", SummaryAsync).WithName("GetJobPlanningSummary");
        g.MapGet("/form-options", FormOptionsAsync).WithName("GetJobPlanningFormOptions");
        g.MapGet("/schedule", ScheduleAsync).WithName("GetJobSchedule");
        g.MapGet("/conflicts", ConflictsAsync).WithName("GetJobScheduleConflicts");
        g.MapGet("/capacity", CapacityAsync).WithName("GetWorkCenterCapacity");
        g.MapGet("/reservations", ReservationsAsync).WithName("GetScheduleReservations");
        g.MapGet("/dependencies", DependenciesAsync).WithName("GetScheduleDependencies");
        g.MapGet("/unscheduled", UnscheduledAsync).WithName("GetUnscheduledJobs");

        g.MapGet("/bars/{id}", GetBarAsync).WithName("GetScheduleBar");
        g.MapPost("/bars", ScheduleJobAsync).WithName("ScheduleJob");
        g.MapPut("/bars/{id}", UpdateBarAsync).WithName("UpdateScheduleBar");
        g.MapPost("/bars/{id}/shift", ShiftBarAsync).WithName("ShiftScheduleBar");
        g.MapDelete("/bars/{id}", UnscheduleAsync).WithName("UnscheduleJob");

        g.MapGet("/resource-blocks", BlocksAsync).WithName("GetResourceBlocks");
        g.MapPost("/resource-blocks", CreateBlockAsync).WithName("CreateResourceBlock");
        g.MapPut("/resource-blocks/{id}", UpdateBlockAsync).WithName("UpdateResourceBlock");
        g.MapDelete("/resource-blocks/{id}", DeleteBlockAsync).WithName("DeleteResourceBlock");

        g.MapPut("/work-centers/{code}/capacity", SetCapacityAsync).WithName("SetWorkCenterCapacity");
        return routes;
    }

    // ------------------------------------------------------------------ plan model

    /// <summary>Everything the planning views are computed from, loaded once per request.</summary>
    private sealed class Plan
    {
        public required List<ScheduleBar> Bars { get; init; }
        public required Dictionary<string, JobOrder> Jobs { get; init; }
        public required List<WorkCenter> WorkCenters { get; init; }
        public required Dictionary<string, ResourceMaster> Resources { get; init; }
        public required List<ResourceBlock> Blocks { get; init; }
        public required List<PermitMaster> Permits { get; init; }
        public List<PlanConflict> Conflicts { get; } = [];

        public WorkCenter? Center(string code) => WorkCenters.FirstOrDefault(w => Same(w.WorkCenterCode, code));

        public double Capacity(string code) => Center(code)?.CapacityHoursPerDay is { } c && c > 0 ? c : DefaultCapacity;

        public JobOrder? Job(ScheduleBar bar) => Jobs.GetValueOrDefault(bar.JobOrderId);

        public string StatusOf(ScheduleBar bar, DateTime now)
        {
            var job = Job(bar);
            return JobOrderStatuses.Normalize(job?.Status) switch
            {
                JobOrderStatuses.Completed => "Completed",
                JobOrderStatuses.Cancelled => "Cancelled",
                JobOrderStatuses.OnHold => "On Hold",
                JobOrderStatuses.InProgress => "In Progress",
                _ when Same(job?.LifecycleStatus, "Blocked") => "Blocked",
                _ => bar.Start > now ? "Scheduled" : "Not Started"
            };
        }

        public bool Closed(ScheduleBar bar, DateTime now) => StatusOf(bar, now) is "Completed" or "Cancelled";

        public PlanResourceRef ResourceRef(string id) =>
            Resources.TryGetValue(id, out var r)
                ? new PlanResourceRef(r.Id, r.ResourceName, Kind(r), r.ResourceType == ResourceTypes.Person ? r.EmployeeId ?? r.ResourceId : r.AssetId ?? r.ResourceId, r.RoleSkill)
                : new PlanResourceRef(id, id, "Unknown", null, null);
    }

    private static string Kind(ResourceMaster r) => r.ResourceType == ResourceTypes.Person ? "Operator" : "Asset";

    private static DateTime End(ScheduleBar b) => b.Start.AddHours(b.DurationHours);

    private static bool Overlaps(DateTime aFrom, DateTime aTo, DateTime bFrom, DateTime bTo) => aFrom < bTo && bFrom < aTo;

    private static async Task<Plan> LoadAsync(IWipStore<ScheduleBar> bars, IWipStore<JobOrder> jobs, IWipStore<WorkCenter> centers, IWipStore<ResourceMaster> resources,
        IWipStore<ResourceBlock> blocks, IWipStore<PermitMaster> permits, ICurrentUserAccessor user, CancellationToken ct)
    {
        var barRows = await AllAsync(bars, user, ct);
        var jobIds = barRows.Select(b => b.JobOrderId).Distinct().ToList();
        var plan = new Plan
        {
            Bars = barRows,
            Jobs = (await jobs.FindAsync(jobs.Scope(Client(user)) & jobs.Filter.In(x => x.Id, jobIds), cancellationToken: ct)).ToDictionary(j => j.Id),
            WorkCenters = await AllAsync(centers, user, ct),
            Resources = (await AllAsync(resources, user, ct)).ToDictionary(r => r.Id),
            Blocks = await AllAsync(blocks, user, ct),
            Permits = await AllAsync(permits, user, ct)
        };
        Detect(plan, DateTime.UtcNow);
        return plan;
    }

    /// <summary>Finds every conflict of the plan (closed bars only count as predecessors).</summary>
    private static void Detect(Plan plan, DateTime now)
    {
        var open = plan.Bars.Where(b => !plan.Closed(b, now)).OrderBy(b => b.Start).ToList();

        // Resources: double-booked, or blocked by leave / maintenance.
        for (var i = 0; i < open.Count; i++)
        {
            var a = open[i];
            foreach (var rid in a.ResourceIds)
            {
                foreach (var b in open.Skip(i + 1).Where(b => b.ResourceIds.Contains(rid) && Overlaps(a.Start, End(a), b.Start, End(b))))
                {
                    var name = plan.ResourceRef(rid).Name;
                    plan.Conflicts.Add(new("Resource double-booked", "High", a.Id, a.JobOrderNo, $"{name} is reserved for both {a.JobOrderNo} and {b.JobOrderNo}.", b.Id, rid));
                    plan.Conflicts.Add(new("Resource double-booked", "High", b.Id, b.JobOrderNo, $"{name} is reserved for both {b.JobOrderNo} and {a.JobOrderNo}.", a.Id, rid));
                }

                foreach (var block in plan.Blocks.Where(x => x.ResourceId == rid && Overlaps(a.Start, End(a), x.From, x.To)))
                {
                    plan.Conflicts.Add(new("Resource unavailable", "High", a.Id, a.JobOrderNo,
                        $"{plan.ResourceRef(rid).Name} is on {block.Reason.ToLowerInvariant()} {block.From:dd-MMM HH:mm}–{block.To:dd-MMM HH:mm}{(block.Reference is null ? "" : $" ({block.Reference})")}.",
                        ResourceId: rid));
                }
            }

            // Finish-to-start predecessor.
            if (Clean(a.PredecessorJobNo) is { } predNo)
            {
                var pred = plan.Bars.FirstOrDefault(b => Same(b.JobOrderNo, predNo));
                if (pred is null)
                {
                    plan.Conflicts.Add(new("Predecessor not scheduled", "Medium", a.Id, a.JobOrderNo, $"Predecessor {predNo} is not scheduled."));
                }
                else if (plan.StatusOf(pred, now) != "Completed" && End(pred) > a.Start)
                {
                    plan.Conflicts.Add(new("Predecessor not finished", "High", a.Id, a.JobOrderNo,
                        $"{predNo} finishes {End(pred):dd-MMM HH:mm}, after {a.JobOrderNo} starts {a.Start:dd-MMM HH:mm}.", pred.Id));
                }
            }

            // Permit-to-work must cover the window.
            if (Clean(a.PermitNo) is { } permitNo)
            {
                var permit = plan.Permits.FirstOrDefault(p => Same(p.PermitId, permitNo));
                if (permit is null)
                    plan.Conflicts.Add(new("Permit not found", "High", a.Id, a.JobOrderNo, $"Permit {permitNo} does not exist."));
                else if (permit.ValidFrom is { } from && permit.ValidTo is { } to && (a.Start < from || End(a) > to))
                    plan.Conflicts.Add(new("Permit not valid", "High", a.Id, a.JobOrderNo,
                        $"Permit {permitNo} is valid {from:dd-MMM HH:mm}–{to:dd-MMM HH:mm}; the job runs {a.Start:dd-MMM HH:mm}–{End(a):dd-MMM HH:mm}."));
                else if (Same(permit.Status, "Closed") || Same(permit.Status, "Cancelled") || Same(permit.Status, "Suspended"))
                    plan.Conflicts.Add(new("Permit not valid", "High", a.Id, a.JobOrderNo, $"Permit {permitNo} is {permit.Status}."));
            }
        }

        // Work-center days loaded beyond capacity.
        foreach (var center in open.GroupBy(b => b.WorkCenterCode, StringComparer.OrdinalIgnoreCase))
        {
            var capacity = plan.Capacity(center.Key);
            var days = center.SelectMany(b => Days(b.Start, End(b))).Distinct();
            foreach (var day in days)
            {
                var load = center.Sum(b => HoursOn(b, day));
                if (load <= capacity + 1e-6) continue;
                foreach (var b in center.Where(b => HoursOn(b, day) > 0))
                {
                    plan.Conflicts.Add(new("Over capacity", "Medium", b.Id, b.JobOrderNo,
                        $"{center.Key} is loaded {R2(load)} h on {day:dd-MMM} against {capacity} h capacity."));
                }
            }
        }
    }

    private static IEnumerable<DateTime> Days(DateTime from, DateTime to)
    {
        for (var d = from.Date; d < to; d = d.AddDays(1)) yield return DateTime.SpecifyKind(d, DateTimeKind.Utc);
    }

    private static double HoursOn(ScheduleBar b, DateTime day)
    {
        var from = b.Start > day ? b.Start : day;
        var end = End(b);
        var to = end < day.AddDays(1) ? end : day.AddDays(1);
        return to > from ? (to - from).TotalHours : 0;
    }

    private static ScheduleBarRow Row(Plan plan, ScheduleBar b, DateTime now)
    {
        var conflicts = plan.Conflicts.Where(c => c.BarId == b.Id).ToList();
        return new ScheduleBarRow(b.Id, b.BarNo, b.JobOrderId, b.JobOrderNo, plan.Job(b)?.JobName ?? b.JobName, b.WorkCenterCode, plan.Center(b.WorkCenterCode)?.WorkCenterName,
            b.Start, End(b), b.DurationHours, plan.StatusOf(b, now), b.ResourceIds.Select(plan.ResourceRef).ToList(), b.PredecessorJobNo, b.PermitNo, b.Source,
            b.ExternalRef, b.Remarks, conflicts.Count, conflicts);
    }

    /// <summary>Window start (Monday of this week by default) and its length (7 days for Week, 1 for Day).</summary>
    private static (DateTime From, DateTime To) Window(DateTime? from, int? days, string? view)
    {
        var today = DateTime.UtcNow.Date;
        var start = from is { } f ? Utc(f).Date : today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        var length = days is > 0 and <= 62 ? days.Value : Same(view, "Day") ? 1 : 7;
        start = DateTime.SpecifyKind(start, DateTimeKind.Utc);
        return (start, start.AddDays(length));
    }

    // ------------------------------------------------------------------ views

    private static async Task<IResult> ScheduleAsync(IWipStore<ScheduleBar> bars, IWipStore<JobOrder> jobs, IWipStore<WorkCenter> centers, IWipStore<ResourceMaster> resources,
        IWipStore<ResourceBlock> blocks, IWipStore<PermitMaster> permits, ICurrentUserAccessor user, CancellationToken ct,
        DateTime? from = null, int? days = null, string? view = null, string? workCenter = null, string? status = null, string? search = null, bool conflictsOnly = false)
    {
        var plan = await LoadAsync(bars, jobs, centers, resources, blocks, permits, user, ct);
        var (start, end) = Window(from, days, view);
        var now = DateTime.UtcNow;
        var rows = plan.Bars
            .Where(b => Overlaps(b.Start, End(b), start, end))
            .Where(b => Clean(workCenter) is null || Same(b.WorkCenterCode, workCenter))
            .Select(b => Row(plan, b, now))
            .Where(r => Clean(status) is null || Same(status, "All") || Same(r.Status, status))
            .Where(r => !conflictsOnly || r.ConflictCount > 0)
            .Where(r => Matches(search, r.JobOrderNo, r.JobName, r.WorkCenterCode, r.BarNo, r.ExternalRef))
            .OrderBy(r => r.WorkCenterCode).ThenBy(r => r.Start)
            .ToList();

        return Results.Ok(new
        {
            from = start,
            to = end,
            now,
            workCenters = plan.WorkCenters.Where(w => Clean(workCenter) is null || Same(w.WorkCenterCode, workCenter))
                .Select(w => new { code = w.WorkCenterCode, name = w.WorkCenterName, capacityHoursPerDay = plan.Capacity(w.WorkCenterCode) }),
            bars = rows,
            totalConflicts = rows.Sum(r => r.ConflictCount)
        });
    }

    private static async Task<IResult> ConflictsAsync(IWipStore<ScheduleBar> bars, IWipStore<JobOrder> jobs, IWipStore<WorkCenter> centers, IWipStore<ResourceMaster> resources,
        IWipStore<ResourceBlock> blocks, IWipStore<PermitMaster> permits, ICurrentUserAccessor user, CancellationToken ct, string? jobOrderNo = null, string? type = null)
    {
        var plan = await LoadAsync(bars, jobs, centers, resources, blocks, permits, user, ct);
        var rows = plan.Conflicts
            .Where(c => Clean(jobOrderNo) is null || Same(c.JobOrderNo, jobOrderNo))
            .Where(c => Clean(type) is null || Same(c.Type, type))
            .ToList();
        return Results.Ok(new
        {
            items = rows,
            total = rows.Count,
            byType = rows.GroupBy(c => c.Type).ToDictionary(g => g.Key, g => g.Count())
        });
    }

    /// <summary>Work-center capacity vs load (hours / day) over the window.</summary>
    private static async Task<IResult> CapacityAsync(IWipStore<ScheduleBar> bars, IWipStore<JobOrder> jobs, IWipStore<WorkCenter> centers, IWipStore<ResourceMaster> resources,
        IWipStore<ResourceBlock> blocks, IWipStore<PermitMaster> permits, ICurrentUserAccessor user, CancellationToken ct, DateTime? from = null, int? days = null, string? view = null)
    {
        var plan = await LoadAsync(bars, jobs, centers, resources, blocks, permits, user, ct);
        var (start, end) = Window(from, days, view);
        var now = DateTime.UtcNow;
        var dayList = Days(start, end).ToList();
        var codes = plan.WorkCenters.Select(w => w.WorkCenterCode).Concat(plan.Bars.Select(b => b.WorkCenterCode)).Distinct(StringComparer.OrdinalIgnoreCase);

        var rows = codes.Select(code =>
        {
            var mine = plan.Bars.Where(b => Same(b.WorkCenterCode, code) && plan.StatusOf(b, now) != "Cancelled").ToList();
            var capacity = plan.Capacity(code);
            var perDay = dayList.Select(d =>
            {
                var load = R2(mine.Sum(b => HoursOn(b, d)));
                return new { date = d, load, capacity, percent = capacity > 0 ? Math.Round(load / capacity * 100, 1) : 0, overloaded = load > capacity + 1e-6 };
            }).ToList();
            var weekLoad = perDay.Sum(d => d.load);
            var weekCapacity = capacity * dayList.Count;
            return new
            {
                workCenterCode = code,
                workCenterName = plan.Center(code)?.WorkCenterName,
                capacityHoursPerDay = capacity,
                load = R2(weekLoad),
                capacity = weekCapacity,
                percent = weekCapacity > 0 ? Math.Round(weekLoad / weekCapacity * 100, 1) : 0,
                overloadedDays = perDay.Count(d => d.overloaded),
                days = perDay
            };
        }).OrderBy(r => r.workCenterCode).ToList();

        return Results.Ok(new { from = start, to = end, items = rows });
    }

    /// <summary>Resource &amp; asset reservations made by the schedule.</summary>
    private static async Task<IResult> ReservationsAsync(IWipStore<ScheduleBar> bars, IWipStore<JobOrder> jobs, IWipStore<WorkCenter> centers, IWipStore<ResourceMaster> resources,
        IWipStore<ResourceBlock> blocks, IWipStore<PermitMaster> permits, ICurrentUserAccessor user, CancellationToken ct,
        DateTime? from = null, int? days = null, string? view = null, string? kind = null, string? resourceId = null)
    {
        var plan = await LoadAsync(bars, jobs, centers, resources, blocks, permits, user, ct);
        var (start, end) = Window(from, days, view);
        var now = DateTime.UtcNow;
        var rows = plan.Bars.Where(b => Overlaps(b.Start, End(b), start, end))
            .SelectMany(b => b.ResourceIds.Select(rid =>
            {
                var r = plan.ResourceRef(rid);
                var clash = plan.Conflicts.Where(c => c.BarId == b.Id && c.ResourceId == rid).ToList();
                var state = plan.StatusOf(b, now) switch
                {
                    "Completed" or "Cancelled" => "Released",
                    _ when clash.Any(c => c.Type == "Resource unavailable") => "Blocked",
                    _ when clash.Count > 0 => "Conflict",
                    "In Progress" => "In Use",
                    _ => "Reserved"
                };
                return new
                {
                    resourceId = rid,
                    resourceName = r.Name,
                    kind = r.Kind,
                    reference = r.Reference,
                    role = r.Role,
                    source = r.Kind == "Operator" ? "People360" : "Assets",
                    barId = b.Id,
                    jobOrderNo = b.JobOrderNo,
                    from = b.Start,
                    to = End(b),
                    status = state,
                    conflicts = clash.Select(c => c.Message).ToList()
                };
            }))
            .Where(x => Clean(kind) is null || Same(x.kind, kind))
            .Where(x => Clean(resourceId) is null || x.resourceId == resourceId)
            .OrderBy(x => x.resourceName).ThenBy(x => x.from)
            .ToList();

        var blocked = plan.Blocks.Where(x => Overlaps(x.From, x.To, start, end)).Select(x => new
        {
            id = x.Id, resourceId = x.ResourceId, resourceName = plan.ResourceRef(x.ResourceId).Name, x.From, x.To, x.Reason, x.Reference
        });

        return Results.Ok(new { from = start, to = end, items = rows, blocks = blocked });
    }

    private static async Task<IResult> DependenciesAsync(IWipStore<ScheduleBar> bars, IWipStore<JobOrder> jobs, IWipStore<WorkCenter> centers, IWipStore<ResourceMaster> resources,
        IWipStore<ResourceBlock> blocks, IWipStore<PermitMaster> permits, ICurrentUserAccessor user, CancellationToken ct, string? jobOrderNo = null)
    {
        var plan = await LoadAsync(bars, jobs, centers, resources, blocks, permits, user, ct);
        var now = DateTime.UtcNow;
        var rows = plan.Bars.Where(b => Clean(b.PredecessorJobNo) is not null)
            .Where(b => Clean(jobOrderNo) is null || Same(b.JobOrderNo, jobOrderNo) || Same(b.PredecessorJobNo, jobOrderNo))
            .Select(b =>
            {
                var pred = plan.Bars.FirstOrDefault(p => Same(p.JobOrderNo, b.PredecessorJobNo));
                var predDone = pred is not null && plan.StatusOf(pred, now) == "Completed";
                return new
                {
                    predecessor = b.PredecessorJobNo,
                    successor = b.JobOrderNo,
                    predecessorFinish = pred is null ? (DateTime?)null : End(pred),
                    successorStart = b.Start,
                    slackHours = pred is null ? (double?)null : R2((b.Start - End(pred)).TotalHours),
                    status = pred is null ? "Not Scheduled" : predDone ? "Satisfied" : End(pred) <= b.Start ? "OK" : "Violated"
                };
            })
            .OrderBy(x => x.successorStart)
            .ToList();
        return Results.Ok(new { items = rows, total = rows.Count, violated = rows.Count(r => r.status == "Violated") });
    }

    /// <summary>Open job orders with no bar yet (the "to schedule" list).</summary>
    private static async Task<IResult> UnscheduledAsync(IWipStore<ScheduleBar> bars, IWipStore<JobOrder> jobs, ICurrentUserAccessor user, CancellationToken ct, string? search = null)
    {
        var scheduled = (await AllAsync(bars, user, ct)).Select(b => b.JobOrderId).ToHashSet();
        var rows = (await AllAsync(jobs, user, ct))
            .Where(j => !scheduled.Contains(j.Id) && !JobOrderStatuses.Closed.Contains(JobOrderStatuses.Normalize(j.Status) ?? JobOrderStatuses.NotStarted))
            .Where(j => Matches(search, j.JobOrderNo, j.JobName, j.ProductionLine))
            .OrderBy(j => j.PlannedStartDate ?? DateTime.MaxValue).ThenBy(j => j.JobOrderNo)
            .Select(j => new
            {
                id = j.Id, jobOrderNo = j.JobOrderNo, jobName = j.JobName, workCenterId = j.WorkCenterId, priority = j.Priority, plannedStart = j.PlannedStartDate,
                dueDate = j.PlannedEndDate, estimatedHours = j.EstimatedDurationMinutes > 0 ? R2(j.EstimatedDurationMinutes / 60.0) : (double?)null,
                source = Clean(j.ExternalOrderNo) is null ? "FE" : "EXT", externalRef = j.ExternalOrderNo
            })
            .ToList();
        return Results.Ok(new { items = rows, total = rows.Count });
    }

    private static async Task<IResult> SummaryAsync(IWipStore<ScheduleBar> bars, IWipStore<JobOrder> jobs, IWipStore<WorkCenter> centers, IWipStore<ResourceMaster> resources,
        IWipStore<ResourceBlock> blocks, IWipStore<PermitMaster> permits, ICurrentUserAccessor user, CancellationToken ct, DateTime? from = null, int? days = null, string? view = null)
    {
        var plan = await LoadAsync(bars, jobs, centers, resources, blocks, permits, user, ct);
        var (start, end) = Window(from, days, view);
        var now = DateTime.UtcNow;
        var inWindow = plan.Bars.Where(b => Overlaps(b.Start, End(b), start, end)).ToList();
        var allJobs = await AllAsync(jobs, user, ct);
        var scheduledIds = plan.Bars.Select(b => b.JobOrderId).ToHashSet();
        var dayCount = (end - start).TotalDays;
        var codes = plan.WorkCenters.Select(w => w.WorkCenterCode).Concat(inWindow.Select(b => b.WorkCenterCode)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var load = inWindow.Sum(b => Days(start, end).Sum(d => HoursOn(b, d)));
        var capacity = codes.Sum(c => plan.Capacity(c) * dayCount);

        return Results.Ok(new
        {
            from = start,
            to = end,
            scheduledJobs = inWindow.Count,
            inProgress = inWindow.Count(b => plan.StatusOf(b, now) == "In Progress"),
            completed = inWindow.Count(b => plan.StatusOf(b, now) == "Completed"),
            unscheduledJobs = allJobs.Count(j => !scheduledIds.Contains(j.Id) && !JobOrderStatuses.Closed.Contains(JobOrderStatuses.Normalize(j.Status) ?? JobOrderStatuses.NotStarted)),
            conflicts = plan.Conflicts.Count(c => inWindow.Any(b => b.Id == c.BarId)),
            jobsWithConflicts = plan.Conflicts.Where(c => inWindow.Any(b => b.Id == c.BarId)).Select(c => c.BarId).Distinct().Count(),
            reservedResources = inWindow.SelectMany(b => b.ResourceIds).Distinct().Count(),
            utilizationPercent = capacity > 0 ? Math.Round(load / capacity * 100, 1) : 0,
            loadHours = R2(load),
            capacityHours = R2(capacity)
        });
    }

    private static async Task<IResult> FormOptionsAsync(IWipStore<ScheduleBar> bars, IWipStore<JobOrder> jobs, IWipStore<WorkCenter> centers, IWipStore<ResourceMaster> resources,
        IWipStore<PermitMaster> permits, ICurrentUserAccessor user, CancellationToken ct)
    {
        var scheduled = (await AllAsync(bars, user, ct)).Select(b => b.JobOrderId).ToHashSet();
        var jobRows = await AllAsync(jobs, user, ct);
        var centerRows = await AllAsync(centers, user, ct);
        return Results.Ok(new
        {
            jobs = jobRows.Where(j => !JobOrderStatuses.Closed.Contains(JobOrderStatuses.Normalize(j.Status) ?? JobOrderStatuses.NotStarted))
                .OrderBy(j => j.JobOrderNo)
                .Select(j => new { id = j.Id, jobOrderNo = j.JobOrderNo, jobName = j.JobName, scheduled = scheduled.Contains(j.Id), estimatedHours = j.EstimatedDurationMinutes > 0 ? R2(j.EstimatedDurationMinutes / 60.0) : (double?)null }),
            workCenters = centerRows.OrderBy(w => w.WorkCenterCode).Select(w => new { id = w.Id, code = w.WorkCenterCode, name = w.WorkCenterName, capacityHoursPerDay = w.CapacityHoursPerDay ?? DefaultCapacity }),
            resources = (await AllAsync(resources, user, ct)).OrderBy(r => r.ResourceName)
                .Select(r => new { id = r.Id, name = r.ResourceName, kind = Kind(r), reference = r.ResourceType == ResourceTypes.Person ? r.EmployeeId ?? r.ResourceId : r.AssetId ?? r.ResourceId, role = r.RoleSkill }),
            permits = (await AllAsync(permits, user, ct)).OrderBy(p => p.PermitId).Select(p => new { permitNo = p.PermitId, title = p.PermitTitle, validFrom = p.ValidFrom, validTo = p.ValidTo, status = p.Status }),
            statuses = BarStatuses,
            sources = Sources,
            blockReasons = BlockReasons,
            views = new[] { "Day", "Week" },
            groupBy = new[] { "Jobs", "Work Centers" },
            defaultCapacityHoursPerDay = DefaultCapacity
        });
    }

    // ------------------------------------------------------------------ bars

    private static async Task<IResult> GetBarAsync(string id, IWipStore<ScheduleBar> bars, IWipStore<JobOrder> jobs, IWipStore<WorkCenter> centers, IWipStore<ResourceMaster> resources,
        IWipStore<ResourceBlock> blocks, IWipStore<PermitMaster> permits, ICurrentUserAccessor user, CancellationToken ct)
    {
        var plan = await LoadAsync(bars, jobs, centers, resources, blocks, permits, user, ct);
        return plan.Bars.FirstOrDefault(b => b.Id == id) is { } bar ? Results.Ok(Row(plan, bar, DateTime.UtcNow)) : NotFound("Schedule bar");
    }

    private static async Task<IResult> ScheduleJobAsync(ScheduleJobRequest request, IWipStore<ScheduleBar> bars, IWipStore<JobOrder> jobs, IWipStore<WorkCenter> centers,
        IWipStore<ResourceMaster> resources, IWipStore<ResourceBlock> blocks, IWipStore<PermitMaster> permits, IEventLogger log, ICurrentUserAccessor user, CancellationToken ct)
    {
        var job = await JobAsync(jobs, request.JobOrderId, Client(user), ct);
        if (job is null) return Invalid("JobOrderId", "Job order not found.");
        if (await bars.FirstOrDefaultAsync(bars.Scope(Client(user)) & bars.Filter.Eq(x => x.JobOrderId, job.Id), cancellationToken: ct) is { } existing)
            return Conflict($"{job.JobOrderNo} is already scheduled ({existing.BarNo}); move it instead.");

        var bar = Stamp(new ScheduleBar { JobOrderId = job.Id, JobOrderNo = job.JobOrderNo, JobName = job.JobName }, user);
        var error = await ApplyAsync(bar, request, job, centers, resources, user, ct);
        if (error is not null) return error;

        bar.BarNo = await bars.NextNumberAsync(Client(user), "bar_no", "SB-", 6, ct);
        await bars.CreateAsync(bar, ct);
        await SyncJobDatesAsync(jobs, bar, ct);
        await log.LogAsync("ScheduleBar", bar.Id, bar.BarNo, EventAction.Created, ct);
        return await BarResultAsync(bar.Id, 201, bars, jobs, centers, resources, blocks, permits, user, ct);
    }

    private static async Task<IResult> UpdateBarAsync(string id, ScheduleJobRequest request, IWipStore<ScheduleBar> bars, IWipStore<JobOrder> jobs, IWipStore<WorkCenter> centers,
        IWipStore<ResourceMaster> resources, IWipStore<ResourceBlock> blocks, IWipStore<PermitMaster> permits, IEventLogger log, ICurrentUserAccessor user, CancellationToken ct)
    {
        var bar = await ScopedAsync(bars, id, user, ct);
        if (bar is null) return NotFound("Schedule bar");
        var job = await jobs.GetScopedAsync(bar.JobOrderId, Client(user), ct);
        if (job is null) return NotFound("Job order");
        if (JobOrderStatuses.Closed.Contains(JobOrderStatuses.Normalize(job.Status) ?? "")) return Conflict($"{job.JobOrderNo} is {job.Status}; its schedule is fixed.");

        var error = await ApplyAsync(bar, request with { JobOrderId = job.Id }, job, centers, resources, user, ct);
        if (error is not null) return error;
        await bars.UpdateAsync(bar.Id, Touch(bar, user), ct);
        await SyncJobDatesAsync(jobs, bar, ct);
        await log.LogAsync("ScheduleBar", bar.Id, bar.BarNo, EventAction.Updated, ct);
        return await BarResultAsync(bar.Id, 200, bars, jobs, centers, resources, blocks, permits, user, ct);
    }

    /// <summary>Moves the bar by ±hours (the screen's −1 h / +1 h / +1 day).</summary>
    private static async Task<IResult> ShiftBarAsync(string id, ShiftBarRequest request, IWipStore<ScheduleBar> bars, IWipStore<JobOrder> jobs, IWipStore<WorkCenter> centers,
        IWipStore<ResourceMaster> resources, IWipStore<ResourceBlock> blocks, IWipStore<PermitMaster> permits, ICurrentUserAccessor user, CancellationToken ct)
    {
        if (request.Hours is not { } hours || hours == 0 || Math.Abs(hours) > 24 * 31) return Invalid("Hours", "Give the hours to move by (e.g. -1, 1, 24).");
        var bar = await ScopedAsync(bars, id, user, ct);
        if (bar is null) return NotFound("Schedule bar");
        var job = await jobs.GetScopedAsync(bar.JobOrderId, Client(user), ct);
        if (job is not null && JobOrderStatuses.Normalize(job.Status) is JobOrderStatuses.Completed or JobOrderStatuses.Cancelled or JobOrderStatuses.InProgress)
            return Conflict($"{bar.JobOrderNo} is {job.Status}; it cannot be moved.");

        bar.Start = bar.Start.AddHours(hours);
        await bars.UpdateAsync(bar.Id, Touch(bar, user), ct);
        await SyncJobDatesAsync(jobs, bar, ct);
        return await BarResultAsync(bar.Id, 200, bars, jobs, centers, resources, blocks, permits, user, ct);
    }

    private static async Task<IResult> UnscheduleAsync(string id, IWipStore<ScheduleBar> bars, IWipStore<JobOrder> jobs, IEventLogger log, ICurrentUserAccessor user, CancellationToken ct)
    {
        var bar = await ScopedAsync(bars, id, user, ct);
        if (bar is null) return NotFound("Schedule bar");
        var job = await jobs.GetScopedAsync(bar.JobOrderId, Client(user), ct);
        if (job is not null && JobOrderStatuses.Normalize(job.Status) is JobOrderStatuses.Completed or JobOrderStatuses.InProgress)
            return Conflict($"{bar.JobOrderNo} is {job.Status}; it cannot be unscheduled.");
        await SoftDeleteAsync(bars, bar, user, ct);
        await log.LogAsync("ScheduleBar", bar.Id, bar.BarNo, EventAction.Deleted, ct);
        return Results.NoContent();
    }

    private static async Task<IResult?> ApplyAsync(ScheduleBar bar, ScheduleJobRequest r, JobOrder job, IWipStore<WorkCenter> centers, IWipStore<ResourceMaster> resources,
        ICurrentUserAccessor user, CancellationToken ct)
    {
        var errors = new Dictionary<string, string[]>();
        var centerKey = Clean(r.WorkCenterCode) ?? Clean(job.WorkCenterId);
        WorkCenter? center = null;
        if (centerKey is not null)
        {
            var all = await AllAsync(centers, user, ct);
            center = all.FirstOrDefault(w => Same(w.WorkCenterCode, centerKey) || w.Id == centerKey);
        }

        if (center is null) errors["WorkCenterCode"] = ["Work center not found."];
        if (r.Start is null) errors["Start"] = ["Start is required."];
        var hours = r.DurationHours ?? (job.EstimatedDurationMinutes > 0 ? job.EstimatedDurationMinutes / 60.0 : (double?)null);
        if (hours is not > 0 || hours > 24 * 31) errors["DurationHours"] = ["Duration must be between 0 and 744 hours."];
        var source = Clean(r.Source) is { } s ? OneOf(Sources, s) : bar.Source ?? DefaultSource;
        if (source is null) errors["Source"] = ["Source must be FE or EXT."];
        if (Same(r.PredecessorJobNo, job.JobOrderNo)) errors["PredecessorJobNo"] = ["A job cannot be its own predecessor."];

        var ids = (r.ResourceIds ?? []).Select(Clean).OfType<string>().Distinct().ToList();
        if (ids.Count > 0)
        {
            var known = (await AllAsync(resources, user, ct)).Select(x => x.Id).ToHashSet();
            if (ids.FirstOrDefault(x => !known.Contains(x)) is { } missing) errors["ResourceIds"] = [$"Resource {missing} not found."];
        }

        if (errors.Count > 0) return Invalid(errors);

        bar.WorkCenterCode = center!.WorkCenterCode;
        bar.Start = Utc(r.Start!.Value);
        bar.DurationHours = R2(hours!.Value);
        bar.ResourceIds = ids;
        bar.PredecessorJobNo = Clean(r.PredecessorJobNo)?.ToUpperInvariant();
        bar.PermitNo = Clean(r.PermitNo);
        bar.Source = source!;
        bar.ExternalRef = Clean(r.ExternalRef) ?? Clean(job.ExternalOrderNo);
        bar.Remarks = Clean(r.Remarks);
        bar.JobName = job.JobName;
        return null;
    }

    private static async Task SyncJobDatesAsync(IWipStore<JobOrder> jobs, ScheduleBar bar, CancellationToken ct) =>
        await jobs.UpdateManyAsync(jobs.Filter.Eq(x => x.Id, bar.JobOrderId),
            Builders<JobOrder>.Update.Set(x => x.PlannedStartDate, bar.Start).Set(x => x.PlannedEndDate, End(bar)), ct);

    private static async Task<IResult> BarResultAsync(string id, int status, IWipStore<ScheduleBar> bars, IWipStore<JobOrder> jobs, IWipStore<WorkCenter> centers,
        IWipStore<ResourceMaster> resources, IWipStore<ResourceBlock> blocks, IWipStore<PermitMaster> permits, ICurrentUserAccessor user, CancellationToken ct)
    {
        var plan = await LoadAsync(bars, jobs, centers, resources, blocks, permits, user, ct);
        var row = Row(plan, plan.Bars.First(b => b.Id == id), DateTime.UtcNow);
        return status == 201 ? Results.Created($"{Root}/bars/{id}", row) : Results.Ok(row);
    }

    // ------------------------------------------------------------------ resource blocks and capacity

    private static async Task<IResult> BlocksAsync(IWipStore<ResourceBlock> blocks, ICurrentUserAccessor user, CancellationToken ct, string? resourceId = null, DateTime? from = null, DateTime? to = null)
    {
        var rows = (await AllAsync(blocks, user, ct))
            .Where(b => Clean(resourceId) is null || b.ResourceId == resourceId)
            .Where(b => from is null || b.To > Utc(from.Value))
            .Where(b => to is null || b.From < Utc(to.Value))
            .OrderBy(b => b.From)
            .ToList();
        return Results.Ok(rows);
    }

    private static async Task<IResult> CreateBlockAsync(SaveResourceBlockRequest request, IWipStore<ResourceBlock> blocks, IWipStore<ResourceMaster> resources, ICurrentUserAccessor user, CancellationToken ct)
    {
        var block = Stamp(new ResourceBlock(), user);
        if (await ApplyBlockAsync(block, request, resources, user, ct) is { } error) return error;
        await blocks.CreateAsync(block, ct);
        return Results.Created($"{Root}/resource-blocks/{block.Id}", block);
    }

    private static async Task<IResult> UpdateBlockAsync(string id, SaveResourceBlockRequest request, IWipStore<ResourceBlock> blocks, IWipStore<ResourceMaster> resources,
        ICurrentUserAccessor user, CancellationToken ct)
    {
        var block = await ScopedAsync(blocks, id, user, ct);
        if (block is null) return NotFound("Resource block");
        if (await ApplyBlockAsync(block, request, resources, user, ct) is { } error) return error;
        await blocks.UpdateAsync(block.Id, Touch(block, user), ct);
        return Results.Ok(block);
    }

    private static async Task<IResult> DeleteBlockAsync(string id, IWipStore<ResourceBlock> blocks, ICurrentUserAccessor user, CancellationToken ct)
    {
        var block = await ScopedAsync(blocks, id, user, ct);
        if (block is null) return NotFound("Resource block");
        await SoftDeleteAsync(blocks, block, user, ct);
        return Results.NoContent();
    }

    private static async Task<IResult?> ApplyBlockAsync(ResourceBlock block, SaveResourceBlockRequest r, IWipStore<ResourceMaster> resources, ICurrentUserAccessor user, CancellationToken ct)
    {
        var errors = new Dictionary<string, string[]>();
        var resource = Clean(r.ResourceId) is { } rid ? await resources.GetScopedAsync(rid, Client(user), ct) : null;
        if (resource is null) errors["ResourceId"] = ["Resource not found."];
        if (r.From is null || r.To is null || Utc(r.To.Value) <= Utc(r.From.Value)) errors["To"] = ["Give a From and a later To."];
        var reason = OneOf(BlockReasons, r.Reason ?? "Maintenance");
        if (reason is null) errors["Reason"] = ["Reason must be Leave or Maintenance."];
        if (errors.Count > 0) return Invalid(errors);

        (block.ResourceId, block.ResourceName) = (resource!.Id, resource.ResourceName);
        (block.From, block.To, block.Reason, block.Reference) = (Utc(r.From!.Value), Utc(r.To!.Value), reason!, Clean(r.Reference));
        return null;
    }

    private static async Task<IResult> SetCapacityAsync(string code, WorkCenterCapacityRequest request, IWipStore<WorkCenter> centers, ICurrentUserAccessor user, CancellationToken ct)
    {
        if (request.HoursPerDay is not (> 0 and <= 24)) return Invalid("HoursPerDay", "Capacity must be between 0 and 24 hours a day.");
        var center = (await AllAsync(centers, user, ct)).FirstOrDefault(w => Same(w.WorkCenterCode, code) || w.Id == code);
        if (center is null) return NotFound("Work center");
        center.CapacityHoursPerDay = request.HoursPerDay;
        await centers.UpdateAsync(center.Id, Touch(center, user), ct);
        return Results.Ok(new { code = center.WorkCenterCode, name = center.WorkCenterName, capacityHoursPerDay = center.CapacityHoursPerDay });
    }
}
