using System.Text.RegularExpressions;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;
using A360.SharedPlatform.Api.Common;

namespace A360.SharedPlatform.Api.NotificationEngine.Escalation;

/// <summary>
/// An escalation policy (the Escalation screen's escalation rule). Module, Priority, TriggerCondition, TriggeringEvent and
/// WaitTimeUnit are kept as they are when left out. A level's EscalateTo (users, roles, recipient groups, addresses as typed)
/// is sorted into its Users / Roles / Groups / Addresses.
/// </summary>
public sealed record SaveEscalationPolicyRequest(
    string? Code, string? Name, string? Description, string? Status, List<EscalationLevel>? Levels, int? RepeatEveryMinutes, int? MaxRepeats,
    string? Module = null, string? Priority = null, string? TriggerCondition = null, string? TriggeringEvent = null, string? WaitTimeUnit = null,
    EscalationSettings? Settings = null);

public sealed record AlertActionRequest(string? Remarks);

public sealed record ResolveAlertsForEventRequest(string? EventId, string? Resolution);

public sealed record NotificationAlertSummary(
    string Id, string Number, string Title, string Severity, string EventType, string SourceModule, string? Reference, string? AssetId, string? Link,
    string RuleName, string PolicyCode, string Status, int Level, int Levels, DateTime RaisedAt, DateTime? NextEscalationAt, string? AcknowledgedBy,
    DateTime? AcknowledgedAt, string? ResolvedBy, DateTime? ResolvedAt, long Revision)
{
    public static NotificationAlertSummary From(NotificationAlert a) => new(
        a.Id, a.Number, a.Title, a.Severity, a.EventType, a.SourceModule, a.Reference, a.AssetId, a.Link, a.RuleName, a.PolicyCode,
        a.Status ?? NotificationAlertStatus.Open, a.Level, a.Levels.Count, a.RaisedAt, a.NextEscalationAt, a.AcknowledgedBy, a.AcknowledgedAt, a.ResolvedBy,
        a.ResolvedAt, a.Revision);
}

/// <summary>
/// Escalation: policies (who is told next, after how long, while an alert stays unacknowledged) and the alerts
/// themselves. Policies and the full alert list need the Shared Platform Services permission; people told about an alert
/// see it in "mine" and acknowledge or resolve it; a module resolves its event's alerts once the cause is fixed.
/// </summary>
public static class NotificationEscalationEndpoints
{
    private const string PolicyEntity = "EscalationPolicy";
    private const string AlertEntity = "NotificationAlert";

    public static void MapNotificationEscalationEndpoints(this IEndpointRouteBuilder routes)
    {
        var policies = routes.MapGroup("/api/notification-engine/escalation-policies").WithTags("Notification Engine · Escalation");
        policies.MapGet("", SearchPoliciesAsync).WithName("GetEscalationPolicies");
        policies.MapGet("/{id}", GetPolicyAsync).WithName("GetEscalationPolicy");
        policies.MapPost("", CreatePolicyAsync).WithName("CreateEscalationPolicy");
        policies.MapPut("/{id}", UpdatePolicyAsync).WithName("UpdateEscalationPolicy");
        policies.MapDelete("/{id}", DeletePolicyAsync).WithName("DeleteEscalationPolicy");

        var alerts = routes.MapGroup("/api/notification-engine/alerts").WithTags("Notification Engine · Escalation");
        alerts.MapGet("", SearchAlertsAsync).WithName("GetNotificationAlerts");
        alerts.MapGet("/mine", MineAsync).WithName("GetMyNotificationAlerts");
        alerts.MapGet("/mine/count", MineCountAsync).WithName("GetMyNotificationAlertCount");
        alerts.MapPost("/resolve-by-event", ResolveForEventAsync).WithName("ResolveNotificationAlertsForEvent");
        alerts.MapGet("/{id}", GetAlertAsync).WithName("GetNotificationAlert");
        alerts.MapPost("/{id}/acknowledge", AcknowledgeAsync).WithName("AcknowledgeNotificationAlert");
        alerts.MapPost("/{id}/resolve", ResolveAsync).WithName("ResolveNotificationAlert");
    }

    // ----- Policies -----

