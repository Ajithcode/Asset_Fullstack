using System.Text.Json;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;

namespace A360.SharedPlatform.Api.WorkflowEngine.SlaEscalation;

/// <param name="Compliance">Share finished in time, of the tasks finished that month; null when none were.</param>
/// <param name="Breaches">Tasks that became overdue that month.</param>
public sealed record WorkflowSlaMonth(string Month, double? Compliance, int Breaches);

/// <summary>SLA &amp; Escalation › cards and Reports tab.</summary>
/// <param name="Compliance">Percent of the tasks finished in the last 30 days that were in time; null when none were finished.</param>
/// <param name="Improvement">That, minus the same for the 30 days before; null when either is.</param>
/// <param name="AtRisk">Open tasks due within 4 hours.</param>
public sealed record WorkflowSlaOverview(
    double? Compliance, int CompletedWithin, int Breached, int AtRisk, double? AverageResolutionHours, double? Improvement, IReadOnlyList<WorkflowSlaMonth> Trend);

/// <summary>A row of Breaches &amp; Alerts.</summary>
/// <param name="Status">Resolved, Escalated, Breached or At Risk.</param>
/// <param name="Level">1 = with the assignee; each escalation adds one.</param>
public sealed record WorkflowSlaBreach(
    string TaskId, string Number, string RunNumber, string Workflow, string Step, string? Title, DateTime DueAt, DateTime? CompletedAt, int Level, string LevelName, int Levels,
    string Status, bool CanEscalate, bool CanResolve, string? ResolvedBy, string? Note);

public sealed record ResolveSlaAlertRequest(string? Note);

