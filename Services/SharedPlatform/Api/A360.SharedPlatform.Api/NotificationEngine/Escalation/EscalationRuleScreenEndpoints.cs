using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;
using A360.SharedPlatform.Api.Common;

namespace A360.SharedPlatform.Api.NotificationEngine.Escalation;

/// <summary>
/// An escalation level row: L1 "Escalate to…", its channels (Email, SMS, In-App), and its window in the rule's wait time unit:
/// From 0 To 4 ("0 – 4 hours"); the last level may leave To out ("&gt; 4 hours"). From may be left out after the first level:
/// it starts where the level before ends.
/// </summary>
public sealed record EscalationRuleLevelRequest(List<string>? EscalateTo, List<string>? Channels, double? From, double? To, string? TemplateCode = null);

/// <summary>
/// The Create Escalation Rule form: Rule Name, Module, Priority, Trigger / Condition, Triggering Event, Wait Time Unit
/// (Minutes, Hours, Days), Status, Escalation Levels; Description, RepeatEveryMinutes and MaxRepeats are optional.
/// </summary>
public sealed record EscalationRuleFormRequest(
    string? Name, string? Module, string? Priority, string? TriggerCondition, string? TriggeringEvent, string? WaitTimeUnit, string? Status,
    List<EscalationRuleLevelRequest>? Levels, string? Description, int? RepeatEveryMinutes, int? MaxRepeats, EscalationSettings? Settings = null);

public sealed record EscalationRuleLevel(
    int Level, string Label, IReadOnlyList<string> EscalateTo, IReadOnlyList<string> Channels, IReadOnlyList<string> ChannelLabels, double From, double? To,
    string Window, string? TemplateCode, IReadOnlyList<string> Users, IReadOnlyList<string> Roles, IReadOnlyList<string> Groups, IReadOnlyList<string> Addresses);

/// <summary>An escalation rule: the list row (Rule Name, Module, Trigger / Condition, Escalation Levels "L1 → L2 → L3", Status) and the form's fields.</summary>
public sealed record EscalationRuleResponse(
    string Id, string Code, string Name, string? Module, string? Priority, string? TriggerCondition, string? TriggeringEvent, string? TriggeringEventLabel,
    string WaitTimeUnit, string EscalationLevels, int LevelCount, string Status, string? Description, IReadOnlyList<EscalationRuleLevel> Levels,
    int? RepeatEveryMinutes, int MaxRepeats, DateTime? CreatedAt, string? CreatedBy, DateTime? UpdatedAt, string? UpdatedBy, EscalationSettings Settings)
{
    public static EscalationRuleResponse From(EscalationPolicy p)
    {
        var per = EscalationWaitUnits.MinutesPer(p.WaitTimeUnit);
        var unit = p.WaitTimeUnit.ToLowerInvariant();
        double InUnit(int minutes) => Math.Round((double)minutes / per, 2);
        var levels = p.Levels.OrderBy(l => l.AfterMinutes).Select(l =>
        {
            var from = InUnit(l.AfterMinutes);
            double? to = l.UntilMinutes is { } until ? InUnit(until) : null;
            return new EscalationRuleLevel(
                l.Level, $"L{l.Level}", l.EscalateTo.Count > 0 ? l.EscalateTo : [.. l.Groups, .. l.Users, .. l.Roles, .. l.Addresses], l.Channels,
                l.Channels.Select(NotificationCatalog.ChannelLabel).ToList(), from, to, to is null ? $"> {from:0.##} {unit}" : $"{from:0.##} – {to:0.##} {unit}",
                l.TemplateCode, l.Users, l.Roles, l.Groups, l.Addresses);
        }).ToList();
        return new EscalationRuleResponse(
            p.Id, p.Code, p.Name, p.Module, p.Priority, p.TriggerCondition, p.TriggeringEvent,
            p.TriggeringEvent is null ? null : NotificationCatalog.EventLabel(p.TriggeringEvent), p.WaitTimeUnit, string.Join(" → ", levels.Select(l => l.Label)),
            levels.Count, p.Status ?? EscalationPolicyStatus.Active, p.Description, levels, p.RepeatEveryMinutes, p.MaxRepeats, p.CreatedAt, p.CreatedBy, p.UpdatedAt,
            p.UpdatedBy, p.Settings ?? new EscalationSettings());
    }
}

