using A360.Repository.Activity;
using A360.Security;

namespace A360.SharedPlatform.Api.SlaEngine.Monitoring;

public sealed record SlaRecordActionRequest(
    string? SourceModule, string? RecordType, string? RecordId, string? Action, string? TargetKey, DateTime? At, string? Reason, List<string>? Users,
    List<string>? Roles);

public sealed record SlaTimerView(
    string Key, string Name, int TargetMinutes, string Status, string State, string Outcome, DateTime StartedAt, DateTime AtRiskAt, DateTime DueAt,
    DateTime? MetAt, DateTime? BreachedAt, double ElapsedMinutes, double? RemainingMinutes, double PercentUsed, double PausedMinutes, bool Excluded);

public sealed record SlaTrackerSummary(
    string Id, string Number, string SourceModule, string RecordType, string RecordId, string? Reference, string? Title, string? Link, string DefinitionCode,
    string DefinitionName, string? CalendarCode, string Status, string State, DateTime StartedAt, DateTime? PausedAt, DateTime? NextDueAt, double? MinutesToNextDue,
    IReadOnlyList<string> AssignedUsers, IReadOnlyList<string> AssignedRoles, IReadOnlyList<SlaTimerView> Timers, DateTime? CompletedAt, long Revision,
    string BusinessService, string? Priority, string SlaStatus, string? TimeLeft, string? Owner, string? OwnerName = null,
    string? AssetId = null, int EscalationLevel = 0)
{
    /// <summary>Minutes (elapsed, remaining) are working minutes when the clock counts in a calendar.</summary>
    public static SlaTrackerSummary From(SlaTracker t, DateTime now, SlaTime time)
    {
        var timers = t.Timers.Select(timer => View(t, timer, now, time)).ToList();
        var next = t.Timers.Where(x => x.Status == SlaTimerStatus.Running).OrderBy(x => x.DueAt).FirstOrDefault();
        return new SlaTrackerSummary(
            t.Id, t.Number, t.SourceModule, t.RecordType, t.RecordId, t.Reference, t.Title, t.Link, t.DefinitionCode, t.DefinitionName, t.CalendarCode,
            t.Status ?? SlaTrackerStatus.Running, t.State, t.StartedAt, t.PausedAt, next?.DueAt, next is null ? null : SlaClock.RemainingMinutes(t, next, now, time),
            t.AssignedUsers, t.AssignedRoles, timers, t.CompletedAt, t.Revision, SlaStatistics.ServiceOf(t), t.PriorityLevel, SlaStatistics.StatusOf(t),
            next is null ? null : SlaText.Duration(SlaClock.RemainingMinutes(t, next, now, time)), t.AssignedUsers.FirstOrDefault(),
            AssetId: t.AssetId, EscalationLevel: t.EscalationLevel);
    }

    /// <summary>The same rows with their owners' names.</summary>
    public static async Task<IReadOnlyList<SlaTrackerSummary>> WithOwnersAsync(
        IEnumerable<SlaTrackerSummary> rows, PlatformUsers users, CancellationToken cancellationToken)
    {
        var list = rows.ToList();
        var names = await users.NamesAsync(list.Select(r => r.Owner), cancellationToken);
        return list.Select(r => r.Owner is { } owner && names.TryGetValue(owner, out var name) ? r with { OwnerName = name } : r).ToList();
    }

    private static SlaTimerView View(SlaTracker tracker, SlaTimer timer, DateTime now, SlaTime time)
    {
        var elapsed = SlaClock.ElapsedMinutes(tracker, timer, now, time);
        return new SlaTimerView(
            timer.Key, timer.Name, timer.TargetMinutes, timer.Status, timer.State, timer.Outcome, timer.StartedAt, timer.AtRiskAt, timer.DueAt, timer.MetAt,
            timer.BreachedAt, elapsed, timer.Status == SlaTimerStatus.Running ? SlaClock.RemainingMinutes(tracker, timer, now, time) : null,
            Math.Round(100 * elapsed / Math.Max(1, timer.TargetMinutes), 1), Math.Round(timer.PausedMinutes, 1), timer.Excluded);
    }
}

/// <summary>
/// Monitoring: modules start a record's clock and report what happens to it (with their service token, or a person with
/// the Shared Platform Services edit permission); the live board needs view permission; people see the clocks of records
/// assigned to them in "mine".
/// </summary>
public static class SlaMonitoringEndpoints
{
    private const string Entity = "SlaTracker";

