using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;
using A360.SharedPlatform.Api.Common;

namespace A360.SharedPlatform.Api.NotificationEngine.EventBased;

/// <summary>A trigger condition row of the New Event Rule form: Field, operator (=, !=, &gt;, &gt;=, &lt;, &lt;=), Value and Window ("5 min").</summary>
public sealed record EventRuleConditionRequest(string? Field, string? Operator, string? Value, string? Window);

/// <summary>
/// The New Event Rule form. General: Name, Module, Event (trigger), Priority, Description. Conditions: trigger conditions.
/// Actions: Email / SMS / In-App, each ticked or not with its recipients. Execution: when it is sent, its template and
/// retry policy. Status: Active, Paused or Inactive.
/// </summary>
public sealed record EventRuleFormRequest(
    string? Name, string? Module, string? Event, string? Priority, string? Description, string? Status, List<EventRuleConditionRequest>? Conditions,
    List<NotificationRuleActionRequest>? Actions, string? Execution, string? Template, string? RetryPolicy, List<int>? RetryDelaysMinutes,
    string? EventType = null, int? ThrottleMinutes = null);

public sealed record NotificationRuleStatusRequest(string? Status);

public sealed record EventRuleCondition(string Field, string FieldLabel, string Operator, string Symbol, string? Value, string? Window, int? WindowMinutes);

public sealed record EventRuleAction(string Channel, string ChannelLabel, bool Enabled, IReadOnlyList<string> Recipients);

/// <summary>An event rule: the list row fields, and the form's fields for editing.</summary>
public sealed record EventRuleResponse(
    string Id, string Name, string? Module, string? Event, string? EventLabel, IReadOnlyList<string> Channels, IReadOnlyList<string> ChannelLabels,
    string ConditionSummary, string Status, string? Priority, DateTime? LastExecutedAt, long ExecutionCount, string? Description,
    IReadOnlyList<EventRuleCondition> Conditions, IReadOnlyList<EventRuleAction> Actions, string Execution, string ExecutionLabel, string? Template,
    string RetryPolicy, IReadOnlyList<int>? RetryDelaysMinutes, DateTime? CreatedAt, string? CreatedBy, DateTime? UpdatedAt, string? UpdatedBy,
    string? Number, string EventType, int ThrottleMinutes, int Executions7Days, int Failures7Days)
{
    public static EventRuleResponse From(NotificationRule r) => From(r, null);

    public static EventRuleResponse From(NotificationRule r, NotificationRuleActivity? activity)
    {
        var eventType = r.EventTypes.FirstOrDefault();
        return new EventRuleResponse(
            r.Id, r.Name, r.Module, eventType, eventType is null ? null : NotificationCatalog.EventLabel(eventType), r.Channels,
            r.Channels.Select(NotificationCatalog.ChannelLabel).ToList(), NotificationConditionText.Summary(r.Conditions), r.Status ?? NotificationRuleStatus.Active,
            r.Priority, r.LastExecutedAt, r.ExecutionCount, r.Description,
            r.Conditions.Select(c => new EventRuleCondition(
                c.Field, NotificationCatalog.FieldLabel(c.Field), c.Operator, NotificationConditionOperators.Symbols.GetValueOrDefault(c.Operator, c.Operator), c.Value,
                c.Window, c.WindowMinutes)).ToList(),
            // Every channel, ticked or not, as the form shows them.
            NotificationChannelNames.All.Select(channel => r.Actions.FirstOrDefault(a => a.Channel == channel) is { } action
                ? new EventRuleAction(channel, NotificationCatalog.ChannelLabel(channel), true, action.Recipients)
                : new EventRuleAction(channel, NotificationCatalog.ChannelLabel(channel), r.Actions.Count == 0 && r.Channels.Contains(channel), [])).ToList(),
            r.Execution.Mode, NotificationExecutionLabels.Label(r.Execution.Mode), r.TemplateCode, NotificationRetryPresets.Label(r.RetryPolicy),
            r.RetryPolicy?.DelaysMinutes, r.CreatedAt, r.CreatedBy, r.UpdatedAt, r.UpdatedBy, r.Number,
            r.EventCategory ?? NotificationCatalog.Event(eventType)?.Category ?? NotificationEventCategories.StatusChange, r.ThrottleMinutes ?? 0,
            activity?.Fired.GetValueOrDefault(r.Id) ?? 0, activity?.Failed.GetValueOrDefault(r.Id)?.Count ?? 0);
    }
}

