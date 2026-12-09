using A360.Domain.Entities;
using A360.Domain.Notifications;
using A360.Notifications.Domain.Entities;
using A360.Notifications.Repository.Repositories;
using A360.Repository.Activity;
using A360.Repository.Repositories;
using A360.Security;

namespace A360.Notifications.Api.Endpoints;

public sealed record SaveNotificationRuleRequest(
    string? Name, List<string>? EventTypes, List<string>? SourceModules, string? MinSeverity, List<string>? RecipientRoles,
    List<string>? RecipientUsers, List<string>? Channels, bool? Enabled);

public sealed record NotificationRuleResponse(
    string Id, string Name, IReadOnlyList<string> EventTypes, IReadOnlyList<string> SourceModules, string MinSeverity,
    IReadOnlyList<string> RecipientRoles, IReadOnlyList<string> RecipientUsers, IReadOnlyList<string> Channels, bool Enabled)
{
    public static NotificationRuleResponse FromEntity(NotificationRule r) =>
        new(r.Id, r.Name, r.EventTypes, r.SourceModules, r.MinSeverity, r.RecipientRoles, r.RecipientUsers, r.Channels, r.Enabled);
}

/// <summary>Who is told about which events, on which channels. Managing rules needs the Administration permission.</summary>
public static class NotificationRuleEndpoints
{
    public const string PermissionModule = "Administration";
    private const string EntityName = "NotificationRule";