    private static Task<IResult> SearchPoliciesAsync(
        string? status, string? search, HttpContext context, EscalationPolicyRepository policies, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(await policies.SearchAsync(caller.ClientId, status, search, cancellationToken)), A360Actions.View);

    private static Task<IResult> GetPolicyAsync(
        string id, HttpContext context, EscalationPolicyRepository policies, NotificationRuleRepository rules, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            await policies.GetVisibleAsync(id, caller.ClientId, cancellationToken) is { } policy
                ? Results.Ok(new { Policy = policy, UsedByRules = await rules.NamesUsingPolicyAsync(policy.Code, cancellationToken) })
                : Results.NotFound(), A360Actions.View);

    private static Task<IResult> CreatePolicyAsync(
        SaveEscalationPolicyRequest request, HttpContext context, EscalationPolicyRepository policies, NotificationRuleRepository rules,
        NotificationTemplateRepository templates, NotificationNumbers numbers, PlatformUsers users, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var now = DateTime.UtcNow;
            var policy = new EscalationPolicy
            {
                Status = EscalationPolicyStatus.Active, ClientId = caller.ClientId, TenantId = caller.TenantId, CreatedAt = now, CreatedBy = caller.Actor.Name,
                UpdatedAt = now, UpdatedBy = caller.Actor.Name
            };
            if (await ApplyAsync(policy, request, policies, rules, templates, users, caller, cancellationToken) is { Count: > 0 } errors)
            {
                return Results.ValidationProblem(errors);
            }

            policy.Code ??= await numbers.PolicyAsync(caller.ClientId, cancellationToken);
            policy = await policies.CreateAsync(policy, cancellationToken);
            await eventLogger.LogAsync(PolicyEntity, policy.Id, $"{policy.Code} {policy.Name}", EventAction.Created, cancellationToken);
            return Results.Created($"/api/notification-engine/escalation-policies/{policy.Id}", policy);
        }, A360Actions.Create);

    private static Task<IResult> UpdatePolicyAsync(
        string id, SaveEscalationPolicyRequest request, HttpContext context, EscalationPolicyRepository policies, NotificationRuleRepository rules,
        NotificationTemplateRepository templates, PlatformUsers users, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await policies.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } policy || (policy.ClientId != caller.ClientId && !caller.Actor.FullAccess))
            {
                return Results.NotFound();
            }

            if (await ApplyAsync(policy, request, policies, rules, templates, users, caller, cancellationToken) is { Count: > 0 } errors)
            {
                return Results.ValidationProblem(errors);
            }

            policy.UpdatedAt = DateTime.UtcNow;
            policy.UpdatedBy = caller.Actor.Name;
            await policies.UpdateAsync(policy.Id, policy, cancellationToken);
            await eventLogger.LogAsync(PolicyEntity, policy.Id, $"{policy.Code} {policy.Name}", EventAction.Updated, cancellationToken);
            return Results.Ok(policy);
        }, A360Actions.Edit);

    private static Task<IResult> DeletePolicyAsync(
        string id, HttpContext context, EscalationPolicyRepository policies, NotificationRuleRepository rules, NotificationAlertRepository alerts,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await policies.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } policy || (policy.ClientId != caller.ClientId && !caller.Actor.FullAccess))
            {
                return Results.NotFound();
            }

            var usedBy = await rules.NamesUsingPolicyAsync(policy.Code, cancellationToken);
            var open = await alerts.CountOpenForPolicyAsync(policy.Code, cancellationToken);
            if (usedBy.Count + open > 0)
            {
                return Results.Conflict(new
                {
                    message = $"{policy.Code} is used by {usedBy.Count} rule(s) and {open} open alert(s). Set it Inactive (open alerts keep escalating) or change those rules first."
                });
            }

            policy.IsDeleted = true;
            policy.UpdatedAt = DateTime.UtcNow;
            policy.UpdatedBy = caller.Actor.Name;
            await policies.UpdateAsync(policy.Id, policy, cancellationToken);
            await eventLogger.LogAsync(PolicyEntity, policy.Id, $"{policy.Code} {policy.Name}", EventAction.Deleted, cancellationToken);
            return Results.NoContent();
        }, A360Actions.Delete);

    /// <summary>Checks a policy as saved through any screen and copies it onto <paramref name="policy"/>; the errors by field (none: applied).</summary>
    public static async Task<Dictionary<string, string[]>> ApplyAsync(
        EscalationPolicy policy, SaveEscalationPolicyRequest request, EscalationPolicyRepository policies, NotificationRuleRepository rules,
        NotificationTemplateRepository templates, PlatformUsers users, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        void Add(string field, string message) => errors[field] = errors.TryGetValue(field, out var list) ? [.. list, message] : [message];

        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > 150) Add("Name", "Name is required (at most 150 characters)");
        var code = string.IsNullOrWhiteSpace(request.Code) ? null : request.Code.Trim();
        if (code is not null && (code.Length > 30 || !Regex.IsMatch(code, "^[A-Za-z0-9][A-Za-z0-9_-]*$")))
            Add("Code", "Code is at most 30 letters, digits, '-' or '_'");
        else if (code is not null && policy.Code is not null && !code.Equals(policy.Code, StringComparison.OrdinalIgnoreCase)
                 && (await rules.NamesUsingPolicyAsync(policy.Code, cancellationToken)).Count > 0)
            Add("Code", "The code can't change while rules use it");
        else if (code is not null && !code.Equals(policy.Code, StringComparison.OrdinalIgnoreCase)
                 && await policies.CodeTakenAsync(code, caller.ClientId, policy.Id, cancellationToken))
            Add("Code", $"Code {code} is already used");
        var status = request.Status is null ? policy.Status ?? EscalationPolicyStatus.Active
            : EscalationPolicyStatus.All.FirstOrDefault(s => s.Equals(request.Status.Trim(), StringComparison.OrdinalIgnoreCase));
        if (status is null) Add("Status", $"Status is one of {string.Join(", ", EscalationPolicyStatus.All)}");
        var module = request.Module is null ? policy.Module : string.IsNullOrWhiteSpace(request.Module) ? null : request.Module.Trim();
        if (module?.Length > 100) Add("Module", "Module is at most 100 characters");
        var priority = request.Priority is null ? policy.Priority : NotificationPriorities.Canonical(request.Priority);
        if (request.Priority is not null && priority is null) Add("Priority", $"Priority is one of {string.Join(", ", NotificationPriorities.All)}");
        var trigger = request.TriggerCondition is null ? policy.TriggerCondition : string.IsNullOrWhiteSpace(request.TriggerCondition) ? null : request.TriggerCondition.Trim();
        if (trigger?.Length > 300) Add("TriggerCondition", "Trigger / condition is at most 300 characters");
        var triggeringEvent = request.TriggeringEvent is null ? policy.TriggeringEvent
            : string.IsNullOrWhiteSpace(request.TriggeringEvent) ? null : NotificationCatalog.EventCode(request.TriggeringEvent);
        if (triggeringEvent?.Length > 150) Add("TriggeringEvent", "Triggering event is at most 150 characters");
        var unit = request.WaitTimeUnit is null ? policy.WaitTimeUnit : EscalationWaitUnits.Canonical(request.WaitTimeUnit);
        if (unit is null) Add("WaitTimeUnit", $"Wait time unit is one of {string.Join(", ", EscalationWaitUnits.All)}");
        if (request.RepeatEveryMinutes is < 1 or > 10080) Add("RepeatEveryMinutes", "Repeat every 1 to 10080 minutes (a week), or not at all");
        if (request.MaxRepeats is < 0 or > 50) Add("MaxRepeats", "At most 50 repeats");

        var settings = request.Settings;
        if (settings is not null)
        {
            var type = EscalationTypes.All.FirstOrDefault(t => t.Equals(settings.Type?.Trim(), StringComparison.OrdinalIgnoreCase));
            var resetOn = EscalationResets.All.FirstOrDefault(t => t.Equals(settings.ResetOn?.Trim(), StringComparison.OrdinalIgnoreCase));
            var hours = EscalationWorkHours.All.FirstOrDefault(t => t.Equals(settings.WorkHours?.Trim(), StringComparison.OrdinalIgnoreCase));
            if (type is null) Add("Settings", $"Escalation type is one of {string.Join(", ", EscalationTypes.All)}");
            if (resetOn is null) Add("Settings", $"Reset on is one of {string.Join(", ", EscalationResets.All)}");
            if (hours is null) Add("Settings", $"Working hours are one of {string.Join(", ", EscalationWorkHours.All)}");
            settings = new EscalationSettings
            {
                Type = type ?? "", ResetOn = resetOn ?? "", WorkHours = hours ?? "", SkipWeekends = settings.SkipWeekends, NotifyPrevious = settings.NotifyPrevious
            };
        }

        var levels = (request.Levels ?? []).OrderBy(l => l.AfterMinutes).ToList();
        if (levels.Count is 0 or > 10) Add("Levels", "A policy has 1 to 10 levels");
        for (var i = 0; i < levels.Count; i++)
        {
            var level = levels[i];
            var label = $"Level {i + 1}";
            level.Level = i + 1;
            level.EscalateTo = NotificationRecipientParser.Split(level.EscalateTo);
            var sorted = await NotificationRecipientParser.ClassifyAsync(level.EscalateTo, users, cancellationToken);
            level.Users = List([.. level.Users ?? [], .. sorted.Users]);
            level.Roles = List([.. level.Roles ?? [], .. sorted.Roles]);
            level.Addresses = List([.. level.Addresses ?? [], .. sorted.Addresses]);
            var groups = List(level.Groups);
            if (groups.FirstOrDefault(g => NotificationRecipientGroups.Canonical(g) is null) is { } unknownGroup)
                Add("Levels", $"{label}: \"{unknownGroup}\" isn't a recipient group");
            level.Groups = List([.. groups.Select(NotificationRecipientGroups.Canonical).OfType<string>(), .. sorted.Groups]);
            var channels = (level.Channels ?? []).Select(NotificationCatalog.Channel).ToList();
            if (level.AfterMinutes is < 0 or > 43200) Add("Levels", $"{label}: starts 0 to 43200 minutes (30 days) after the alert is raised");
            if (i > 0 && level.AfterMinutes == levels[i - 1].AfterMinutes) Add("Levels", $"{label}: comes at the same time as level {i}");
            var next = i + 1 < levels.Count ? levels[i + 1].AfterMinutes : (int?)null;
            if (level.UntilMinutes is { } until && until <= level.AfterMinutes) Add("Levels", $"{label}: ends before it starts");
            else if (level.UntilMinutes is { } end && next is { } start && end != start)
                Add("Levels", $"{label}: ends at {NotificationWindows.Label(end)} but level {i + 2} starts at {NotificationWindows.Label(start)}");
            level.UntilMinutes ??= next;
            if (level.Users.Count + level.Roles.Count + level.Addresses.Count + level.Groups.Count == 0 && !level.NotifyPrevious)
                Add("Levels", $"{label}: name who it escalates to");
            if (level.Addresses.Any(a => !NotificationDirectory.IsEmail(a) && !NotificationDirectory.IsPhone(a))) Add("Levels", $"{label}: addresses are email addresses or phone numbers");
            if (channels.Count == 0 || channels.Any(c => c is null)) Add("Levels", $"{label}: channels are one or more of {string.Join(", ", NotificationChannelNames.All)}");
            level.Channels = channels.OfType<string>().Distinct().ToList();
            level.TemplateCode = string.IsNullOrWhiteSpace(level.TemplateCode) ? null : level.TemplateCode.Trim();
            if (level.TemplateCode is not null)
            {
                if (await templates.GetByCodeAsync(level.TemplateCode, caller.ClientId, cancellationToken) is { } template) level.TemplateCode = template.Code;
                else Add("Levels", $"{label}: there is no template {level.TemplateCode}");
            }
        }

        if (errors.Count > 0)
        {
            return errors;
        }

        policy.Code = code ?? policy.Code!;  // null for a new policy until it is numbered
        policy.Name = request.Name!.Trim();
        policy.Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();
        policy.Status = status;
        policy.Levels = levels;
        policy.RepeatEveryMinutes = request.RepeatEveryMinutes;
        policy.MaxRepeats = request.MaxRepeats ?? policy.MaxRepeats;
        policy.Module = module;
        policy.Priority = priority;
        policy.TriggerCondition = trigger;
        policy.TriggeringEvent = triggeringEvent;
        policy.WaitTimeUnit = unit!;
        policy.Settings = settings ?? policy.Settings;
        return errors;
    }

    // ----- Alerts -----

    private static Task<IResult> SearchAlertsAsync(
        string? status, string? severity, string? eventType, string? sourceModule, string? reference, string? search, int? limit, HttpContext context,
        NotificationAlertRepository alerts, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok((await alerts.SearchAsync(new NotificationAlertQuery(caller.ClientId, status, severity, eventType, sourceModule, reference, search,
                Limit: limit ?? 200), cancellationToken)).Select(NotificationAlertSummary.From)), A360Actions.View);

    /// <summary>Alerts sent to me or a role of mine; open ones by default (status=any for all).</summary>
    private static Task<IResult> MineAsync(
        string? status, int? limit, HttpContext context, NotificationAlertRepository alerts, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var wanted = string.Equals(status, "any", StringComparison.OrdinalIgnoreCase) ? null : status ?? NotificationAlertStatus.Open;
            return Results.Ok((await alerts.SearchAsync(new NotificationAlertQuery(caller.ClientId, wanted, RecipientKeys: caller.Actor.AssigneeKeys,
                Limit: limit ?? 200), cancellationToken)).Select(NotificationAlertSummary.From));
        });

    private static Task<IResult> MineCountAsync(
        HttpContext context, NotificationAlertRepository alerts, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(new
            {
                Open = (await alerts.SearchAsync(new NotificationAlertQuery(caller.ClientId, NotificationAlertStatus.Open, RecipientKeys: caller.Actor.AssigneeKeys,
                    Limit: 1000), cancellationToken)).Count
            }));

    private static Task<IResult> GetAlertAsync(
        string id, HttpContext context, NotificationAlertRepository alerts, NotificationDeliveryRepository deliveries, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await alerts.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } alert
                || !NotificationAlertService.IsRecipient(alert, caller.Actor, caller.Allows(A360Actions.View)))
            {
                return Results.NotFound();
            }

            var sent = caller.Allows(A360Actions.View)
                ? (await deliveries.SearchAsync(new NotificationDeliveryQuery(caller.ClientId, AlertId: alert.Id, Limit: 500), cancellationToken))
                    .Select(NotificationDeliveryResponse.From).ToList()
                : null;
            return Results.Ok(new { Alert = alert, Deliveries = sent });
        });

    private static Task<IResult> AcknowledgeAsync(
        string id, AlertActionRequest? request, HttpContext context, NotificationAlertService service, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var alert = await service.AcknowledgeAsync(id, request?.Remarks, caller.Actor, caller.Allows(A360Actions.Edit), caller.ClientId, cancellationToken);
            await eventLogger.LogAsync(AlertEntity, alert.Id, $"{alert.Number} {alert.Title}", "Acknowledged", cancellationToken);
            return Results.Ok(NotificationAlertSummary.From(alert));
        });

    private static Task<IResult> ResolveAsync(
        string id, AlertActionRequest? request, HttpContext context, NotificationAlertService service, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (string.IsNullOrWhiteSpace(request?.Remarks))
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["Remarks"] = ["Say how it was resolved"] });
            }

            var alert = await service.ResolveAsync(id, request.Remarks.Trim(), caller.Actor, caller.Allows(A360Actions.Edit), caller.ClientId, cancellationToken);
            await eventLogger.LogAsync(AlertEntity, alert.Id, $"{alert.Number} {alert.Title}", "Resolved", cancellationToken);
            return Results.Ok(NotificationAlertSummary.From(alert));
        });

    /// <summary>A module (service token) or a manager resolves every open alert of an event once its cause is fixed.</summary>
    private static Task<IResult> ResolveForEventAsync(
        ResolveAlertsForEventRequest request, HttpContext context, NotificationAlertService service, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (string.IsNullOrWhiteSpace(request.EventId))
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["EventId"] = ["EventId is required"] });
            }

            var resolved = await service.ResolveForEventAsync(request.EventId, request.Resolution?.Trim() is { Length: > 0 } text ? text : "Resolved by the module.",
                caller.Actor, caller.ClientId, cancellationToken);
            return Results.Ok(resolved.Select(NotificationAlertSummary.From));
        }, A360Actions.Edit);

    private static List<string> List(List<string>? values) =>
        (values ?? []).Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
}