    public static void MapSlaMonitoringEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/sla-engine/trackers").WithTags("SLA Engine · Monitoring");
        group.MapGet("", SearchAsync).WithName("GetSlaTrackers");
        group.MapGet("/options", () => Results.Ok(new
        {
            Statuses = SlaTrackerStatus.All,
            States = SlaStates.All,
            Actions = SlaTrackerActions.ModuleActions
        })).WithName("GetSlaTrackerOptions");
        group.MapGet("/summary", SummaryAsync).WithName("GetSlaTrackerSummary");
        group.MapGet("/overview", OverviewAsync).WithName("GetSlaMonitoringOverview");
        group.MapGet("/mine", MineAsync).WithName("GetMySlaTrackers");
        group.MapGet("/by-record", ByRecordAsync).WithName("GetSlaTrackerByRecord");
        group.MapPost("", StartAsync).WithName("StartSlaTracker");
        group.MapPost("/record-action", RecordActionAsync).WithName("ActOnSlaTrackerByRecord");
        group.MapGet("/{id}", GetAsync).WithName("GetSlaTracker");
        group.MapPost("/{id}/escalate", EscalateAsync).WithName("EscalateSlaTracker");
        group.MapPost("/{id}/pause", (string id, SlaActionRequest? r, HttpContext c, SlaTrackerService s, ICurrentUserAccessor u, ICallerAccessProvider a, IEventLogger l, CancellationToken t) =>
            ActAsync(id, SlaTrackerActions.Paused, r, c, s, u, a, l, t)).WithName("PauseSlaTracker");
        group.MapPost("/{id}/resume", (string id, SlaActionRequest? r, HttpContext c, SlaTrackerService s, ICurrentUserAccessor u, ICallerAccessProvider a, IEventLogger l, CancellationToken t) =>
            ActAsync(id, SlaTrackerActions.Resumed, r, c, s, u, a, l, t)).WithName("ResumeSlaTracker");
        group.MapPost("/{id}/meet", (string id, SlaActionRequest? r, HttpContext c, SlaTrackerService s, ICurrentUserAccessor u, ICallerAccessProvider a, IEventLogger l, CancellationToken t) =>
            ActAsync(id, SlaTrackerActions.Met, r, c, s, u, a, l, t)).WithName("MeetSlaTarget");
        group.MapPost("/{id}/reassign", (string id, SlaActionRequest? r, HttpContext c, SlaTrackerService s, ICurrentUserAccessor u, ICallerAccessProvider a, IEventLogger l, CancellationToken t) =>
            ActAsync(id, SlaTrackerActions.Reassigned, r, c, s, u, a, l, t)).WithName("ReassignSlaTracker");
        group.MapPost("/{id}/complete", (string id, SlaActionRequest? r, HttpContext c, SlaTrackerService s, ICurrentUserAccessor u, ICallerAccessProvider a, IEventLogger l, CancellationToken t) =>
            ActAsync(id, SlaTrackerActions.Completed, r, c, s, u, a, l, t)).WithName("CompleteSlaTracker");
        group.MapPost("/{id}/cancel", (string id, SlaActionRequest? r, HttpContext c, SlaTrackerService s, ICurrentUserAccessor u, ICallerAccessProvider a, IEventLogger l, CancellationToken t) =>
            ActAsync(id, SlaTrackerActions.Cancelled, r, c, s, u, a, l, t)).WithName("CancelSlaTracker");
    }

    /// <summary>
    /// Active SLA Monitoring (Live): filter by business service, priority, record type, status, state; search ref. no., title.
    /// Open clocks first, the soonest due first.
    /// </summary>
    internal static Task<IResult> SearchAsync(
        string? status, string? state, string? sourceModule, string? recordType, string? definitionCode, string? search, bool? open, int? limit,
        string? businessService, string? priority, HttpContext context, SlaTrackerRepository trackers, SlaBreachRepository breaches, SlaTimeSource times,
        PlatformUsers users, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var now = DateTime.UtcNow;
            var list = await trackers.SearchAsync(new SlaTrackerQuery(caller.ClientId, status, state, sourceModule, recordType, null, definitionCode, search, open,
                Limit: limit ?? 200, BusinessService: businessService, PriorityLevel: priority), cancellationToken);
            var timeOf = await times.ForTrackersAsync(list, cancellationToken);
            var levels = await breaches.EscalationLevelsAsync(list.Select(t => t.Id), cancellationToken);
            var rows = list.Select(t => SlaTrackerSummary.From(t, now, timeOf(t)) with { EscalationLevel = Math.Max(t.EscalationLevel, levels.GetValueOrDefault(t.Id)) })
                .OrderByDescending(r => r.Status is SlaTrackerStatus.Running or SlaTrackerStatus.Paused).ThenBy(r => r.NextDueAt ?? DateTime.MaxValue);
            return Results.Ok(await SlaTrackerSummary.WithOwnersAsync(rows, users, cancellationToken));
        }, A360Actions.View);

    /// <summary>
    /// The Monitoring charts over the records started in the period (default the last 30 days): SLA status (within / at
    /// risk / breached), its trend and the period before to compare with, SLA by business service, compliance by priority;
    /// and the aging of the open records. The other SLA pages draw their figures from this too.
    /// </summary>
    internal static Task<IResult> OverviewAsync(
        DateTime? from, DateTime? to, string? businessService, string? priority, string? recordType, HttpContext context, SlaTrackerRepository trackers,
        SlaEngineSettings settings, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var now = DateTime.UtcNow;
            var period = SlaPeriod.Of(from, to, now);
            var query = new SlaTrackerQuery(caller.ClientId, RecordType: recordType, BusinessService: businessService, PriorityLevel: priority);
            var list = await trackers.ForStatisticsAsync(query with { StartedFrom = period.From, StartedTo = period.To }, settings.MaxStatisticsRecords, cancellationToken);
            var before = await trackers.ForStatisticsAsync(query with { StartedFrom = period.Previous.From, StartedTo = period.Previous.To }, settings.MaxStatisticsRecords,
                cancellationToken);
            var open = await trackers.ForStatisticsAsync(query with { OpenOnly = true }, settings.MaxStatisticsRecords, cancellationToken);
            return Results.Ok(new
            {
                period.From,
                To = period.LastDay,
                Status = SlaStatistics.Count("all", "All", list),
                Previous = SlaStatistics.Count("previous", "Previous period", before),
                Trend = SlaStatistics.Trend(list, period, now),
                ByBusinessService = SlaStatistics.ByService(list),
                ByPriority = SlaStatistics.ByPriority(list),
                Aging = SlaStatistics.Aging(open, now),
                OpenRecords = open.Count,
                Truncated = list.Count >= settings.MaxStatisticsRecords
            });
        }, A360Actions.View);

    private static Task<IResult> SummaryAsync(
        HttpContext context, SlaTrackerRepository trackers, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(await trackers.CountsAsync(caller.ClientId, caller.Allows(A360Actions.View) ? null : caller.Actor.AssigneeKeys, cancellationToken)));

    /// <summary>Clocks of records assigned to me or a role of mine; open ones by default (open=false for closed ones).</summary>
    private static Task<IResult> MineAsync(
        bool? open, int? limit, HttpContext context, SlaTrackerRepository trackers, SlaTimeSource times, PlatformUsers users, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var now = DateTime.UtcNow;
            var list = await trackers.SearchAsync(new SlaTrackerQuery(caller.ClientId, OpenOnly: open ?? true, AssigneeKeys: caller.Actor.AssigneeKeys,
                Limit: limit ?? 200), cancellationToken);
            var timeOf = await times.ForTrackersAsync(list, cancellationToken);
            return Results.Ok(await SlaTrackerSummary.WithOwnersAsync(
                list.OrderBy(t => t.Timers.Where(x => x.Status == SlaTimerStatus.Running).Select(x => (DateTime?)x.DueAt).Min() ?? DateTime.MaxValue)
                    .Select(t => SlaTrackerSummary.From(t, now, timeOf(t))), users, cancellationToken));
        });

    /// <summary>A record's open clock, or else its latest (for a module's record page).</summary>
    private static Task<IResult> ByRecordAsync(
        string? sourceModule, string? recordType, string? recordId, HttpContext context, SlaTrackerRepository trackers, SlaBreachRepository breaches,
        SlaTimeSource times, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (string.IsNullOrWhiteSpace(sourceModule) || string.IsNullOrWhiteSpace(recordType) || string.IsNullOrWhiteSpace(recordId))
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["RecordId"] = ["sourceModule, recordType and recordId are required"] });
            }

            var tracker = await trackers.GetByRecordAsync(caller.ClientId, sourceModule, recordType, recordId, false, cancellationToken);
            return tracker is null || !CanSee(tracker, caller) ? Results.NotFound() : await DetailAsync(tracker, breaches, times, cancellationToken);
        });

    private static Task<IResult> GetAsync(
        string id, HttpContext context, SlaTrackerRepository trackers, SlaBreachRepository breaches, SlaTimeSource times, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            await trackers.GetVisibleAsync(id, caller.ClientId, cancellationToken) is { } tracker && CanSee(tracker, caller)
                ? await DetailAsync(tracker, breaches, times, cancellationToken)
                : Results.NotFound());

    private static Task<IResult> StartAsync(
        StartSlaCommand request, HttpContext context, SlaTrackerService service, SlaTimeSource times, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var result = await service.StartAsync(request, caller.Actor, caller.ClientId, caller.TenantId, cancellationToken);
            if (result is { Tracked: true, AlreadyRunning: false, Tracker: { } tracker })
            {
                await eventLogger.LogAsync(Entity, tracker.Id, $"{tracker.Number} {tracker.Reference ?? tracker.RecordId}", "Started", cancellationToken);
                return Results.Created($"/api/sla-engine/trackers/{tracker.Id}", await AnswerAsync(result, times, cancellationToken));
            }

            return Results.Ok(await AnswerAsync(result, times, cancellationToken));
        }, A360Actions.Edit);

    private static Task<IResult> RecordActionAsync(
        SlaRecordActionRequest request, HttpContext context, SlaTrackerService service, SlaTimeSource times, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (string.IsNullOrWhiteSpace(request.SourceModule) || string.IsNullOrWhiteSpace(request.RecordType) || string.IsNullOrWhiteSpace(request.RecordId))
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["RecordId"] = ["SourceModule, RecordType and RecordId are required"] });
            }

            var tracker = await service.ActOnRecordAsync(request.SourceModule, request.RecordType, request.RecordId,
                new SlaActionCommand(request.Action, request.TargetKey, request.At, request.Reason, request.Users, request.Roles), caller.Actor, caller.ClientId,
                cancellationToken);
            await eventLogger.LogAsync(Entity, tracker.Id, $"{tracker.Number} {tracker.Reference ?? tracker.RecordId}", request.Action!.Trim(), cancellationToken);
            return Results.Ok(SlaTrackerSummary.From(tracker, DateTime.UtcNow, await times.ForTrackerAsync(tracker, cancellationToken)));
        }, A360Actions.Edit);

    private static Task<IResult> ActAsync(
        string id, string action, SlaActionRequest? request, HttpContext context, SlaTrackerService service, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var tracker = await service.ActAsync(id, new SlaActionCommand(action, request?.TargetKey, request?.At, request?.Reason, request?.Users, request?.Roles),
                caller.Actor, caller.ClientId, cancellationToken);
            await eventLogger.LogAsync(Entity, tracker.Id, $"{tracker.Number} {tracker.Reference ?? tracker.RecordId}", action, cancellationToken);
            return Results.Ok(SlaTrackerSummary.From(tracker, DateTime.UtcNow, await context.RequestServices.GetRequiredService<SlaTimeSource>().ForTrackerAsync(tracker, cancellationToken)));
        }, A360Actions.Edit);

    /// <summary>Tells the next level of the escalation matrix about the record (through its open alert when it has one).</summary>
    internal static Task<IResult> EscalateAsync(
        string id, HttpContext context, SlaTrackerService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var (tracker, level) = await service.EscalateAsync(id, caller.Actor, caller.ClientId, cancellationToken);
            await eventLogger.LogAsync(Entity, tracker.Id, $"{tracker.Number} {tracker.Reference ?? tracker.RecordId}", "Escalated", cancellationToken);
            return Results.Ok(new { level.Level, level.Notify });
        }, A360Actions.Edit);

    private static async Task<object> AnswerAsync(SlaStartResult result, SlaTimeSource times, CancellationToken cancellationToken) => new
    {
        result.Tracked,
        result.AlreadyRunning,
        result.Message,
        Tracker = result.Tracker is null ? null
            : SlaTrackerSummary.From(result.Tracker, DateTime.UtcNow, await times.ForTrackerAsync(result.Tracker, cancellationToken))
    };

    private static bool CanSee(SlaTracker tracker, PlatformCaller caller) =>
        caller.Allows(A360Actions.View) || tracker.AssigneeKeys.Intersect(caller.Actor.AssigneeKeys, StringComparer.OrdinalIgnoreCase).Any();

    private static async Task<IResult> DetailAsync(SlaTracker tracker, SlaBreachRepository breaches, SlaTimeSource times, CancellationToken cancellationToken) =>
        Results.Ok(new
        {
            Tracker = SlaTrackerSummary.From(tracker, DateTime.UtcNow, await times.ForTrackerAsync(tracker, cancellationToken)),
            tracker.Data,
            tracker.PauseReason,
            tracker.History,
            Alerts = (await breaches.SearchAsync(new SlaBreachQuery(tracker.ClientId, TrackerId: tracker.Id, Limit: 100), cancellationToken)).Select(SlaBreachSummary.From)
        });
}

public sealed record SlaActionRequest(string? TargetKey, DateTime? At, string? Reason, List<string>? Users, List<string>? Roles);
