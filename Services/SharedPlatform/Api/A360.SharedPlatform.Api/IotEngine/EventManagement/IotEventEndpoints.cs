using A360.Domain.Notifications;
using A360.Repository.Activity;
using A360.Security;

namespace A360.SharedPlatform.Api.IotEngine.EventManagement;

public sealed record IotEventActionRequest(string? Remarks);

public sealed record IotFollowUpRequest(string? Reference);

/// <summary>
/// Event Management › Events: the full list needs view permission; people told about an event see it in "mine" and
/// acknowledge or resolve it. Modules (service token) or people with create permission can report an event themselves.
/// </summary>
public static class IotEventEndpoints
{
    private const string Entity = "IotEvent";

    public static void MapIotEventEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/iot-engine/events").WithTags("IoT Engine · Event Management");
        group.MapGet("", SearchAsync).WithName("GetIotEvents");
        group.MapGet("/options", () => Results.Ok(new
        {
            Kinds = IotEventKinds.All,
            Statuses = IotEventStatus.All,
            Severities = NotificationSeverities.All,
            EventTypes = new[] { NotificationEventTypes.IotEventRaised, NotificationEventTypes.IotDeviceOffline }
        })).WithName("GetIotEventOptions");
        group.MapGet("/summary", SummaryAsync).WithName("GetIotEventSummary");
        group.MapGet("/mine", MineAsync).WithName("GetMyIotEvents");
        group.MapGet("/mine/count", MineCountAsync).WithName("GetMyIotEventCount");
        group.MapGet("/{id}", GetAsync).WithName("GetIotEvent");
        group.MapPost("", ReportAsync).WithName("ReportIotEvent");
        group.MapPost("/{id}/acknowledge", AcknowledgeAsync).WithName("AcknowledgeIotEvent");
        group.MapPost("/{id}/resolve", ResolveAsync).WithName("ResolveIotEvent");
        group.MapPost("/{id}/start", StartAsync).WithName("StartIotEvent");
        group.MapPost("/{id}/escalate", EscalateAsync).WithName("EscalateIotEvent");
        group.MapPost("/{id}/follow-up", FollowUpAsync).WithName("CompleteIotEventFollowUp");
    }

    private static Task<IResult> SearchAsync(
        string? status, string? kind, string? severity, string? deviceId, string? assetId, string? ruleId, string? search, DateTime? from, DateTime? to, int? limit,
        HttpContext context, IotEventRepository events, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(await events.SearchAsync(new IotEventQuery(caller.ClientId, status, kind, severity, deviceId, assetId, ruleId, search,
                from?.ToUniversalTime(), to?.ToUniversalTime(), Limit: limit ?? 200), cancellationToken)), A360Actions.View);

    private static Task<IResult> SummaryAsync(
        HttpContext context, IotEventRepository events, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller => Results.Ok(new
        {
            Open = await events.CountAsync(caller.ClientId, IotEventStatus.Open, null, cancellationToken),
            Acknowledged = await events.CountAsync(caller.ClientId, IotEventStatus.Acknowledged, null, cancellationToken),
            InProgress = await events.CountAsync(caller.ClientId, IotEventStatus.InProgress, null, cancellationToken),
            Escalated = await events.CountAsync(caller.ClientId, IotEventStatus.Escalated, null, cancellationToken),
            UnresolvedBySeverity = await events.CountBySeverityAsync(caller.ClientId, null, cancellationToken)
        }), A360Actions.View);

    /// <summary>Events sent to me or a role of mine; unresolved ones by default (status=any for all).</summary>
    private static Task<IResult> MineAsync(
        string? status, int? limit, HttpContext context, IotEventRepository events, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var all = string.Equals(status, "any", StringComparison.OrdinalIgnoreCase);
            return Results.Ok(await events.SearchAsync(new IotEventQuery(caller.ClientId, all ? null : status, RecipientKeys: caller.Actor.AssigneeKeys,
                UnresolvedOnly: !all && status is null, Limit: limit ?? 200), cancellationToken));
        });

    private static Task<IResult> MineCountAsync(
        HttpContext context, IotEventRepository events, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller => Results.Ok(new
        {
            Open = await events.CountAsync(caller.ClientId, IotEventStatus.Open, caller.Actor.AssigneeKeys, cancellationToken),
            Acknowledged = await events.CountAsync(caller.ClientId, IotEventStatus.Acknowledged, caller.Actor.AssigneeKeys, cancellationToken)
        }));

    private static Task<IResult> GetAsync(
        string id, HttpContext context, IotEventRepository events, IotDeviceRepository devices, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await events.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } iotEvent
                || !IotEventService.IsRecipient(iotEvent, caller.Actor, caller.Allows(A360Actions.View)))
            {
                return Results.NotFound();
            }

            var device = iotEvent.DeviceId is null ? null : await devices.GetByIdAsync(iotEvent.DeviceId, cancellationToken);
            return Results.Ok(new
            {
                Event = iotEvent,
                Device = device is null ? null : new { device.Id, device.Number, device.Name, device.DeviceType, device.Connectivity, device.LastSeenAt, device.LastValues }
            });
        });

    private static Task<IResult> ReportAsync(
        ReportIotEventCommand request, HttpContext context, IotEventService service, IotDeviceRepository devices, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var errors = new IotErrors();
            if (string.IsNullOrWhiteSpace(request.Title) || request.Title.Trim().Length > 200) errors.Add("Title", "Title is required (at most 200 characters)");
            if (request.Message?.Length > 2000) errors.Add("Message", "Message is at most 2000 characters");
            var severity = IotText.Pick(request.Severity, NotificationSeverities.All, NotificationSeverities.Medium);
            if (severity.Length == 0) errors.Add("Severity", $"Severity is one of {string.Join(", ", NotificationSeverities.All)}");
            if (IotText.List(request.NotifyUsers).Count + IotText.List(request.NotifyRoles).Count > 100) errors.Add("Notify", "At most 100 users and roles");
            var device = IotText.Clean(request.DeviceId) is { } deviceId ? await devices.GetVisibleAsync(deviceId, caller.ClientId, cancellationToken) : null;
            if (IotText.Clean(request.DeviceId) is not null && device is null) errors.Add("DeviceId", "There is no such device");
            if (request.EventType?.Trim().Length > 100) errors.Add("EventType", "Event type is at most 100 characters");
            if (errors.Count > 0)
            {
                return Results.ValidationProblem(errors);
            }

            var iotEvent = await service.ReportAsync(request with { Severity = severity }, device, caller.Actor, caller.ClientId, caller.TenantId, cancellationToken);
            await eventLogger.LogAsync(Entity, iotEvent.Id, $"{iotEvent.Number} {iotEvent.Title}", "Reported", cancellationToken);
            return Results.Created($"/api/iot-engine/events/{iotEvent.Id}", iotEvent);
        }, A360Actions.Create);

    private static Task<IResult> AcknowledgeAsync(
        string id, IotEventActionRequest? request, HttpContext context, IotEventService service, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var iotEvent = await service.AcknowledgeAsync(id, request?.Remarks, caller.Actor, caller.Allows(A360Actions.Edit), caller.ClientId, cancellationToken);
            await eventLogger.LogAsync(Entity, iotEvent.Id, $"{iotEvent.Number} {iotEvent.Title}", "Acknowledged", cancellationToken);
            return Results.Ok(iotEvent);
        });

    private static Task<IResult> StartAsync(
        string id, IotEventActionRequest? request, HttpContext context, IotEventService service, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var iotEvent = await service.StartAsync(id, request?.Remarks, caller.Actor, caller.Allows(A360Actions.Edit), caller.ClientId, cancellationToken);
            await eventLogger.LogAsync(Entity, iotEvent.Id, $"{iotEvent.Number} {iotEvent.Title}", "Started", cancellationToken);
            return Results.Ok(iotEvent);
        });

    private static Task<IResult> EscalateAsync(
        string id, IotEventActionRequest? request, HttpContext context, IotEventService service, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var iotEvent = await service.EscalateAsync(id, request?.Remarks, caller.Actor, caller.Allows(A360Actions.Edit), caller.ClientId, cancellationToken);
            await eventLogger.LogAsync(Entity, iotEvent.Id, $"{iotEvent.Number} {iotEvent.Title}", "Escalated", cancellationToken);
            return Results.Ok(iotEvent);
        });

    /// <summary>The number of the work order (or incident) made for the event.</summary>
    private static Task<IResult> FollowUpAsync(
        string id, IotFollowUpRequest request, HttpContext context, IotEventService service, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (IotText.Clean(request.Reference) is not { Length: <= 100 } reference)
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["Reference"] = ["Give its number (at most 100 characters)"] });
            var iotEvent = await service.CompleteFollowUpAsync(id, reference, caller.Actor, caller.Allows(A360Actions.Edit), caller.ClientId, cancellationToken);
            await eventLogger.LogAsync(Entity, iotEvent.Id, $"{iotEvent.Number} {iotEvent.Title}", $"Follow-up {reference}", cancellationToken);
            return Results.Ok(iotEvent);
        });

    private static Task<IResult> ResolveAsync(
        string id, IotEventActionRequest? request, HttpContext context, IotEventService service, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (string.IsNullOrWhiteSpace(request?.Remarks) || request.Remarks.Trim().Length > 1000)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["Remarks"] = ["Say how it was resolved (at most 1000 characters)"] });
            }

            var iotEvent = await service.ResolveAsync(id, request.Remarks.Trim(), caller.Actor, caller.Allows(A360Actions.Edit), caller.ClientId, cancellationToken);
            await eventLogger.LogAsync(Entity, iotEvent.Id, $"{iotEvent.Number} {iotEvent.Title}", "Resolved", cancellationToken);
            return Results.Ok(iotEvent);
        });
}
