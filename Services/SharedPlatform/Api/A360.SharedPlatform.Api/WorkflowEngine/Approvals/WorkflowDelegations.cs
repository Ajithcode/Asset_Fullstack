using System.Globalization;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;

namespace A360.SharedPlatform.Api.WorkflowEngine.Approvals;

/// <summary>Someone's approvals the caller may decide for now.</summary>
/// <param name="From">Who handed over.</param>
/// <param name="WorkflowCode">None = every workflow.</param>
/// <param name="UserKeys">Every key of that person, lower case.</param>
/// <param name="AssigneeKeys">"user:" / "role:" keys their tasks are assigned to.</param>
public sealed record DelegatedAccess(string From, string? WorkflowCode, IReadOnlyList<string> UserKeys, IReadOnlyList<string> AssigneeKeys)
{
    /// <summary>An approval of theirs, unless they may not decide it themselves because they asked for it.</summary>
    public bool Covers(WorkflowTask task) =>
        task.Kind == WorkflowStepTypes.Approval
        && (WorkflowCode is null || WorkflowCode.Equals(task.DefinitionCode, StringComparison.OrdinalIgnoreCase))
        && task.AssigneeKeys.Intersect(AssigneeKeys).Any()
        && (task.AllowRequesterDecision || !task.RequestedByKeys.Intersect(UserKeys, StringComparer.OrdinalIgnoreCase).Any());
}

/// <summary>Whose approvals a person may decide now. The other person's keys and role are read afresh, so someone who left or changed role hands nothing on.</summary>
public sealed class WorkflowDelegations(WorkflowDelegationRepository delegations, PlatformUsers users, TimeProvider? clock = null)
{
    public DateTime Now() => (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;

    public async Task<IReadOnlyList<DelegatedAccess>> ForAsync(PlatformActor actor, string? clientId, CancellationToken cancellationToken)
    {
        if (actor.IsService)
        {
            return [];
        }

        var access = new List<DelegatedAccess>();
        foreach (var delegation in await delegations.ActiveToAsync(clientId, actor.Keys, Now(), cancellationToken))
        {
            if (await users.FindAsync(delegation.FromUser, cancellationToken) is not { } from) continue;
            var keys = KeysOf(from);
            access.Add(new DelegatedAccess(from.Name ?? from.Key, delegation.WorkflowCode, keys, WorkflowTask.KeysOf(keys, from.Role is null ? [] : [from.Role])));
        }

        return access;
    }

    public static List<string> KeysOf(PlatformUser user) =>
        new[] { user.Key, user.UserId, user.UserName, user.Email }.OfType<string>().Select(k => k.Trim().ToLowerInvariant()).Distinct().ToList();
}

/// <param name="To">* The delegate: user id, user name or email.</param>
/// <param name="Workflow">Code of the one workflow; none = every workflow.</param>
/// <param name="From">* First day, yyyy-MM-dd.</param>
/// <param name="Until">* Last day, yyyy-MM-dd.</param>
/// <param name="UtcOffsetMinutes">The browser's offset from UTC, for where those days begin and end.</param>
public sealed record SaveDelegationRequest(string? To, string? Workflow, string? From, string? Until, string? Reason, int? UtcOffsetMinutes);

public sealed record DelegationResponse(string Id, string To, string? WorkflowCode, string? Workflow, string From, string Until, string? Reason, string Status)
{
    public static DelegationResponse Of(WorkflowDelegation d, DateTime now) =>
        new(d.Id, d.ToName, d.WorkflowCode, d.WorkflowName, d.FromDay, d.UntilDay, d.Reason, d.State(now));
}

/// <summary>Approvals › Delegation: a person's own delegations. Signing in is enough: everyone manages only theirs.</summary>
public static class WorkflowDelegationEndpoints
{
    private const string EntityName = "WorkflowDelegation";

    public static void MapWorkflowDelegationEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/workflow-engine/delegations").WithTags("Workflow Engine · Approvals");
        group.MapGet("", ListAsync).WithName("GetWorkflowDelegations");
        group.MapPost("", CreateAsync).WithName("CreateWorkflowDelegation");
        group.MapPost("/{id}/end", EndAsync).WithName("EndWorkflowDelegation");
    }

    private static Task<IResult> ListAsync(
        HttpContext context, WorkflowDelegationRepository delegations, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok((await delegations.FromAsync(caller.ClientId, caller.Actor.Keys, cancellationToken)).Select(d => DelegationResponse.Of(d, DateTime.UtcNow))));

