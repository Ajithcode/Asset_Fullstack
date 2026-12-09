using A360.Domain.Notifications;
using A360.Notifications.Api.Delivery;
using A360.Notifications.Domain.Entities;
using A360.Notifications.Repository.Repositories;
using A360.Security;

namespace A360.Notifications.Api.Endpoints;

public sealed record NotificationResponse(
    string Id, string EventType, string SourceModule, string Title, string? Message, string Severity, string? AssetId,
    string? Reference, string? Link, string RecipientType, string Recipient, DateTime OccurredAt, bool Read);

/// <summary>
/// Notifications: other services post events (service token only); each signed-in user reads their own inbox, which
/// holds what was sent to them by id / user name and to any of their roles. Reading needs no module permission.
/// </summary>
public static class NotificationEndpoints
{
    public static RouteGroupBuilder MapNotificationEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/notifications").WithTags("Notifications");
        group.MapPost("/events", ReceiveAsync).WithName("ReceiveNotificationEvent");
        group.MapGet("/mine", GetMineAsync).WithName("GetMyNotifications");
        group.MapGet("/mine/unread-count", CountUnreadAsync).WithName("GetMyUnreadNotificationCount");
        group.MapPost("/mine/read-all", ReadAllAsync).WithName("ReadAllMyNotifications");
        group.MapPost("/{id}/read", ReadAsync).WithName("ReadNotification");
        return group;
    }

    private static async Task<IResult> ReceiveAsync(NotificationEvent? notificationEvent, HttpContext context, NotificationRouter router, CancellationToken cancellationToken)
    {
        if (context.User.FindFirst(A360ClaimTypes.Service) is null)
        {
            return Results.Json(new { message = "Only other Asset360 services may post notification events." }, statusCode: StatusCodes.Status403Forbidden);
        }

        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(notificationEvent?.EventId)) errors["EventId"] = ["EventId is required"];
        if (string.IsNullOrWhiteSpace(notificationEvent?.EventType)) errors["EventType"] = ["EventType is required"];
        if (string.IsNullOrWhiteSpace(notificationEvent?.Title) || notificationEvent.Title.Length > 300) errors["Title"] = ["Title is required (at most 300 characters)"];
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        return Results.Ok(await router.DispatchAsync(notificationEvent! with { SourceModule = notificationEvent.SourceModule ?? "Unknown" }, cancellationToken));
    }

    /// <summary>The caller as a recipient: user id, sign-in id and user name; roles from Administration (falls back to the token's role).</summary>
    internal static async Task<NotificationReader?> ReaderAsync(HttpContext context, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken)
    {
        var user = currentUser.GetCurrentUser();
        var keys = new[] { user?.UserId, user?.Id, user?.UserName, context.User.FindFirst(A360ClaimTypes.Email)?.Value }
            .Where(key => !string.IsNullOrWhiteSpace(key)).Select(key => key!).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (keys.Count == 0)
        {
            return null;
        }

        var roles = (await access.GetAsync(cancellationToken))?.Roles ?? [];
        if (roles.Count == 0 && context.User.FindFirst(A360ClaimTypes.Role)?.Value is { Length: > 0 } role)
        {
            roles = [role];
        }

        return new NotificationReader(keys, roles, user?.ClientId);
    }

    private static NotificationResponse Response(Notification n, NotificationReader reader) => new(
        n.Id, n.EventType, n.SourceModule, n.Title, n.Message, n.Severity, n.AssetId, n.Reference, n.Link, n.RecipientType, n.Recipient,
        n.OccurredAt, n.ReadBy.Any(key => reader.UserKeys.Contains(key, StringComparer.OrdinalIgnoreCase)));

    private static async Task<IResult> GetMineAsync(
        bool? unreadOnly, int? limit, HttpContext context, INotificationRepository repository, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken)
    {
        if (await ReaderAsync(context, currentUser, access, cancellationToken) is not { } reader)
        {
            return Results.Unauthorized();
        }

        return Results.Ok((await repository.GetForAsync(reader, unreadOnly == true, limit ?? 50, cancellationToken)).Select(n => Response(n, reader)));
    }

    private static async Task<IResult> CountUnreadAsync(
        HttpContext context, INotificationRepository repository, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        await ReaderAsync(context, currentUser, access, cancellationToken) is { } reader
            ? Results.Ok(new { unread = await repository.CountUnreadAsync(reader, cancellationToken) })
            : Results.Unauthorized();

    private static async Task<IResult> ReadAsync(
        string id, HttpContext context, INotificationRepository repository, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken)
    {
        if (await ReaderAsync(context, currentUser, access, cancellationToken) is not { } reader)
        {
            return Results.Unauthorized();
        }

        if (!A360.Repository.Repositories.MongoObjectId.IsValid(id))
        {
            return Results.NotFound();
        }

        await repository.MarkReadAsync(reader, id, cancellationToken);
        return Results.NoContent();
    }

    private static async Task<IResult> ReadAllAsync(
        HttpContext context, INotificationRepository repository, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        await ReaderAsync(context, currentUser, access, cancellationToken) is { } reader
            ? Results.Ok(new { read = await repository.MarkReadAsync(reader, null, cancellationToken) })
            : Results.Unauthorized();
}