/// <summary>What the rules did over the last seven days: how often each fired, and for which events a message failed.</summary>
public sealed record NotificationRuleActivity(Dictionary<string, int> Fired, Dictionary<string, HashSet<string>> Failed)
{
    public static async Task<NotificationRuleActivity> LastWeekAsync(
        string? clientId, NotificationEventRepository events, NotificationDeliveryRepository deliveries, CancellationToken cancellationToken)
    {
        var since = DateTime.UtcNow.AddDays(-7);
        return new NotificationRuleActivity(await events.FiredByRuleAsync(clientId, since, cancellationToken), await deliveries.FailedEventsByRuleAsync(clientId, since, cancellationToken));
    }
}

/// <summary>What the rule screens share: finding a rule of the screen's kind, saving it, and deleting it.</summary>
public static class NotificationRuleScreen
{
    private const string EntityName = "NotificationRule";

    /// <summary>The caller's rule of this kind (shared rules from another client are read-only, so not found for changes).</summary>
    public static async Task<NotificationRule?> OwnAsync(string id, string kind, NotificationRuleRepository rules, PlatformCaller caller, bool forChange, CancellationToken cancellationToken) =>
        await rules.GetVisibleAsync(id, caller.ClientId, cancellationToken) is { } rule && rule.Kind == kind
        && (!forChange || rule.ClientId == caller.ClientId || caller.Actor.FullAccess)
            ? rule
            : null;

    public static async Task<IReadOnlyList<NotificationRule>> OfKindAsync(string kind, NotificationRuleRepository rules, PlatformCaller caller, CancellationToken cancellationToken) =>
        (await rules.SearchAsync(caller.ClientId, null, null, null, null, cancellationToken)).Where(r => r.Kind == kind).ToList();

    /// <summary>Retry policy: delays given, else a preset by value or label, else the default preset (new rules) or the rule's own.</summary>
    public static (NotificationRetryPolicy? Policy, string? Error) Retry(string? preset, List<int>? delays, NotificationRule rule)
    {
        if (delays is not null) return (new NotificationRetryPolicy { DelaysMinutes = delays }, null);
        if (!string.IsNullOrWhiteSpace(preset))
        {
            return NotificationRetryPresets.Find(preset) is { } found
                ? (new NotificationRetryPolicy { DelaysMinutes = [.. found.DelaysMinutes] }, null)
                : (null, $"Retry policy is one of: {string.Join("; ", NotificationRetryPresets.All.Select(p => p.Label))}");
        }

        return (rule.RetryPolicy ?? new NotificationRetryPolicy { DelaysMinutes = [.. NotificationRetryPresets.Default.DelaysMinutes] }, null);
    }

    public static async Task<IResult> CreateAsync<T>(
        string kind, SaveNotificationRuleRequest request, Dictionary<string, string[]> formErrors, Func<NotificationRule, T> response, string route,
        NotificationRuleRepository rules, NotificationTemplateRepository templates, EscalationPolicyRepository policies, PlatformUsers users, PlatformCaller caller,
        NotificationNumbers numbers, IEventLogger eventLogger, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var rule = new NotificationRule
        {
            Kind = kind, Status = NotificationRuleStatus.Active, ClientId = caller.ClientId, TenantId = caller.TenantId, CreatedAt = now, CreatedBy = caller.Actor.Name,
            UpdatedAt = now, UpdatedBy = caller.Actor.Name
        };
        var errors = Merge(formErrors, await NotificationEventEndpoints.ApplyAsync(rule, request, rules, templates, policies, users, caller, cancellationToken));
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        rule.Number = await numbers.RuleAsync(kind, caller.ClientId, cancellationToken);
        Note(rule, caller, "Rule created");
        rule = await rules.CreateAsync(rule, cancellationToken);
        await eventLogger.LogAsync(EntityName, rule.Id, rule.Name, EventAction.Created, cancellationToken);
        return Results.Created($"{route}/{rule.Id}", response(rule));
    }