/// <summary>
/// Notification Engine › Escalation screen: escalation rules (escalation policies with a module, trigger and levels L1, L2 …
/// with time windows), their list and tiles, form options, get / create / update / delete. A rule with a triggering
/// event raises its own alert when that event comes; its levels escalate it until someone acknowledges it. Reading needs
/// the Shared Platform Services view permission; changes need create / edit / delete.
/// </summary>
public static class EscalationRuleScreenEndpoints
{
    private const string Route = "/api/notification-engine/escalation-rules";
    private const string EntityName = "EscalationPolicy";

    public static void MapEscalationRuleScreenEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup(Route).WithTags("Notification Engine · Escalation");
        group.MapGet("", ListAsync).WithName("GetEscalationRules");
        group.MapGet("/summary", SummaryAsync).WithName("GetEscalationRuleSummary");
        group.MapGet("/form-options", FormOptions).WithName("GetEscalationRuleFormOptions");
        group.MapGet("/{id}", GetAsync).WithName("GetEscalationRule");
        group.MapPost("", CreateAsync).WithName("CreateEscalationRule");
        group.MapPut("/{id}", UpdateAsync).WithName("UpdateEscalationRule");
        group.MapDelete("/{id}", DeleteAsync).WithName("DeleteEscalationRule");
        group.MapPost("/{id}/status", StatusAsync).WithName("SetEscalationRuleStatus");
    }

    /// <summary>The list: search (name, code, trigger, event, module), module, priority and status; paged.</summary>
    private static Task<IResult> ListAsync(
        string? search, string? module, string? priority, string? status, int? page, int? pageSize, HttpContext context, EscalationPolicyRepository policies,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var rows = (await policies.SearchAsync(caller.ClientId, null, null, cancellationToken))
                .Select(EscalationRuleResponse.From)
                .Where(r => NotificationRuleScreen.Has(r.Module, module) && NotificationRuleScreen.Has(r.Priority, priority) && NotificationRuleScreen.Has(r.Status, status)
                            && (string.IsNullOrWhiteSpace(search) || new[] { r.Name, r.Code, r.TriggerCondition, r.TriggeringEvent, r.TriggeringEventLabel, r.Module }
                                .Any(v => v?.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase) == true)))
                .OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToList();
            return Results.Ok(NotificationPage<EscalationRuleResponse>.Slice(rows, page, pageSize));
        }, A360Actions.View);

    /// <summary>Tiles: Total Escalation Rules, Active, Paused, Inactive, and over the last <c>days</c> (30 by default) the alerts
    /// Breached, the average minutes until someone acknowledged or resolved an alert, and the share of resolved alerts their module resolved itself.</summary>
    private static Task<IResult> SummaryAsync(
        int? days, HttpContext context, EscalationPolicyRepository policies, NotificationAlertRepository alerts, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var all = await policies.SearchAsync(caller.ClientId, null, null, cancellationToken);
            var period = Math.Clamp(days ?? 30, 1, 365);
            var since = DateTime.UtcNow.AddDays(-period);
            var outcomes = await alerts.OutcomesAsync(caller.ClientId, since, cancellationToken);
            var handled = outcomes.Select(o => (o.AcknowledgedAt ?? o.ResolvedAt) - o.RaisedAt).OfType<TimeSpan>().Select(t => t.TotalMinutes).ToList();
            var resolved = outcomes.Count(o => o.ResolvedAt is not null);
            return Results.Ok(new
            {
                AverageMinutes = handled.Count == 0 ? (double?)null : Math.Round(handled.Average(), 1),
                AutoResolvedPercent = resolved == 0 ? (double?)null : Math.Round(100.0 * outcomes.Count(o => o.AutoResolved) / resolved, 1),
                TotalEscalationRules = all.Count, ActiveRules = all.Count(p => (p.Status ?? EscalationPolicyStatus.Active) == EscalationPolicyStatus.Active),
                PausedRules = all.Count(p => p.Status == EscalationPolicyStatus.Paused), InactiveRules = all.Count(p => p.Status == EscalationPolicyStatus.Inactive),
                Breached = await alerts.CountBreachedAsync(caller.ClientId, since, cancellationToken), BreachedDays = period,
                OpenAlerts = (await alerts.SearchAsync(new NotificationAlertQuery(caller.ClientId, NotificationAlertStatus.Open, Limit: 1000), cancellationToken)).Count
            });
        }, A360Actions.View);

    private static IResult FormOptions() => Results.Ok(new
    {
        Modules = NotificationCatalog.Modules,
        Priorities = NotificationPriorities.All,
        DefaultPriority = NotificationPriorities.High,
        WaitTimeUnits = EscalationWaitUnits.All,
        DefaultWaitTimeUnit = EscalationWaitUnits.Hours,
        Statuses = EscalationPolicyStatus.All,
        Events = NotificationCatalog.Events,
        Channels = NotificationChannelNames.All.Select(c => new { Value = c, Label = NotificationCatalog.ChannelLabel(c) }),
        RecipientGroups = NotificationRecipientGroups.All,
        MaxLevels = 10
    });

    private static Task<IResult> GetAsync(
        string id, HttpContext context, EscalationPolicyRepository policies, NotificationRuleRepository rules, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            await policies.GetVisibleAsync(id, caller.ClientId, cancellationToken) is { } policy
                ? Results.Ok(new { Rule = EscalationRuleResponse.From(policy), UsedByRules = await rules.NamesUsingPolicyAsync(policy.Code, cancellationToken) })
                : Results.NotFound(), A360Actions.View);

    private static Task<IResult> CreateAsync(
        EscalationRuleFormRequest request, HttpContext context, EscalationPolicyRepository policies, NotificationRuleRepository rules,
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
            var (save, errors) = Form(request, policy);
            Merge(errors, await NotificationEscalationEndpoints.ApplyAsync(policy, save, policies, rules, templates, users, caller, cancellationToken));
            if (errors.Count > 0)
            {
                return Results.ValidationProblem(errors);
            }

            policy.Code ??= await numbers.PolicyAsync(caller.ClientId, cancellationToken);
            policy = await policies.CreateAsync(policy, cancellationToken);
            await eventLogger.LogAsync(EntityName, policy.Id, $"{policy.Code} {policy.Name}", EventAction.Created, cancellationToken);
            return Results.Created($"{Route}/{policy.Id}", EscalationRuleResponse.From(policy));
        }, A360Actions.Create);

    private static Task<IResult> UpdateAsync(
        string id, EscalationRuleFormRequest request, HttpContext context, EscalationPolicyRepository policies, NotificationRuleRepository rules,
        NotificationTemplateRepository templates, PlatformUsers users, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await policies.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } policy || (policy.ClientId != caller.ClientId && !caller.Actor.FullAccess))
            {
                return Results.NotFound();
            }

            var (save, errors) = Form(request, policy);
            Merge(errors, await NotificationEscalationEndpoints.ApplyAsync(policy, save, policies, rules, templates, users, caller, cancellationToken));
            if (errors.Count > 0)
            {
                return Results.ValidationProblem(errors);
            }

            policy.UpdatedAt = DateTime.UtcNow;
            policy.UpdatedBy = caller.Actor.Name;
            await policies.UpdateAsync(policy.Id, policy, cancellationToken);
            await eventLogger.LogAsync(EntityName, policy.Id, $"{policy.Code} {policy.Name}", EventAction.Updated, cancellationToken);
            return Results.Ok(EscalationRuleResponse.From(policy));
        }, A360Actions.Edit);

    private static Task<IResult> StatusAsync(
        string id, NotificationRuleStatusRequest request, HttpContext context, EscalationPolicyRepository policies, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await policies.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } policy || (policy.ClientId != caller.ClientId && !caller.Actor.FullAccess))
            {
                return Results.NotFound();
            }

            var status = EscalationPolicyStatus.All.FirstOrDefault(s => s.Equals(request.Status?.Trim(), StringComparison.OrdinalIgnoreCase));
            if (status is null) return Results.ValidationProblem(new Dictionary<string, string[]> { ["Status"] = [$"Status is one of {string.Join(", ", EscalationPolicyStatus.All)}"] });
            policy.Status = status;
            policy.UpdatedAt = DateTime.UtcNow;
            policy.UpdatedBy = caller.Actor.Name;
            await policies.UpdateAsync(policy.Id, policy, cancellationToken);
            await eventLogger.LogAsync(EntityName, policy.Id, $"{policy.Code} {policy.Name}: {status}", EventAction.Updated, cancellationToken);
            return Results.Ok(EscalationRuleResponse.From(policy));
        }, A360Actions.Edit);

    /// <summary>Deletes a rule nothing uses; one that notification rules or open alerts use is refused (pause it instead).</summary>
    private static Task<IResult> DeleteAsync(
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
                    message = $"{policy.Name} is used by {usedBy.Count} notification rule(s) and {open} open alert(s). Pause it, or change those rules first."
                });
            }

            policy.IsDeleted = true;
            policy.UpdatedAt = DateTime.UtcNow;
            policy.UpdatedBy = caller.Actor.Name;
            await policies.UpdateAsync(policy.Id, policy, cancellationToken);
            await eventLogger.LogAsync(EntityName, policy.Id, $"{policy.Code} {policy.Name}", EventAction.Deleted, cancellationToken);
            return Results.NoContent();
        }, A360Actions.Delete);

    /// <summary>The form as a policy: level windows from the wait time unit into minutes after the alert is raised.</summary>
    private static (SaveEscalationPolicyRequest Request, Dictionary<string, string[]> Errors) Form(EscalationRuleFormRequest form, EscalationPolicy policy)
    {
        var errors = new Dictionary<string, string[]>();
        void Add(string field, string message) => errors[field] = errors.TryGetValue(field, out var list) ? [.. list, message] : [message];
        if (string.IsNullOrWhiteSpace(form.Module)) Add("Module", "Module is required");
        if (string.IsNullOrWhiteSpace(form.TriggerCondition)) Add("TriggerCondition", "Trigger / condition is required");
        var unit = form.WaitTimeUnit ?? policy.WaitTimeUnit;  // an unknown unit is reported by ApplyAsync
        var per = EscalationWaitUnits.MinutesPer(EscalationWaitUnits.Canonical(unit) ?? EscalationWaitUnits.Minutes);

        var levels = new List<EscalationLevel>();
        double? previousTo = null;
        var rows = form.Levels ?? [];
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            var from = row.From ?? (i == 0 ? 0 : previousTo);
            if (from is null) { Add("Levels", $"L{i + 1}: give when it starts (L{i} has no end)"); continue; }
            if (from < 0) Add("Levels", $"L{i + 1}: From can't be negative");
            else if (row.To is { } badTo && badTo <= from) Add("Levels", $"L{i + 1}: To ({badTo:0.##}) must be after From ({from:0.##})");
            levels.Add(new EscalationLevel
            {
                AfterMinutes = (int)Math.Round(from.Value * per), UntilMinutes = row.To is { } to ? (int)Math.Round(to * per) : null,
                EscalateTo = row.EscalateTo ?? [], Channels = row.Channels ?? [], TemplateCode = row.TemplateCode
            });
            previousTo = row.To;
        }

        // ApplyAsync says when there are no levels, or a level has nobody or no channel.
        return (new SaveEscalationPolicyRequest(
            null, form.Name, form.Description, form.Status, levels, form.RepeatEveryMinutes ?? policy.RepeatEveryMinutes, form.MaxRepeats ?? policy.MaxRepeats,
            form.Module ?? "", form.Priority ?? NotificationPriorities.High, form.TriggerCondition ?? "", form.TriggeringEvent ?? "", unit,
            form.Settings), errors);
    }

    private static void Merge(Dictionary<string, string[]> into, Dictionary<string, string[]> more)
    {
        foreach (var (field, messages) in more)
        {
            into[field] = into.TryGetValue(field, out var existing) ? [.. existing, .. messages.Except(existing)] : messages;
        }
    }
}
