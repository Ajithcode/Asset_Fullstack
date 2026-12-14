using A360.Domain.Notifications;
using A360.Repository.Activity;
using A360.Security;

namespace A360.SharedPlatform.Api.SlaEngine.BreachAlerts;

public sealed record SlaBreachActionRequest(string? Remarks);

public sealed record SlaBreachSummary(
    string Id, string Number, string Kind, string Severity, string Status, string TrackerId, string TrackerNumber, string SourceModule, string RecordType,
    string RecordId, string? Reference, string? Title, string? Link, string DefinitionCode, string DefinitionName, string TargetKey, string TargetName,
    string? CalendarCode, DateTime DueAt, DateTime RaisedAt, string? AcknowledgedBy, DateTime? AcknowledgedAt, string? ResolvedBy, DateTime? ResolvedAt, string? Resolution,
    bool Excluded, string? ExclusionReason, long Revision)
{
    public static SlaBreachSummary From(SlaBreach b) => new(
        b.Id, b.Number, b.Kind, b.Severity, b.Status ?? SlaBreachStatus.Open, b.TrackerId, b.TrackerNumber, b.SourceModule, b.RecordType, b.RecordId, b.Reference,
        b.Title, b.Link, b.DefinitionCode, b.DefinitionName, b.TargetKey, b.TargetName, b.CalendarCode, b.DueAt, b.RaisedAt, b.AcknowledgedBy, b.AcknowledgedAt, b.ResolvedBy,
        b.ResolvedAt, b.Resolution, b.Excluded, b.ExclusionReason, b.Revision);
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
        group.MapGet("/options", () => Results.Ok(new
        {
            Kinds = SlaBreachKinds.All,
            Statuses = SlaBreachStatus.All,
            Severities = NotificationSeverities.All,
            EventTypes = new[] { NotificationEventTypes.SlaAtRisk, NotificationEventTypes.SlaBreached }
        })).WithName("GetSlaBreachOptions");
        group.MapGet("/mine", MineAsync).WithName("GetMySlaBreaches");
        group.MapGet("/mine/count", MineCountAsync).WithName("GetMySlaBreachCount");
        group.MapGet("/{id}", GetAsync).WithName("GetSlaBreach");
        group.MapPost("/{id}/acknowledge", AcknowledgeAsync).WithName("AcknowledgeSlaBreach");
        group.MapPost("/{id}/resolve", ResolveAsync).WithName("ResolveSlaBreach");
        group.MapPost("/{id}/exclude", ExcludeAsync).WithName("ExcludeSlaBreach");
        group.MapPost("/{id}/reinstate", ReinstateAsync).WithName("ReinstateSlaBreach");
    }

    private static Task<IResult> SearchAsync(
        string? status, string? kind, string? severity, string? sourceModule, string? definitionCode, string? search, DateTime? from, DateTime? to, int? limit,
        HttpContext context, SlaBreachRepository breaches, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok((await breaches.SearchAsync(new SlaBreachQuery(caller.ClientId, status, kind, severity, sourceModule, definitionCode, null, search,
                from?.ToUniversalTime(), to?.ToUniversalTime(), Limit: limit ?? 200), cancellationToken)).Select(SlaBreachSummary.From)), A360Actions.View);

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
                Acknowledged = await breaches.CountAsync(caller.ClientId, SlaBreachStatus.Acknowledged, caller.Actor.AssigneeKeys, cancellationToken)
            }));

    private static Task<IResult> GetAsync(
        string id, HttpContext context, SlaBreachRepository breaches, SlaTrackerRepository trackers, SlaTimeSource times, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await breaches.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } breach
                || !SlaBreachService.IsRecipient(breach, caller.Actor, caller.Allows(A360Actions.View)))
            {
                return Results.NotFound();
            }

            var tracker = await trackers.GetByIdAsync(breach.TrackerId, cancellationToken);
            return Results.Ok(new
            {
                Alert = breach,
                Tracker = tracker is null ? null : SlaTrackerSummary.From(tracker, DateTime.UtcNow, await times.ForTrackerAsync(tracker, cancellationToken))
            });
        });

    private static Task<IResult> AcknowledgeAsync(
        string id, SlaBreachActionRequest? request, HttpContext context, SlaBreachService service, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var breach = await service.AcknowledgeAsync(id, request?.Remarks, caller.Actor, caller.Allows(A360Actions.Edit), caller.ClientId, cancellationToken);
            await eventLogger.LogAsync(Entity, breach.Id, $"{breach.Number} {breach.Reference}", "Acknowledged", cancellationToken);
            return Results.Ok(SlaBreachSummary.From(breach));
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