    public static async Task<IResult> UpdateAsync<T>(
        string id, string kind, Func<NotificationRule, (SaveNotificationRuleRequest Request, Dictionary<string, string[]> Errors)> form, Func<NotificationRule, T> response,
        NotificationRuleRepository rules, NotificationTemplateRepository templates, EscalationPolicyRepository policies, PlatformUsers users, PlatformCaller caller,
        IEventLogger eventLogger, CancellationToken cancellationToken)
    {
        if (await OwnAsync(id, kind, rules, caller, true, cancellationToken) is not { } rule)
        {
            return Results.NotFound();
        }

        var (request, formErrors) = form(rule);
        var errors = Merge(formErrors, await NotificationEventEndpoints.ApplyAsync(rule, request, rules, templates, policies, users, caller, cancellationToken));
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        Note(rule, caller, "Rule updated");
        await SaveAsync(rule, rules, caller, eventLogger, cancellationToken);
        return Results.Ok(response(rule));
    }

    private const int KeptChanges = 50;

    /// <summary>Adds a line to the rule's own history: "Rule paused by Sara Ali".</summary>
    private static void Note(NotificationRule rule, PlatformCaller caller, string text)
    {
        rule.Changes.Add(new NotificationRuleChange { At = DateTime.UtcNow, By = caller.Actor.Name, Text = text });
        if (rule.Changes.Count > KeptChanges) rule.Changes = [.. rule.Changes.TakeLast(KeptChanges)];
    }

    private static async Task SaveAsync(NotificationRule rule, NotificationRuleRepository rules, PlatformCaller caller, IEventLogger eventLogger, CancellationToken cancellationToken)
    {
        rule.UpdatedAt = DateTime.UtcNow;
        rule.UpdatedBy = caller.Actor.Name;
        await rules.UpdateAsync(rule.Id, rule, cancellationToken);
        await eventLogger.LogAsync(EntityName, rule.Id, rule.Name, EventAction.Updated, cancellationToken);
    }

