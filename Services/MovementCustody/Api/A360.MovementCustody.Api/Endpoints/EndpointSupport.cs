using A360.Domain.Entities;
using A360.Security;

namespace A360.MovementCustody.Api.Endpoints;

internal static class EndpointSupport
{
    /// <summary>Name recorded as the actor of a change.</summary>
    public static string Actor(ICurrentUserAccessor accessor) =>
        accessor.GetCurrentUser()?.UserName is { Length: > 0 } name ? name : "system";

    /// <summary>A signed-in user tied to a client only sees that client's records; others may pass clientId.</summary>
    public static string? ClientScope(ICurrentUserAccessor accessor, string? requested) =>
        accessor.GetCurrentUser()?.ClientId is { Length: > 0 } clientId ? clientId : requested;

    /// <summary>False for deleted records and for records of another client than the signed-in user's.</summary>
    public static bool Visible(BaseEntity? entity, ICurrentUserAccessor accessor)
    {
        if (entity is null || entity.IsDeleted)
        {
            return false;
        }

        var clientId = accessor.GetCurrentUser()?.ClientId;
        return string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(entity.ClientId) || entity.ClientId == clientId;
    }

    public static void Stamp(BaseEntity entity, ICurrentUserAccessor accessor)
    {
        entity.UpdatedBy = Actor(accessor);
        entity.UpdatedAt = DateTime.UtcNow;
    }

    public static IResult Conflict(string field, string message) =>
        Results.ValidationProblem(new Dictionary<string, string[]> { [field] = [message] }, statusCode: StatusCodes.Status409Conflict);

    public static IResult InvalidId(string what) =>
        Results.BadRequest(new { message = $"Invalid {what} id." });
}
