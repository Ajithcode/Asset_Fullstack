using A360.Domain.Entities;
using A360.Domain.Notifications;
using A360.Repository.Activity;
using A360.Security;

namespace A360.SharedPlatform.Api.SlaEngine.BreachAlerts;

public sealed record SlaBreachActionRequest(string? Remarks);

/// <summary>The alert's details panel: Current Status (Open, Acknowledged, In Progress, Resolved), Description, Assigned To (a user); Remarks say how it was resolved.</summary>
public sealed record UpdateSlaBreachRequest(string? Status, string? Description, string? AssignedTo, string? Remarks);

public sealed record SlaTimelineEntry(DateTime At, string Source, string Action, string By, string? TargetKey, string? Remarks);

public sealed record SlaBreachSummary(
    string Id, string Number, string Kind, string Severity, string Status, string TrackerId, string TrackerNumber, string SourceModule, string RecordType,
    string RecordId, string? Reference, string? Title, string? Link, string DefinitionCode, string DefinitionName, string TargetKey, string TargetName,
    string? CalendarCode, DateTime DueAt, DateTime RaisedAt, string? AcknowledgedBy, DateTime? AcknowledgedAt, string? ResolvedBy, DateTime? ResolvedAt, string? Resolution,
    bool Excluded, string? ExclusionReason, long Revision,
    string BusinessService, string? Priority, string BoardStatus, string Summary, string SlaTarget, double BreachByMinutes, string BreachBy, string Description,
    string? AssignedTo, string? AssignedToName, int TargetMinutes, int EscalationLevel, DateTime? EscalatedAt)
{
    public static SlaBreachSummary From(SlaBreach b) => From(b, DateTime.UtcNow);

    /// <param name="now">Breach By counts to now while unresolved (negative: still before the due time, for an At Risk warning).</param>
    public static SlaBreachSummary From(SlaBreach b, DateTime now)
    {
        var breachBy = Math.Round(((b.Status == SlaBreachStatus.Resolved ? b.ResolvedAt ?? now : now) - b.DueAt).TotalMinutes);
        var (value, unit) = SlaTimeUnits.FromMinutes(b.TargetMinutes);
        var summary = b.Kind == SlaBreachKinds.AtRisk ? "SLA at risk – Approaching breach threshold"
            : b.TargetKey == SlaTargetKeys.Resolution ? $"SLA breached – {b.RecordType} not resolved"
            : b.TargetKey == SlaTargetKeys.Response ? $"SLA breached – {b.RecordType} not responded to"
            : $"SLA breached – {b.TargetName} not met";
        var description = b.Description ?? (b.Title is { Length: > 0 } title ? title.TrimEnd('.') + ". " : "")
            + (b.Kind == SlaBreachKinds.AtRisk ? $"{b.RecordType} is close to its {b.TargetName.ToLowerInvariant()} target." : $"{b.RecordType} not {(b.TargetKey == SlaTargetKeys.Response ? "responded to" : b.TargetKey == SlaTargetKeys.Resolution ? "resolved" : "done")} within the defined SLA.");
        return new SlaBreachSummary(
            b.Id, b.Number, b.Kind, b.Severity, b.Status ?? SlaBreachStatus.Open, b.TrackerId, b.TrackerNumber, b.SourceModule, b.RecordType, b.RecordId, b.Reference,
            b.Title, b.Link, b.DefinitionCode, b.DefinitionName, b.TargetKey, b.TargetName, b.CalendarCode, b.DueAt, b.RaisedAt, b.AcknowledgedBy, b.AcknowledgedAt,
            b.ResolvedBy, b.ResolvedAt, b.Resolution, b.Excluded, b.ExclusionReason, b.Revision,
            b.BusinessService ?? b.SourceModule, b.PriorityLevel, SlaBreachBoardStatus.Of(b), summary, $"{b.TargetName} within {SlaTimeUnits.Label(value, unit)}",
            breachBy, (breachBy >= 0 ? "+" : "") + SlaText.Duration(breachBy), description, b.AssignedTo, b.AssignedToName, b.TargetMinutes, b.EscalationLevel, b.EscalatedAt);
    }
}

/// <summary>
/// Breach Alerts: the full list needs view permission; people told about an alert see it in "mine" and acknowledge or
/// resolve it; excluding a breach from compliance (and reinstating it) needs edit permission and a reason.
/// </summary>
public static class SlaBreachEndpoints
{
    private const string Entity = "SlaBreach";