    public static RouteGroupBuilder MapNotificationRuleEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/notification-rules").WithTags("NotificationRules");
        group.MapGet("", GetAllAsync).WithName("GetNotificationRules");
        group.MapGet("/options", () => Results.Ok(new
        {
            EventTypes = new[] { NotificationEventTypes.ExceptionRaised, NotificationEventTypes.OwnershipChangeDecided, NotificationEventTypes.CheckOutOverdue },
            Severities = NotificationSeverities.All,
            Channels = NotificationChannels.All
        })).WithName("GetNotificationRuleOptions");
        group.MapPost("", CreateAsync).WithName("CreateNotificationRule");
        group.MapPut("/{id}", UpdateAsync).WithName("UpdateNotificationRule");
        group.MapDelete("/{id}", DeleteAsync).WithName("DeleteNotificationRule");
        return group;
    }

    private static async Task<IResult?> DenyAsync(ICallerAccessProvider access, string action, CancellationToken cancellationToken) =>
        await access.GetAsync(cancellationToken) is { } caller
            ? caller.Allows(PermissionModule, action) ? null
                : Results.Json(new { message = $"Your role doesn't allow you to {action} in {PermissionModule}." }, statusCode: StatusCodes.Status403Forbidden)
            : Results.Json(new { message = "Your permissions could not be checked. Try again in a moment." }, statusCode: StatusCodes.Status503ServiceUnavailable);

    private static async Task<IResult> GetAllAsync(INotificationRuleRepository repository, ICurrentUserAccessor currentUser, CancellationToken cancellationToken) =>
        Results.Ok((await repository.SearchAsync(currentUser.GetCurrentUser()?.ClientId, cancellationToken)).Select(NotificationRuleResponse.FromEntity));

    private static Dictionary<string, string[]> Apply(NotificationRule rule, SaveNotificationRuleRequest request)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(request.Name)) errors["Name"] = ["Name is required"];
        var severity = request.MinSeverity is null ? NotificationSeverities.Info
            : NotificationSeverities.All.FirstOrDefault(s => s.Equals(request.MinSeverity.Trim(), StringComparison.OrdinalIgnoreCase));
        if (severity is null) errors["MinSeverity"] = [$"MinSeverity must be one of {string.Join(", ", NotificationSeverities.All)}"];
        var channels = (request.Channels ?? [NotificationChannels.InApp]).Select(c => NotificationChannels.All.FirstOrDefault(k => k.Equals(c?.Trim(), StringComparison.OrdinalIgnoreCase))).ToList();
        if (channels.Count == 0 || channels.Any(c => c is null)) errors["Channels"] = [$"Channels are {string.Join(", ", NotificationChannels.All)}"];
        static List<string> List(List<string>? values) => (values ?? []).Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (List(request.RecipientRoles).Count == 0 && List(request.RecipientUsers).Count == 0) errors["RecipientRoles"] = ["Name at least one role or user"];
        if (errors.Count > 0)
        {
            return errors;
        }

        rule.Name = request.Name!.Trim();
        rule.EventTypes = List(request.EventTypes);
        rule.SourceModules = List(request.SourceModules);
        rule.MinSeverity = severity!;
        rule.RecipientRoles = List(request.RecipientRoles);
        rule.RecipientUsers = List(request.RecipientUsers);
        rule.Channels = channels.OfType<string>().Distinct().ToList();
        rule.Enabled = request.Enabled ?? rule.Enabled;
        return errors;
    }

    private static async Task<IResult> CreateAsync(
        SaveNotificationRuleRequest request, INotificationRuleRepository repository, ICallerAccessProvider access, ICurrentUserAccessor currentUser,
        IEventLogger eventLogger, CancellationToken cancellationToken)
    {
        if (await DenyAsync(access, "create", cancellationToken) is { } denied) return denied;
        var user = currentUser.GetCurrentUser();
        var rule = new NotificationRule { ClientId = user?.ClientId, Status = "Active", CreatedAt = DateTime.UtcNow, CreatedBy = user?.UserName };
        if (Apply(rule, request) is { Count: > 0 } errors) return Results.ValidationProblem(errors);
        rule = await repository.CreateAsync(rule, cancellationToken);
        await eventLogger.LogAsync(EntityName, rule.Id, rule.Name, EventAction.Created, cancellationToken);
        return Results.Created($"/api/notification-rules/{rule.Id}", NotificationRuleResponse.FromEntity(rule));
    }

    private static async Task<IResult> UpdateAsync(
        string id, SaveNotificationRuleRequest request, INotificationRuleRepository repository, ICallerAccessProvider access,
        ICurrentUserAccessor currentUser, IEventLogger eventLogger, CancellationToken cancellationToken)
    {
        if (await DenyAsync(access, "edit", cancellationToken) is { } denied) return denied;
        if (!MongoObjectId.IsValid(id) || await repository.GetByIdAsync(id, cancellationToken) is not { IsDeleted: false } rule) return Results.NotFound();
        if (Apply(rule, request) is { Count: > 0 } errors) return Results.ValidationProblem(errors);
        rule.UpdatedAt = DateTime.UtcNow;
        rule.UpdatedBy = currentUser.GetCurrentUser()?.UserName;
        await repository.UpdateAsync(rule.Id, rule, cancellationToken);
        await eventLogger.LogAsync(EntityName, rule.Id, rule.Name, EventAction.Updated, cancellationToken);
        return Results.Ok(NotificationRuleResponse.FromEntity(rule));
    }

    private static async Task<IResult> DeleteAsync(
        string id, INotificationRuleRepository repository, ICallerAccessProvider access, ICurrentUserAccessor currentUser,
        IEventLogger eventLogger, CancellationToken cancellationToken)
    {
        if (await DenyAsync(access, "delete", cancellationToken) is { } denied) return denied;
        if (!MongoObjectId.IsValid(id) || await repository.GetByIdAsync(id, cancellationToken) is not { IsDeleted: false } rule) return Results.NotFound();
        rule.IsDeleted = true;
        rule.Enabled = false;
        rule.UpdatedAt = DateTime.UtcNow;
        rule.UpdatedBy = currentUser.GetCurrentUser()?.UserName;
        await repository.UpdateAsync(rule.Id, rule, cancellationToken);
        await eventLogger.LogAsync(EntityName, rule.Id, rule.Name, EventAction.Deleted, cancellationToken);
        return Results.NoContent();
    }
}