    private static Task<IResult> CreateAsync(
        SaveDelegationRequest request, HttpContext context, WorkflowDelegationRepository delegations, WorkflowDefinitionRepository definitions,
        PlatformUsers users, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (caller.Actor.IsService) return PlatformAccess.Forbidden("Only a person can delegate their approvals.");
            var errors = new Dictionary<string, string[]>();
            var now = DateTime.UtcNow;
            static bool Day(string? text, out DateOnly day) => DateOnly.TryParseExact(text?.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out day);
            var offset = TimeSpan.FromMinutes(Math.Clamp(request.UtcOffsetMinutes ?? 0, -14 * 60, 14 * 60));
            DateTime Start(DateOnly day) => DateTime.SpecifyKind(day.ToDateTime(TimeOnly.MinValue), DateTimeKind.Utc) - offset;

            var to = string.IsNullOrWhiteSpace(request.To) ? null : await users.FindAsync(request.To, cancellationToken);
            if (string.IsNullOrWhiteSpace(request.To)) errors["To"] = ["Select a delegate"];
            else if (to is null) errors["To"] = [$"There is no active user {request.To.Trim()}"];
            else if (WorkflowDelegations.KeysOf(to).Intersect(caller.Actor.Keys, StringComparer.OrdinalIgnoreCase).Any()) errors["To"] = ["Choose someone other than yourself"];
            if (!Day(request.From, out var from)) errors["From"] = ["Give the first day"];
            if (!Day(request.Until, out var until)) errors["Until"] = ["Give the last day"];
            else if (until < from) errors["Until"] = ["The last day must not be before the first"];
            else if (Start(until.AddDays(1)) <= now) errors["Until"] = ["The last day is already over"];
            if (request.Reason?.Length > 500) errors["Reason"] = ["The reason is at most 500 characters"];
            WorkflowDefinition? workflow = null;
            if (!string.IsNullOrWhiteSpace(request.Workflow)
                && (workflow = await definitions.GetByCodeAsync(request.Workflow, caller.ClientId, cancellationToken)) is null)
                errors["Workflow"] = [$"There is no workflow {request.Workflow.Trim()}"];
            if (errors.Count > 0)
            {
                return Results.ValidationProblem(errors);
            }

            var delegation = await delegations.CreateAsync(new WorkflowDelegation
            {
                FromUser = caller.Actor.Name, FromKeys = caller.Actor.Keys.ToList(), ToUser = to!.Key, ToName = to.Name ?? to.Key, ToKeys = WorkflowDelegations.KeysOf(to),
                WorkflowCode = workflow?.Code, WorkflowName = workflow?.Name, FromDay = from.ToString("yyyy-MM-dd"), UntilDay = until.ToString("yyyy-MM-dd"),
                StartsAt = Start(from), EndsAt = Start(until.AddDays(1)), Reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim(),
                ClientId = caller.ClientId, TenantId = caller.TenantId, CreatedAt = now, CreatedBy = caller.Actor.Name, UpdatedAt = now, UpdatedBy = caller.Actor.Name
            }, cancellationToken);
            await eventLogger.LogAsync(EntityName, delegation.Id, $"{caller.Actor.Name} → {delegation.ToName}, {delegation.FromDay} to {delegation.UntilDay}", EventAction.Created, cancellationToken);
            return Results.Created($"/api/workflow-engine/delegations/{delegation.Id}", DelegationResponse.Of(delegation, now));
        });

    private static Task<IResult> EndAsync(
        string id, HttpContext context, WorkflowDelegationRepository delegations, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await delegations.GetForAsync(id, caller.ClientId, cancellationToken) is not { } delegation
                || !(caller.Actor.FullAccess || delegation.FromKeys.Intersect(caller.Actor.Keys, StringComparer.OrdinalIgnoreCase).Any()))
            {
                return Results.NotFound();
            }

            var now = DateTime.UtcNow;
            if (delegation.State(now) != "Ended")
            {
                delegation.EndedAt = now;
                delegation.UpdatedAt = now;
                delegation.UpdatedBy = caller.Actor.Name;
                await delegations.UpdateAsync(delegation.Id, delegation, cancellationToken);
                await eventLogger.LogAsync(EntityName, delegation.Id, $"{delegation.FromUser} → {delegation.ToName} ended", EventAction.Updated, cancellationToken);
            }

            return Results.Ok(DelegationResponse.Of(delegation, now));
        });
}