    /// <summary>Activates, pauses … a rule without touching the rest of it.</summary>
    public static async Task<IResult> StatusAsync<T>(
        string id, string kind, NotificationRuleStatusRequest request, Func<NotificationRule, T> response, NotificationRuleRepository rules, PlatformCaller caller,
        IEventLogger eventLogger, CancellationToken cancellationToken)
    {
        if (await OwnAsync(id, kind, rules, caller, true, cancellationToken) is not { } rule) return Results.NotFound();
        var status = NotificationRuleStatus.All.FirstOrDefault(s => s.Equals(request.Status?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (status is null) return Results.ValidationProblem(new Dictionary<string, string[]> { ["Status"] = [$"Status is one of {string.Join(", ", NotificationRuleStatus.All)}"] });
        if (status != rule.Status)
        {
            Note(rule, caller, status switch
            {
                NotificationRuleStatus.Active => rule.Status == NotificationRuleStatus.Paused ? "Rule resumed" : "Rule activated",
                NotificationRuleStatus.Paused => "Rule paused",
                NotificationRuleStatus.Draft => "Rule set to draft",
                _ => "Rule deactivated"
            });
            rule.Status = status;
            await SaveAsync(rule, rules, caller, eventLogger, cancellationToken);
        }

        return Results.Ok(response(rule));
    }

    /// <summary>Sends the rule's message to the caller only, with sample data, and notes it in the rule's history.</summary>
    public static async Task<IResult> TestAsync(
        string id, string kind, NotificationRuleRepository rules, NotificationTemplateRepository templates, NotificationTester tester, PlatformCaller caller,
        CancellationToken cancellationToken)
    {
        if (await OwnAsync(id, kind, rules, caller, true, cancellationToken) is not { } rule) return Results.NotFound();
        var template = rule.TemplateCode is null ? null : await templates.GetByCodeAsync(rule.TemplateCode, caller.ClientId, cancellationToken);
        var result = await tester.SendAsync(rule.Name, rule.Channels, template, caller, cancellationToken, rule);
        var text = NotificationTester.Text(result);
        Note(rule, caller, $"Test run – {text}");
        await rules.UpdateAsync(rule.Id, rule, cancellationToken);
        return Results.Ok(new { Sent = result.InAppRecipients + result.Emails + result.Sms, result.Skipped, Text = text });
    }

    public static async Task<IResult> DeleteAsync(
        string id, string kind, NotificationRuleRepository rules, PlatformCaller caller, IEventLogger eventLogger, CancellationToken cancellationToken)
    {
        if (await OwnAsync(id, kind, rules, caller, true, cancellationToken) is not { } rule)
        {
            return Results.NotFound();
        }

        rule.IsDeleted = true;
        rule.Status = NotificationRuleStatus.Inactive;
        rule.UpdatedAt = DateTime.UtcNow;
        rule.UpdatedBy = caller.Actor.Name;
        await rules.UpdateAsync(rule.Id, rule, cancellationToken);
        await eventLogger.LogAsync(EntityName, rule.Id, rule.Name, EventAction.Deleted, cancellationToken);
        return Results.NoContent();
    }

    public static bool All(string? value) => string.IsNullOrWhiteSpace(value) || value.Trim().Equals("all", StringComparison.OrdinalIgnoreCase);

    public static bool Has(string? value, string? wanted) => All(wanted) || string.Equals(value, wanted!.Trim(), StringComparison.OrdinalIgnoreCase);

    private static Dictionary<string, string[]> Merge(Dictionary<string, string[]> first, Dictionary<string, string[]> second)
    {
        foreach (var (field, messages) in second)
        {
            first[field] = first.TryGetValue(field, out var existing) ? [.. existing, .. messages.Except(existing)] : messages;
        }

        return first;
    }
}

/// <param name="Ok">False: a message of that execution failed or was skipped.</param>
public sealed record EventRuleHistoryEntry(DateTime At, string Text, bool Ok);

/// <summary>
/// Notification Engine › Event-Based screen: event rules (a module's event, conditions, and recipients per channel).
/// List with filters, tiles, form options, get / create / update / delete, and the events a rule fired for (History tab).
/// Reading needs the Shared Platform Services view permission; changes need create / edit / delete.
/// </summary>
public static class EventRuleScreenEndpoints
{
    private const string Route = "/api/notification-engine/event-rules";

    public static void MapEventRuleScreenEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup(Route).WithTags("Notification Engine · Event-Based");
        group.MapGet("", ListAsync).WithName("GetEventRules");
        group.MapGet("/summary", SummaryAsync).WithName("GetEventRuleSummary");
        group.MapGet("/form-options", FormOptions).WithName("GetEventRuleFormOptions");
        group.MapGet("/{id}", GetAsync).WithName("GetEventRule");
        group.MapGet("/{id}/history", HistoryAsync).WithName("GetEventRuleHistory");
        group.MapPost("", CreateAsync).WithName("CreateEventRule");
        group.MapPut("/{id}", UpdateAsync).WithName("UpdateEventRule");
        group.MapDelete("/{id}", DeleteAsync).WithName("DeleteEventRule");
        group.MapPost("/{id}/status", StatusAsync).WithName("SetEventRuleStatus");
        group.MapPost("/{id}/test", TestAsync).WithName("TestEventRule");
    }

    /// <summary>The list: search (name, event, module, condition), module, event type, status, priority and channel; paged.</summary>
    private static Task<IResult> ListAsync(
        string? search, string? module, string? eventType, string? status, string? priority, string? channel, int? page, int? pageSize, HttpContext context,
        NotificationRuleRepository rules, NotificationEventRepository events, NotificationDeliveryRepository deliveries, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var activity = await NotificationRuleActivity.LastWeekAsync(caller.ClientId, events, deliveries, cancellationToken);
            var wantedChannel = NotificationRuleScreen.All(channel) ? null : NotificationCatalog.Channel(channel);
            var wantedEvent = NotificationRuleScreen.All(eventType) ? null : NotificationCatalog.EventCode(eventType!);
            var rows = (await NotificationRuleScreen.OfKindAsync(NotificationRuleKinds.Event, rules, caller, cancellationToken))
                .Select(r => EventRuleResponse.From(r, activity))
                .Where(r => NotificationRuleScreen.Has(r.Module, module) && NotificationRuleScreen.Has(r.Status, status) && NotificationRuleScreen.Has(r.Priority, priority)
                            && (wantedEvent is null || string.Equals(r.Event, wantedEvent, StringComparison.OrdinalIgnoreCase))
                            && (NotificationRuleScreen.All(channel) || (wantedChannel is not null && r.Channels.Contains(wantedChannel)))
                            && (string.IsNullOrWhiteSpace(search) || new[] { r.Name, r.Event, r.EventLabel, r.Module, r.ConditionSummary }
                                .Any(v => v?.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase) == true)))
                .OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToList();
            return Results.Ok(NotificationPage<EventRuleResponse>.Slice(rows, page, pageSize));
        }, A360Actions.View);

    /// <summary>Tiles: total, active, paused, inactive and high-priority rules, rules that fired in the last 24 hours; and the last 7 days' events, messages and failures.</summary>
    private static Task<IResult> SummaryAsync(
        HttpContext context, NotificationRuleRepository rules, NotificationEventRepository events, NotificationDeliveryRepository deliveries,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var week = DateTime.UtcNow.AddDays(-7);
            var activity = await NotificationRuleActivity.LastWeekAsync(caller.ClientId, events, deliveries, cancellationToken);
            var sent = await deliveries.CountsAsync(caller.ClientId, week, cancellationToken);
            var all = await NotificationRuleScreen.OfKindAsync(NotificationRuleKinds.Event, rules, caller, cancellationToken);
            var since = DateTime.UtcNow.AddHours(-24);
            return Results.Ok(new
            {
                TotalRules = all.Count, ActiveRules = all.Count(r => r.Status == NotificationRuleStatus.Active),
                PausedRules = all.Count(r => r.Status == NotificationRuleStatus.Paused), InactiveRules = all.Count(r => r.Status == NotificationRuleStatus.Inactive),
                HighPriorityRules = all.Count(r => r.Priority is NotificationPriorities.High or NotificationPriorities.Critical),
                TriggeredLast24Hours = all.Count(r => r.LastExecutedAt >= since),
                FailedExecutions = all.Sum(r => activity.Failed.GetValueOrDefault(r.Id)?.Count ?? 0),
                EventsLast7Days = await events.CountSinceAsync(caller.ClientId, week, cancellationToken),
                NotificationsSent = sent.Where(c => c.Status == NotificationDeliveryStatus.Sent).Sum(c => c.Count)
            });
        }, A360Actions.View);

    private static IResult FormOptions() => Results.Ok(new
    {
        Modules = NotificationCatalog.Modules,
        Events = NotificationCatalog.Events,
        ConditionFields = NotificationCatalog.ConditionFields,
        Operators = NotificationConditionOperators.All.Select(o => new { Value = o, Symbol = NotificationConditionOperators.Symbols[o] }),
        Priorities = NotificationPriorities.All,
        DefaultPriority = NotificationPriorities.Medium,
        Statuses = NotificationRuleStatus.All,
        Channels = NotificationChannelNames.All.Select(c => new { Value = c, Label = NotificationCatalog.ChannelLabel(c) }),
        RecipientGroups = NotificationRecipientGroups.All,
        Executions = NotificationExecutionLabels.Options,
        RetryPolicies = NotificationRetryPresets.All,
        WindowExamples = new[] { "5 min", "10 min", "30 min", "1 hr", "2 hrs", "1 day" }
    });

    private static Task<IResult> GetAsync(
        string id, HttpContext context, NotificationRuleRepository rules, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            await NotificationRuleScreen.OwnAsync(id, NotificationRuleKinds.Event, rules, caller, false, cancellationToken) is { } rule
                ? Results.Ok(EventRuleResponse.From(rule))
                : Results.NotFound(), A360Actions.View);

    /// <summary>History tab: the latest events the rule fired for, and what each sent.</summary>
    private static Task<IResult> HistoryAsync(
        string id, int? limit, HttpContext context, NotificationRuleRepository rules, NotificationEventRepository events, NotificationDeliveryRepository deliveries,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await NotificationRuleScreen.OwnAsync(id, NotificationRuleKinds.Event, rules, caller, false, cancellationToken) is not { } rule)
            {
                return Results.NotFound();
            }

            var fired = await events.ForRuleAsync(caller.ClientId, rule.Id, limit ?? 50, cancellationToken);
            var failed = (await deliveries.FailedEventsByRuleAsync(caller.ClientId, DateTime.UtcNow.AddDays(-90), cancellationToken)).GetValueOrDefault(rule.Id) ?? [];
            // The History tab as it reads: what people did to the rule and what it did, newest first.
            var entries = rule.Changes.Select(c => new EventRuleHistoryEntry(c.At, c.Text.StartsWith("Test run") ? c.Text : $"{c.Text} by {c.By}", true))
                .Concat(fired.Select(e => Entry(e, e.Matches.First(m => m.RuleId == rule.Id), failed.Contains(e.EventId))))
                .OrderByDescending(x => x.At).Take(100).ToList();
            return Results.Ok(new
            {
                Entries = entries,
                rule.CreatedAt, rule.CreatedBy, rule.UpdatedAt, rule.UpdatedBy, rule.LastExecutedAt, rule.ExecutionCount,
                Executions = fired.Select(e =>
                {
                    var match = e.Matches.First(m => m.RuleId == rule.Id);
                    return new
                    {
                        EventRecordId = e.Id, e.EventId, e.EventType, e.Title, e.Reference, e.Severity, e.ReceivedAt, match.Channels, match.InAppRecipients,
                        match.Emails, match.Sms, match.AlertId, match.Suppressed
                    };
                })
            });
        }, A360Actions.View);

    private static EventRuleHistoryEntry Entry(NotificationEventRecord e, NotificationRuleMatch match, bool failed)
    {
        var what = string.IsNullOrWhiteSpace(e.Reference) ? e.Title : $"{e.Reference} – {e.Title}";
        var count = match.InAppRecipients + match.Emails + match.Sms;
        return new EventRuleHistoryEntry(e.ReceivedAt, match.Suppressed ? $"{what} – repeat suppressed"
            : $"{what} – {count} notification{(count == 1 ? "" : "s")}{(failed ? ", not all delivered" : "")}", !failed);
    }

    private static Task<IResult> StatusAsync(
        string id, NotificationRuleStatusRequest request, HttpContext context, NotificationRuleRepository rules, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, caller =>
            NotificationRuleScreen.StatusAsync(id, NotificationRuleKinds.Event, request, EventRuleResponse.From, rules, caller, eventLogger, cancellationToken), A360Actions.Edit);

    private static Task<IResult> TestAsync(
        string id, HttpContext context, NotificationRuleRepository rules, NotificationTemplateRepository templates, NotificationTester tester,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, caller =>
            NotificationRuleScreen.TestAsync(id, NotificationRuleKinds.Event, rules, templates, tester, caller, cancellationToken), A360Actions.Edit);

    private static Task<IResult> CreateAsync(
        EventRuleFormRequest request, HttpContext context, NotificationRuleRepository rules, NotificationTemplateRepository templates,
        EscalationPolicyRepository policies, PlatformUsers users, NotificationNumbers numbers, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, caller =>
        {
            var (save, errors) = Form(request, new NotificationRule());
            return NotificationRuleScreen.CreateAsync(NotificationRuleKinds.Event, save, errors, EventRuleResponse.From, Route, rules, templates, policies, users,
                caller, numbers, eventLogger, cancellationToken);
        }, A360Actions.Create);

    private static Task<IResult> UpdateAsync(
        string id, EventRuleFormRequest request, HttpContext context, NotificationRuleRepository rules, NotificationTemplateRepository templates,
        EscalationPolicyRepository policies, PlatformUsers users, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, caller =>
            NotificationRuleScreen.UpdateAsync(id, NotificationRuleKinds.Event, rule => Form(request, rule), EventRuleResponse.From, rules, templates, policies,
                users, caller, eventLogger, cancellationToken), A360Actions.Edit);

    private static Task<IResult> DeleteAsync(
        string id, HttpContext context, NotificationRuleRepository rules, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, caller =>
            NotificationRuleScreen.DeleteAsync(id, NotificationRuleKinds.Event, rules, caller, eventLogger, cancellationToken), A360Actions.Delete);

    /// <summary>The form as a rule: the event is its trigger, the actions its channels and recipients.</summary>
    private static (SaveNotificationRuleRequest Request, Dictionary<string, string[]> Errors) Form(EventRuleFormRequest form, NotificationRule rule)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(form.Module)) errors["Module"] = ["Module is required"];
        if (string.IsNullOrWhiteSpace(form.Event)) errors["Event"] = ["Event (trigger) is required"];
        var (retry, retryError) = NotificationRuleScreen.Retry(form.RetryPolicy, form.RetryDelaysMinutes, rule);
        if (retryError is not null) errors["RetryPolicy"] = [retryError];
        var conditions = (form.Conditions ?? []).Select(c => new NotificationRuleCondition
        {
            Field = c.Field ?? "", Operator = c.Operator ?? NotificationConditionOperators.Equals, Value = c.Value, Window = c.Window
        }).ToList();
        return (new SaveNotificationRuleRequest(
            form.Name, form.Description, form.Status, string.IsNullOrWhiteSpace(form.Event) ? [] : [form.Event], null, null, conditions, null, form.Template,
            null, rule.EscalationPolicyCode, form.Module ?? "", form.Priority ?? NotificationPriorities.Medium, form.Execution, retry, form.Actions ?? [],
            form.ThrottleMinutes, form.EventType), errors);
    }
}
