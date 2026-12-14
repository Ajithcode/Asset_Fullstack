using A360.Domain.Notifications;
using A360.Repository.Outbox;

namespace A360.SharedPlatform.Api.Common;

/// <summary>
/// Who is acting: a signed-in person (every key they are known by, lower case, and their roles) or another service.
/// Used by every engine of the service.
/// </summary>
public sealed record PlatformActor(string Name, IReadOnlyList<string> Keys, IReadOnlyList<string> Roles, bool FullAccess, bool IsService)
{
    public static PlatformActor System(string name) => new(name, [], [], true, true);

    /// <summary>The actor's "user:{key}" / "role:{name}" keys in lower case, as kept on assigned work.</summary>
    public IReadOnlyList<string> AssigneeKeys =>
        Keys.Select(k => "user:" + k.Trim().ToLowerInvariant()).Concat(Roles.Select(r => "role:" + r.Trim().ToLowerInvariant())).Distinct().ToList();

    /// <summary>True for a person known by one of these keys (lower case user id / sign-in id / user name / email).</summary>
    public bool IsRequesterOf(IEnumerable<string> requesterKeys) =>
        !IsService && requesterKeys.Intersect(Keys, StringComparer.OrdinalIgnoreCase).Any();
}

/// <summary>A refusal with the HTTP status the API answers with.</summary>
public sealed class PlatformException(int statusCode, string message) : Exception(message)
{
    public int StatusCode { get; } = statusCode;

    public static PlatformException NotFound(string message) => new(StatusCodes.Status404NotFound, message);
    public static PlatformException Conflict(string message) => new(StatusCodes.Status409Conflict, message);
    public static PlatformException Invalid(string message) => new(StatusCodes.Status400BadRequest, message);
    public static PlatformException Forbidden(string message) => new(StatusCodes.Status403Forbidden, message);
}

public static class PlatformNotifications
{
    /// <summary>Outbox message type of a <see cref="NotificationEvent"/> for the Notifications module (one handler for the whole service).</summary>
    public const string MessageType = "notifications.event";
}

/// <summary>Posts queued notifications of every engine to the Notifications module (HttpClient "Notifications", service token).</summary>
public sealed class PlatformNotificationsHandler(IHttpClientFactory httpClientFactory) : IOutboxHandler
{
    public const string ClientName = "Notifications";

    public string Type => PlatformNotifications.MessageType;

    public async Task HandleAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "api/notifications/events")
        {
            Content = JsonContent.Create(message.PayloadAs<NotificationEvent>())
        };
        request.Headers.Add("Idempotency-Key", message.Id);
        using var response = await httpClientFactory.CreateClient(ClientName).SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"Notifications answered {(int)response.StatusCode} {response.ReasonPhrase}", null, response.StatusCode);
        }
    }
}