/// <summary>SLA &amp; Escalation: how open workflow tasks stand against their SLA, and which are at risk or overdue.</summary>
public static class WorkflowSlaEndpoints
{
    public static RouteGroupBuilder MapWorkflowSlaEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/workflow-engine/sla").WithTags("Workflow Engine · SLA & Escalation");
        group.MapGet("/summary", SummaryAsync).WithName("GetWorkflowSlaSummary");
        group.MapGet("/overview", OverviewAsync).WithName("GetWorkflowSlaOverview");
        group.MapGet("/breaches", BreachesAsync).WithName("GetWorkflowSlaBreaches");
        group.MapPost("/tasks/{id}/escalate", EscalateAsync).WithName("EscalateWorkflowTask");
        group.MapPost("/tasks/{id}/resolve", ResolveAsync).WithName("ResolveWorkflowSlaAlert");
        group.MapGet("/tasks", TasksAsync).WithName("GetWorkflowSlaTasks");
        return group;
    }

    private const int MaxTasks = 20000;

    /// <param name="utcOffsetMinutes">The browser's offset from UTC, for where months begin.</param>
    private static Task<IResult> OverviewAsync(
        int? utcOffsetMinutes, HttpContext context, WorkflowTaskRepository tasks, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var now = DateTime.UtcNow;
            var offset = TimeSpan.FromMinutes(Math.Clamp(utcOffsetMinutes ?? 0, -14 * 60, 14 * 60));
            var from = MonthStart(now, offset, -5);
            return Results.Ok(Overview(await tasks.WithSlaSinceAsync(caller.ClientId, from, now, MaxTasks, cancellationToken), now, offset));
        }, A360Actions.View);

    private static DateTime MonthStart(DateTime now, TimeSpan offset, int months)
    {
        var local = now + offset;
        return new DateTime(local.Year, local.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddMonths(months) - offset;
    }

    public static WorkflowSlaOverview Overview(IReadOnlyList<WorkflowTask> tasks, DateTime now, TimeSpan offset)
    {
        static bool InTime(WorkflowTask t) => t.CompletedAt <= t.DueAt;
        static double? Rate(IReadOnlyCollection<WorkflowTask> list) => list.Count == 0 ? null : Math.Round(100.0 * list.Count(InTime) / list.Count, 1);
        var done = tasks.Where(t => t is { Status: WorkflowTaskStatus.Completed, CompletedAt: not null, DueAt: not null }).ToList();
        var open = tasks.Where(t => t is { Status: WorkflowTaskStatus.Open, DueAt: not null }).ToList();
        List<WorkflowTask> Between(DateTime from, DateTime to) => done.Where(t => t.CompletedAt >= from && t.CompletedAt < to).ToList();
        var month = Between(now.AddDays(-30), now.AddSeconds(1));
        var rate = Rate(month);
        var before = Rate(Between(now.AddDays(-60), now.AddDays(-30)));
        var trend = Enumerable.Range(-5, 6).Select(m =>
        {
            var (from, to) = (MonthStart(now, offset, m), MonthStart(now, offset, m + 1));
            var late = done.Where(t => !InTime(t)).Concat(open.Where(t => t.DueAt < now)).Count(t => t.DueAt >= from && t.DueAt < to);
            return new WorkflowSlaMonth((from + offset).ToString("MMM", System.Globalization.CultureInfo.InvariantCulture), Rate(Between(from, to)), late);
        }).ToList();
        return new WorkflowSlaOverview(
            rate, month.Count(InTime), open.Count(t => t.DueAt <= now), open.Count(t => t.DueAt > now && t.DueAt <= now.AddHours(4)),
            month.Count == 0 ? null : Math.Round(month.Average(t => (t.CompletedAt!.Value - t.AssignedAt).TotalHours), 1),
            rate is null || before is null ? null : Math.Round(rate.Value - before.Value, 1), trend);
    }

    /// <summary>Open tasks at risk, overdue or escalated, and those that were (or whose alert was resolved) in the last 30 days.</summary>
    private static Task<IResult> BreachesAsync(
        int? limit, HttpContext context, WorkflowTaskRepository tasks, WorkflowEngineSettings settings, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var now = DateTime.UtcNow;
            var canEdit = caller.Allows(A360Actions.Edit);
            return Results.Ok((await tasks.WithSlaSinceAsync(caller.ClientId, now.AddDays(-30), now, MaxTasks, cancellationToken))
                .Select(t => Breach(t, now, settings.AtRiskPercent, canEdit)).OfType<WorkflowSlaBreach>()
                .OrderBy(b => b.Status == "Resolved").ThenBy(b => b.DueAt).Take(Math.Clamp(limit ?? 500, 1, 2000)));
        }, A360Actions.View);

    public static WorkflowSlaBreach? Breach(WorkflowTask t, DateTime now, int atRiskPercent, bool canEdit)
    {
        var open = t.Status == WorkflowTaskStatus.Open;
        var state = WorkflowSlaMonitor.StateOf(t, open ? now : t.CompletedAt ?? now, atRiskPercent);
        var status = t.AlertResolvedAt is not null || (!open && (state == WorkflowSlaStates.Breached || t.EscalationLevel > 0)) ? "Resolved"
            : !open ? null
            : t.EscalationLevel > 0 ? "Escalated"
            : state == WorkflowSlaStates.Breached ? "Breached"
            : state == WorkflowSlaStates.AtRisk ? "At Risk"
            : null;
        return status is null || t.DueAt is null ? null : new WorkflowSlaBreach(
            t.Id, t.Number, t.InstanceNumber, t.WorkflowName, t.StepName, t.Title, t.DueAt.Value, t.CompletedAt, t.EscalationLevel + 1,
            t.EscalationLevel == 0 ? "Assignee" : t.Escalations[t.EscalationLevel - 1].Name ?? $"Level {t.EscalationLevel + 1}", t.Escalations.Count + 1, status,
            canEdit && status != "Resolved" && t.EscalationLevel < t.Escalations.Count, canEdit && status != "Resolved", t.AlertResolvedBy ?? t.CompletedBy,
            t.AlertNote ?? t.Remarks);
    }

    /// <summary>Applies the task's next escalation level now.</summary>
    private static Task<IResult> EscalateAsync(
        string id, HttpContext context, WorkflowSlaMonitor monitor, WorkflowEngineSettings settings, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var task = await monitor.EscalateNowAsync(id, caller.Actor.Name, caller.ClientId, cancellationToken);
            await eventLogger.LogAsync("WorkflowTask", task.Id, $"{task.Number} escalated to level {task.EscalationLevel + 1}", EventAction.Updated, cancellationToken);
            return Results.Ok(new { task.Number, Level = task.EscalationLevel + 1, LevelName = task.Escalations[task.EscalationLevel - 1].Name });
        }, A360Actions.Edit);

    /// <summary>The alert was dealt with: no more escalations. The task itself stays open until its assignee finishes it.</summary>
    private static Task<IResult> ResolveAsync(
        string id, ResolveSlaAlertRequest? request, HttpContext context, WorkflowTaskRepository tasks, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (request?.Note?.Length > 1000) return Results.ValidationProblem(new Dictionary<string, string[]> { ["Note"] = ["The note is at most 1000 characters"] });
            if (await tasks.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } task) return Results.NotFound();
            var note = string.IsNullOrWhiteSpace(request?.Note) ? null : request.Note.Trim();
            if (!await tasks.ResolveAlertAsync(task.Id, caller.Actor.Name, note, DateTime.UtcNow, cancellationToken))
                return Results.Conflict(new { message = $"The alert of {task.Number} is already resolved." });
            await eventLogger.LogAsync("WorkflowTask", task.Id, $"{task.Number} SLA alert resolved", EventAction.Updated, cancellationToken);
            return Results.NoContent();
        }, A360Actions.Edit);

    /// <param name="from">Start of the window for the on-time rate (default 30 days ago).</param>
    private static Task<IResult> SummaryAsync(
        DateTime? from, DateTime? to, string? definitionCode, HttpContext context, WorkflowTaskRepository tasks, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var end = (to ?? DateTime.UtcNow).ToUniversalTime();
            var start = (from ?? end.AddDays(-30)).ToUniversalTime();
            var counts = await tasks.CountSlaAsync(caller.ClientId, definitionCode, start, end, cancellationToken);
            return Results.Ok(new
            {
                From = start,
                To = end,
                counts.Open,
                counts.OnTrack,
                counts.AtRisk,
                counts.Breached,
                WithoutSla = counts.NoSla,
                counts.CompletedWithSla,
                counts.CompletedOnTime,
                OnTimePercent = counts.CompletedWithSla == 0 ? (double?)null : Math.Round(100.0 * counts.CompletedOnTime / counts.CompletedWithSla, 1)
            });
        }, A360Actions.View);

    /// <param name="state">AtRisk or Breached (default: both).</param>
    private static Task<IResult> TasksAsync(
        string? state, string? definitionCode, int? limit, HttpContext context, WorkflowTaskRepository tasks, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var states = string.IsNullOrWhiteSpace(state) ? [WorkflowSlaStates.Breached, WorkflowSlaStates.AtRisk] : new[] { state };
            var found = new List<WorkflowTask>();
            foreach (var s in states)
            {
                found.AddRange(await tasks.SearchAsync(new WorkflowTaskQuery(
                    caller.ClientId, WorkflowTaskStatus.Open, SlaState: s, DefinitionCode: definitionCode, Limit: limit ?? 200), cancellationToken));
            }

            return Results.Ok(found.OrderBy(t => t.DueAt).Select(t => WorkflowTaskResponse.From(t, caller.Actor)));
        }, A360Actions.View);
}