    public static void MapSlaBreachEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/sla-engine/breaches").WithTags("SLA Engine · Breach Alerts");
        group.MapGet("", SearchAsync).WithName("GetSlaBreaches");
        group.MapGet("/board", BoardAsync).WithName("GetSlaBreachBoard");
        group.MapGet("/summary", SummaryAsync).WithName("GetSlaBreachSummary");
        group.MapGet("/options", () => Results.Ok(new
        {
            Kinds = SlaBreachKinds.All,
            BoardStatuses = SlaBreachBoardStatus.All,
            Priorities = SlaPriorityLevels.All,
            Statuses = SlaBreachStatus.All,
            Severities = NotificationSeverities.All,
            EventTypes = new[] { NotificationEventTypes.SlaAtRisk, NotificationEventTypes.SlaBreached }
        })).WithName("GetSlaBreachOptions");
        group.MapGet("/mine", MineAsync).WithName("GetMySlaBreaches");
        group.MapGet("/mine/count", MineCountAsync).WithName("GetMySlaBreachCount");
        group.MapGet("/{id}", GetAsync).WithName("GetSlaBreach");
        group.MapPut("/{id}", UpdateAsync).WithName("UpdateSlaBreach");
        group.MapPost("/{id}/acknowledge", AcknowledgeAsync).WithName("AcknowledgeSlaBreach");
        group.MapPost("/{id}/escalate", EscalateAsync).WithName("EscalateSlaBreach");
        group.MapPost("/{id}/resolve", ResolveAsync).WithName("ResolveSlaBreach");
        group.MapPost("/{id}/exclude", ExcludeAsync).WithName("ExcludeSlaBreach");
        group.MapPost("/{id}/reinstate", ReinstateAsync).WithName("ReinstateSlaBreach");
    }

    /// <summary>Alerts, newest first, with the names of the people working on them.</summary>
    internal static Task<IResult> SearchAsync(
        string? status, string? kind, string? severity, string? sourceModule, string? definitionCode, string? search, DateTime? from, DateTime? to, int? limit,
        HttpContext context, SlaBreachRepository breaches, PlatformUsers users, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var list = await breaches.SearchAsync(new SlaBreachQuery(caller.ClientId, status, kind, severity, sourceModule, definitionCode, null, search,
                from?.ToUniversalTime(), to?.ToUniversalTime(), Limit: limit ?? 200), cancellationToken);
            var now = DateTime.UtcNow;
            var names = await users.NamesAsync(list.Where(b => b.AssignedToName is null).Select(b => b.AssignedTo), cancellationToken);
            return Results.Ok(list.Select(b => WithName(SlaBreachSummary.From(b, now), names)));
        }, A360Actions.View);

    /// <summary>Alerts sent to me or a role of mine; unresolved ones by default (status=any for all).</summary>
    private static Task<IResult> MineAsync(
        string? status, int? limit, HttpContext context, SlaBreachRepository breaches, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var all = string.Equals(status, "any", StringComparison.OrdinalIgnoreCase);
            var list = await breaches.SearchAsync(new SlaBreachQuery(caller.ClientId, all ? null : status, RecipientKeys: caller.Actor.AssigneeKeys,
                UnresolvedOnly: !all && status is null, Limit: limit ?? 200), cancellationToken);
            return Results.Ok(list.Select(SlaBreachSummary.From));
        });

    private static Task<IResult> MineCountAsync(
        HttpContext context, SlaBreachRepository breaches, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(new
            {
                Open = await breaches.CountAsync(caller.ClientId, SlaBreachStatus.Open, caller.Actor.AssigneeKeys, cancellationToken),
                Acknowledged = await breaches.CountAsync(caller.ClientId, SlaBreachStatus.Acknowledged, caller.Actor.AssigneeKeys, cancellationToken),
                InProgress = await breaches.CountAsync(caller.ClientId, SlaBreachStatus.InProgress, caller.Actor.AssigneeKeys, cancellationToken)
            }));

    /// <summary>The Breach Alerts list, a page at a time: filter by business service, priority, status (Open, In Progress, At Risk, Acknowledged, Resolved); search.</summary>
    internal static Task<IResult> BoardAsync(
        string? businessService, string? priority, string? status, string? search, string? kind, DateTime? from, DateTime? to, int? page, int? pageSize,
        HttpContext context, SlaBreachRepository breaches, PlatformUsers users, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (status is not null && !SlaBreachBoardStatus.All.Contains(status.Trim(), StringComparer.OrdinalIgnoreCase))
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["Status"] = [$"Status is one of {string.Join(", ", SlaBreachBoardStatus.All)}"] });
            }

            var (number, size) = (Math.Max(1, page ?? 1), Math.Clamp(pageSize ?? 10, 1, 100));
            var (items, total) = await breaches.PageAsync(new SlaBreachQuery(caller.ClientId, Kind: kind, Search: search, From: from?.ToUniversalTime(),
                To: to?.ToUniversalTime(), BusinessService: businessService, PriorityLevel: priority, BoardStatus: status), number, size, cancellationToken);
            var now = DateTime.UtcNow;
            var names = await users.NamesAsync(items.Where(b => b.AssignedToName is null).Select(b => b.AssignedTo), cancellationToken);
            return Results.Ok(new
            {
                Items = items.Select(b => WithName(SlaBreachSummary.From(b, now), names)),
                Total = total,
                Page = number,
                PageSize = size
            });
        }, A360Actions.View);

    /// <summary>
    /// The cards over the records started in the period (default the last 30 days), against the period before: Total
    /// Breaches (and the change), At Risk, Within SLA, Breach Rate, Avg. Resolution of breached records (and the change).
    /// </summary>
    internal static Task<IResult> SummaryAsync(
        DateTime? from, DateTime? to, string? businessService, string? priority, HttpContext context, SlaTrackerRepository trackers, SlaBreachRepository breaches,
        SlaEngineSettings settings, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var period = SlaPeriod.Of(from, to, DateTime.UtcNow);
            var query = new SlaTrackerQuery(caller.ClientId, BusinessService: businessService, PriorityLevel: priority);
            async Task<SlaRecordCounts> CountAsync(SlaPeriod p) => SlaStatistics.Count("all", "All",
                await trackers.ForStatisticsAsync(query with { StartedFrom = p.From, StartedTo = p.To }, settings.MaxStatisticsRecords, cancellationToken));
            var now = await CountAsync(period);
            var before = await CountAsync(period.Previous);
            return Results.Ok(new
            {
                period.From,
                To = period.LastDay,
                TotalBreaches = now.Breached,
                TotalBreachesChangePercent = SlaStatistics.Change(now.Breached, before.Breached),
                now.AtRisk,
                now.WithinSla,
                TotalRecords = now.Total,
                BreachRatePercent = now.BreachedPercent,
                AverageResolutionHoursBreached = now.AverageBreachedResolutionHours,
                AverageResolutionChangePercent = SlaStatistics.Change(now.AverageBreachedResolutionHours, before.AverageBreachedResolutionHours),
                OpenAlerts = await breaches.CountAsync(caller.ClientId, SlaBreachStatus.Open, null, cancellationToken),
                AcknowledgedAlerts = await breaches.CountAsync(caller.ClientId, SlaBreachStatus.Acknowledged, null, cancellationToken),
                InProgressAlerts = await breaches.CountAsync(caller.ClientId, SlaBreachStatus.InProgress, null, cancellationToken)
            });
        }, A360Actions.View);

    /// <summary>An alert's details panel: Details, Timeline (the alert's and the clock's history), Escalation (who was told), Related Records.</summary>
    internal static Task<IResult> GetAsync(
        string id, HttpContext context, SlaBreachRepository breaches, SlaTrackerRepository trackers, SlaTimeSource times, PlatformUsers users,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await breaches.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } breach
                || !SlaBreachService.IsRecipient(breach, caller.Actor, caller.Allows(A360Actions.View)))
            {
                return Results.NotFound();
            }

            return Results.Ok(await DetailAsync(breach, breaches, trackers, times, users, cancellationToken));
        });

    internal static Task<IResult> UpdateAsync(
        string id, UpdateSlaBreachRequest request, HttpContext context, SlaBreachService service, SlaBreachRepository breaches, SlaTrackerRepository trackers,
        SlaTimeSource times, PlatformUsers users, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            PlatformUser? assignee = null;
            if (SlaText.Clean(request.AssignedTo) is { } wanted && (assignee = await users.FindAsync(wanted, cancellationToken)) is null)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["AssignedTo"] = [$"There is no active user {wanted}"] });
            }

            var breach = await service.UpdateAsync(id, new SlaBreachUpdate(request.Status, request.Description, assignee?.Key, assignee?.Name ?? assignee?.Key,
                request.Remarks), caller.Actor, caller.Allows(A360Actions.Edit), caller.ClientId, cancellationToken);
            await eventLogger.LogAsync(Entity, breach.Id, $"{breach.Number} {breach.Reference}", EventAction.Updated, cancellationToken);
            return Results.Ok(await DetailAsync(breach, breaches, trackers, times, users, cancellationToken));
        });

    private static async Task<object> DetailAsync(
        SlaBreach breach, SlaBreachRepository breaches, SlaTrackerRepository trackers, SlaTimeSource times, PlatformUsers users, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var tracker = await trackers.GetByIdAsync(breach.TrackerId, cancellationToken);
        var related = (await breaches.SearchAsync(new SlaBreachQuery(breach.ClientId, RecordId: breach.RecordId, Limit: 50), cancellationToken))
            .Where(b => b.Id != breach.Id && b.SourceModule == breach.SourceModule && b.RecordType == breach.RecordType).ToList();
        var names = await users.NamesAsync(new[] { breach.AssignedTo }.Concat(breach.NotifiedUsers), cancellationToken);
        var timeline = breach.History.Select(h => new SlaTimelineEntry(h.At, "Alert", h.Action, h.By, breach.TargetKey, h.Remarks))
            .Concat((tracker?.History ?? []).Select(h => new SlaTimelineEntry(h.At, "SLA clock", h.Action, h.By, h.TargetKey, h.Remarks)))
            .OrderBy(e => e.At).ToList();
        return new
        {
            Alert = breach,
            Details = WithName(SlaBreachSummary.From(breach, now), names),
            Tracker = tracker is null ? null : SlaTrackerSummary.From(tracker, now, await times.ForTrackerAsync(tracker, cancellationToken)),
            Timeline = timeline,
            Escalation = new
            {
                breach.Severity,
                NotifiedUsers = breach.NotifiedUsers.Select(u => new { User = u, Name = names.GetValueOrDefault(u) }),
                breach.NotifiedRoles,
                breach.AcknowledgedBy,
                breach.AcknowledgedAt,
                NotifyAssignees = tracker?.Alerts.NotifyAssignees,
                WarnAtRisk = tracker?.Alerts.WarnAtRisk
            },
            RelatedRecords = new
            {
                Record = new { breach.SourceModule, breach.RecordType, breach.RecordId, breach.Reference, breach.Title, breach.Link, breach.AssetId },
                OtherAlerts = related.Select(b => SlaBreachSummary.From(b, now))
            }
        };
    }

    private static SlaBreachSummary WithName(SlaBreachSummary row, IReadOnlyDictionary<string, string> names) =>
        row.AssignedToName is null && row.AssignedTo is { } key && names.TryGetValue(key, out var name) ? row with { AssignedToName = name } : row;

    private static Task<IResult> AcknowledgeAsync(
        string id, SlaBreachActionRequest? request, HttpContext context, SlaBreachService service, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var breach = await service.AcknowledgeAsync(id, request?.Remarks, caller.Actor, caller.Allows(A360Actions.Edit), caller.ClientId, cancellationToken);
            await eventLogger.LogAsync(Entity, breach.Id, $"{breach.Number} {breach.Reference}", "Acknowledged", cancellationToken);
            return Results.Ok(SlaBreachSummary.From(breach));
        });

    /// <summary>Tells the next level of the escalation matrix.</summary>
    internal static Task<IResult> EscalateAsync(
        string id, HttpContext context, SlaBreachService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var (breach, level) = await service.EscalateAsync(id, caller.Actor, caller.Allows(A360Actions.Edit), caller.ClientId, cancellationToken);
            await eventLogger.LogAsync(Entity, breach.Id, $"{breach.Number} {breach.Reference}", "Escalated", cancellationToken);
            return Results.Ok(new { level.Level, level.Notify });
        });

    private static Task<IResult> ResolveAsync(
        string id, SlaBreachActionRequest? request, HttpContext context, SlaBreachService service, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (string.IsNullOrWhiteSpace(request?.Remarks))
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["Remarks"] = ["Say how it was resolved"] });
            }

            var breach = await service.ResolveAsync(id, request.Remarks.Trim(), caller.Actor, caller.Allows(A360Actions.Edit), caller.ClientId, cancellationToken);
            await eventLogger.LogAsync(Entity, breach.Id, $"{breach.Number} {breach.Reference}", "Resolved", cancellationToken);
            return Results.Ok(SlaBreachSummary.From(breach));
        });

    private static Task<IResult> ExcludeAsync(
        string id, SlaBreachActionRequest? request, HttpContext context, SlaBreachService service, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (string.IsNullOrWhiteSpace(request?.Remarks) || request.Remarks.Trim().Length > 1000)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["Remarks"] = ["Say why the breach doesn't count (at most 1000 characters)"] });
            }

            var breach = await service.ExcludeAsync(id, request.Remarks.Trim(), caller.Actor, caller.ClientId, cancellationToken);
            await eventLogger.LogAsync(Entity, breach.Id, $"{breach.Number} {breach.Reference}", "Excluded", cancellationToken);
            return Results.Ok(SlaBreachSummary.From(breach));
        }, A360Actions.Edit);

    private static Task<IResult> ReinstateAsync(
        string id, SlaBreachActionRequest? request, HttpContext context, SlaBreachService service, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var breach = await service.ReinstateAsync(id, SlaText.Clean(request?.Remarks), caller.Actor, caller.ClientId, cancellationToken);
            await eventLogger.LogAsync(Entity, breach.Id, $"{breach.Number} {breach.Reference}", "Reinstated", cancellationToken);
            return Results.Ok(SlaBreachSummary.From(breach));
        }, A360Actions.Edit);
}
