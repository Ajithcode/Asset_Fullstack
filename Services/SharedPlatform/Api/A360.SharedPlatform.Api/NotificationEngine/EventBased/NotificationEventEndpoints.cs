using A360.Domain.Entities;
using A360.Domain.Notifications;
using A360.Repository.Activity;
using A360.Security;
using A360.SharedPlatform.Api.Common;

namespace A360.SharedPlatform.Api.NotificationEngine.EventBased;

/// <summary>
/// A rule as saved through any of its screens. Module, Priority, Execution and RetryPolicy are kept as they are when
/// left out; Actions (recipients per channel) replace Channels and Recipients when given.
/// </summary>
public sealed record SaveNotificationRuleRequest(
    string? Name, string? Description, string? Status, List<string>? EventTypes, List<string>? SourceModules, string? MinSeverity,
    List<NotificationRuleCondition>? Conditions, List<string>? Channels, string? TemplateCode, NotificationRecipients? Recipients, string? EscalationPolicyCode,
    string? Module = null, string? Priority = null, string? Execution = null, NotificationRetryPolicy? RetryPolicy = null,
    List<NotificationRuleActionRequest>? Actions = null, int? ThrottleMinutes = null, string? EventCategory = null);

/// <summary>One channel of an event rule: Email, SMS or In-App, ticked or not, and who it goes to (users, roles, groups, addresses).</summary>
public sealed record NotificationRuleActionRequest(string? Channel, bool? Enabled, List<string>? Recipients);

public sealed record PublishNotificationEventRequest(
    string? EventId, string? EventType, string? SourceModule, string? Severity, string? Title, string? Message, string? Reference, string? AssetId,
    string? Link, Dictionary<string, string>? Data, List<string>? RecipientUsers, List<string>? RecipientRoles, DateTime? OccurredAt);

public sealed record NotificationRuleTestResult(
    string RuleId, string RuleName, IReadOnlyList<string> Channels, string? TemplateCode, string? EscalationPolicyCode, IReadOnlyList<string> InAppUsers,
    IReadOnlyList<string> InAppRoles, IReadOnlyList<string> Emails, IReadOnlyList<string> SmsNumbers, IReadOnlyList<string> Unreachable,
    NotificationWording Wording, IReadOnlyList<string> Warnings);

/// <summary>
/// Event-based: rules (which events notify whom, how) and the events modules publish. A module publishes with its service
/// token (POST /events); people need the Shared Platform Services permission for everything here.
/// </summary>
public static class NotificationEventEndpoints
{
    private const string RuleEntity = "NotificationRule";

    public static void MapNotificationEventEndpoints(this IEndpointRouteBuilder routes)
    {
        var rules = routes.MapGroup("/api/notification-engine/rules").WithTags("Notification Engine · Event-based");
        rules.MapGet("", SearchRulesAsync).WithName("GetNotificationRules");
        rules.MapGet("/options", () => Results.Ok(new
        {
            EventTypes = NotificationEventTypes.All,
            Severities = NotificationSeverities.All,
            Channels = NotificationChannelNames.All,
            Operators = NotificationConditionOperators.All,
            Statuses = NotificationRuleStatus.All,
            ConditionFields = new[] { "eventType", "sourceModule", "severity", "reference", "assetId", "data.<field>" }
        })).WithName("GetNotificationRuleOptions");
        rules.MapPost("/test", TestAsync).WithName("TestNotificationRules");
        rules.MapGet("/{id}", GetRuleAsync).WithName("GetNotificationRule");
        rules.MapPost("", CreateRuleAsync).WithName("CreateNotificationRule");
        rules.MapPut("/{id}", UpdateRuleAsync).WithName("UpdateNotificationRule");
        rules.MapDelete("/{id}", DeleteRuleAsync).WithName("DeleteNotificationRule");

        var events = routes.MapGroup("/api/notification-engine/events").WithTags("Notification Engine · Event-based");
        events.MapPost("", PublishAsync).WithName("PublishNotificationEvent");
        events.MapGet("", SearchEventsAsync).WithName("GetNotificationEvents");
        events.MapGet("/{id}", GetEventAsync).WithName("GetNotificationEvent");
    }

    // ----- Rules -----

    private static Task<IResult> SearchRulesAsync(
        string? eventType, string? sourceModule, string? status, string? search, HttpContext context, NotificationRuleRepository rules,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(await rules.SearchAsync(caller.ClientId, eventType, sourceModule, status, search, cancellationToken)), A360Actions.View);

    private static Task<IResult> GetRuleAsync(
        string id, HttpContext context, NotificationRuleRepository rules, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            await rules.GetVisibleAsync(id, caller.ClientId, cancellationToken) is { } rule ? Results.Ok(rule) : Results.NotFound(), A360Actions.View);

    private static Task<IResult> CreateRuleAsync(
        SaveNotificationRuleRequest request, HttpContext context, NotificationRuleRepository rules, NotificationTemplateRepository templates,
        EscalationPolicyRepository policies, PlatformUsers users, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var now = DateTime.UtcNow;
            var rule = new NotificationRule
            {
                Status = NotificationRuleStatus.Active, ClientId = caller.ClientId, TenantId = caller.TenantId, CreatedAt = now, CreatedBy = caller.Actor.Name,
                UpdatedAt = now, UpdatedBy = caller.Actor.Name
            };
            if (await ApplyAsync(rule, request, rules, templates, policies, users, caller, cancellationToken) is { Count: > 0 } errors)
            {
                return Results.ValidationProblem(errors);
            }

            rule = await rules.CreateAsync(rule, cancellationToken);
            await eventLogger.LogAsync(RuleEntity, rule.Id, rule.Name, EventAction.Created, cancellationToken);
            return Results.Created($"/api/notification-engine/rules/{rule.Id}", rule);
        }, A360Actions.Create);

    private static Task<IResult> UpdateRuleAsync(
        string id, SaveNotificationRuleRequest request, HttpContext context, NotificationRuleRepository rules, NotificationTemplateRepository templates,
        EscalationPolicyRepository policies, PlatformUsers users, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await rules.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } rule || (rule.ClientId != caller.ClientId && !caller.Actor.FullAccess))
            {
                return Results.NotFound();
            }

            if (await ApplyAsync(rule, request, rules, templates, policies, users, caller, cancellationToken) is { Count: > 0 } errors)
            {
                return Results.ValidationProblem(errors);
            }

            rule.UpdatedAt = DateTime.UtcNow;
            rule.UpdatedBy = caller.Actor.Name;
            await rules.UpdateAsync(rule.Id, rule, cancellationToken);
            await eventLogger.LogAsync(RuleEntity, rule.Id, rule.Name, EventAction.Updated, cancellationToken);
            return Results.Ok(rule);
        }, A360Actions.Edit);

    private static Task<IResult> DeleteRuleAsync(
        string id, HttpContext context, NotificationRuleRepository rules, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await rules.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } rule || (rule.ClientId != caller.ClientId && !caller.Actor.FullAccess))
            {
                return Results.NotFound();
            }

            rule.IsDeleted = true;
            rule.Status = NotificationRuleStatus.Inactive;
            rule.UpdatedAt = DateTime.UtcNow;
            rule.UpdatedBy = caller.Actor.Name;
            await rules.UpdateAsync(rule.Id, rule, cancellationToken);
            await eventLogger.LogAsync(RuleEntity, rule.Id, rule.Name, EventAction.Deleted, cancellationToken);
            return Results.NoContent();
        }, A360Actions.Delete);

    /// <summary>Which rules an event would fire, whom they would tell and with what wording; nothing is saved or sent.</summary>
    private static Task<IResult> TestAsync(
        PublishNotificationEventRequest request, HttpContext context, NotificationEventProcessor processor, NotificationSender sender,
        NotificationEngineSettings settings, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var record = processor.Read(Command(request, caller));
            var values = NotificationText.Values(record, settings.AppBaseUrl);
            var results = new List<NotificationRuleTestResult>();
            foreach (var plan in await processor.PlanAsync(record, cancellationToken))
            {
                var audiences = new List<NotificationAudience>();
                foreach (var send in plan.Sends)
                {
                    audiences.Add(await sender.AudienceAsync(send.Channels, send.Users, send.Roles, send.Addresses, cancellationToken));
                }

                List<string> All(Func<NotificationAudience, IEnumerable<string>> pick) => audiences.SelectMany(pick).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                results.Add(new NotificationRuleTestResult(
                    plan.Rule.Id, plan.Rule.Name, plan.Rule.Channels, plan.Template?.Code, plan.Policy?.Code, All(a => a.InAppUsers), All(a => a.InAppRoles),
                    All(a => a.Email.Select(c => c.Email!)), All(a => a.Sms.Select(c => c.Phone!)), All(a => a.Unreachable),
                    NotificationWording.For(plan.Template, values), plan.Warnings));
            }

            return Results.Ok(results);
        }, A360Actions.View);

    /// <summary>Checks a rule as saved through any screen and copies it onto <paramref name="rule"/>; the errors by field (none: applied).</summary>
    public static async Task<Dictionary<string, string[]>> ApplyAsync(
        NotificationRule rule, SaveNotificationRuleRequest request, NotificationRuleRepository rules, NotificationTemplateRepository templates,
        EscalationPolicyRepository policies, PlatformUsers users, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        void Add(string field, string message) => errors[field] = errors.TryGetValue(field, out var list) ? [.. list, message] : [message];

        var name = request.Name?.Trim();
        if (string.IsNullOrWhiteSpace(name) || name.Length > 150) Add("Name", "Name is required (at most 150 characters)");
        else if (await rules.NameTakenAsync(name, caller.ClientId, rule.Id, cancellationToken)) Add("Name", $"A rule named \"{name}\" already exists");
        var status = request.Status is null ? rule.Status ?? NotificationRuleStatus.Active
            : NotificationRuleStatus.All.FirstOrDefault(s => s.Equals(request.Status.Trim(), StringComparison.OrdinalIgnoreCase));
        if (status is null) Add("Status", $"Status is one of {string.Join(", ", NotificationRuleStatus.All)}");
        var severity = request.MinSeverity is null ? NotificationSeverities.Info
            : NotificationSeverities.All.FirstOrDefault(s => s.Equals(request.MinSeverity.Trim(), StringComparison.OrdinalIgnoreCase));
        if (severity is null) Add("MinSeverity", $"MinSeverity is one of {string.Join(", ", NotificationSeverities.All)}");
        var eventTypes = List(request.EventTypes).Select(NotificationCatalog.EventCode).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (eventTypes.Count > 50) Add("EventTypes", "At most 50 event types");
        if (eventTypes.Any(e => e.Length > 150)) Add("EventTypes", "An event type is at most 150 characters");

        var module = request.Module is null ? rule.Module : string.IsNullOrWhiteSpace(request.Module) ? null : request.Module.Trim();
        if (module?.Length > 100) Add("Module", "Module is at most 100 characters");
        var priority = request.Priority is null ? rule.Priority : NotificationPriorities.Canonical(request.Priority);
        if (request.Priority is not null && priority is null) Add("Priority", $"Priority is one of {string.Join(", ", NotificationPriorities.All)}");
        var execution = request.Execution is null ? rule.Execution.Mode : NotificationExecutionLabels.Canonical(request.Execution);
        if (execution is null) Add("Execution", $"Execution is one of {string.Join(", ", NotificationExecutionModes.All)}");
        var retry = request.RetryPolicy ?? rule.RetryPolicy;
        if (request.RetryPolicy is { } retryPolicy && (retryPolicy.DelaysMinutes.Count > 10 || retryPolicy.DelaysMinutes.Any(d => d is < 0 or > 1440)))
            Add("RetryPolicy", "A retry policy has at most 10 retries, each 0 to 1440 minutes (a day) after the last attempt");

        if (request.ThrottleMinutes is < 0 or > 43200) Add("Throttle", "Repeats are suppressed for at most 30 days");
        var category = request.EventCategory is null ? rule.EventCategory
            : string.IsNullOrWhiteSpace(request.EventCategory) ? null
            : NotificationEventCategories.All.FirstOrDefault(c => c.Equals(request.EventCategory.Trim(), StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(request.EventCategory) && category is null) Add("EventType", $"Event type is one of {string.Join(", ", NotificationEventCategories.All)}");

        // Recipients per channel (Event-Based screen), or channels with shared recipients.
        var actions = new List<NotificationRuleAction>();
        foreach (var action in request.Actions?.Where(a => a.Enabled != false) ?? [])
        {
            var channel = NotificationCatalog.Channel(action.Channel);
            if (channel is null) { Add("Actions", $"Channel \"{action.Channel}\" is one of Email, SMS, In-App"); continue; }
            if (actions.Any(a => a.Channel == channel)) { Add("Actions", $"{NotificationCatalog.ChannelLabel(channel)} is given twice"); continue; }
            var typed = NotificationRecipientParser.Split(action.Recipients);
            if (typed.Count > 200) Add("Actions", $"{NotificationCatalog.ChannelLabel(channel)}: at most 200 recipients");
            var sorted = await NotificationRecipientParser.ClassifyAsync(typed, users, cancellationToken);
            actions.Add(new NotificationRuleAction
            {
                Channel = channel, Recipients = typed, Users = sorted.Users, Roles = sorted.Roles, Addresses = sorted.Addresses, Groups = sorted.Groups
            });
        }

        var useActions = request.Actions is not null;
        if (useActions && actions.Count == 0 && !errors.ContainsKey("Actions")) Add("Actions", "Tick at least one channel: Email, SMS or In-App");
        var channels = useActions ? actions.Select(a => (string?)a.Channel).ToList() : (request.Channels ?? []).Select(NotificationCatalog.Channel).ToList();
        if (!useActions && (channels.Count == 0 || channels.Any(c => c is null))) Add("Channels", "Channels: one or more of Email, SMS, In-App");

        var conditions = new List<NotificationRuleCondition>();
        foreach (var condition in request.Conditions ?? [])
        {
            // A blank row left on the screen ("Field…", no value) is no condition.
            if (string.IsNullOrWhiteSpace(condition.Field) && string.IsNullOrWhiteSpace(condition.Value)) continue;
            var op = NotificationConditionOperators.Canonical(condition.Operator);
            var window = string.IsNullOrWhiteSpace(condition.Window) ? null : condition.Window.Trim();
            var windowMinutes = NotificationWindows.Minutes(window);
            if (string.IsNullOrWhiteSpace(condition.Field) || condition.Field.Length > 100) Add("Conditions", "Each condition needs a field");
            else if (op is null) Add("Conditions", $"Operator of \"{condition.Field}\" is one of {string.Join(", ", NotificationConditionOperators.Symbols.Values)}");
            else if (op is not (NotificationConditionOperators.Exists or NotificationConditionOperators.NotExists) && string.IsNullOrWhiteSpace(condition.Value))
                Add("Conditions", $"\"{condition.Field}\" {op} needs a value");
            else if (window is not null && windowMinutes is not > 0 or > 43200)
                Add("Conditions", $"Window of \"{condition.Field}\" is a time such as 5 min, 1 hr or 1 day (at most 30 days)");
            else conditions.Add(new NotificationRuleCondition
            {
                Field = NotificationCatalog.FieldKey(condition.Field), Operator = op, Value = condition.Value?.Trim(), Window = window, WindowMinutes = windowMinutes
            });
        }

        if (conditions.Count > 20) Add("Conditions", "At most 20 conditions");

        var recipients = request.Recipients ?? new NotificationRecipients { IncludeEventRecipients = !useActions };
        recipients.Users = List(recipients.Users);
        recipients.Roles = List(recipients.Roles);
        recipients.Addresses = List(recipients.Addresses);
        recipients.DataFields = List(recipients.DataFields);
        var groups = List(recipients.Groups);
        if (groups.FirstOrDefault(g => NotificationRecipientGroups.Canonical(g) is null) is { } unknownGroup)
            Add("Recipients", $"\"{unknownGroup}\" isn't a recipient group: {string.Join(", ", NotificationRecipientGroups.All)}");
        recipients.Groups = groups.Select(NotificationRecipientGroups.Canonical).OfType<string>().ToList();
        if (recipients.Addresses.Any(a => !NotificationDirectory.IsEmail(a) && !NotificationDirectory.IsPhone(a)))
            Add("Recipients", "Addresses are email addresses or phone numbers");
        if (!useActions && recipients.Users.Count + recipients.Roles.Count + recipients.Addresses.Count + recipients.DataFields.Count + recipients.Groups.Count == 0
            && !recipients.IncludeEventRecipients)
            Add("Recipients", "Name who is told: recipient groups, users, roles, addresses, data fields, or the event's own recipients");
        if (recipients.Users.Count + recipients.Roles.Count + recipients.Addresses.Count > 200) Add("Recipients", "At most 200 named recipients");

        var templateCode = string.IsNullOrWhiteSpace(request.TemplateCode) ? null : request.TemplateCode.Trim();
        if (templateCode is not null)
        {
            // A template with wording for some of the rule's channels is enough: the others borrow it (NotificationWording).
            if (await templates.GetByCodeAsync(templateCode, caller.ClientId, cancellationToken) is { } template) templateCode = template.Code;
            else Add("TemplateCode", $"There is no template {templateCode}");
        }

        var policyCode = string.IsNullOrWhiteSpace(request.EscalationPolicyCode) ? null : request.EscalationPolicyCode.Trim();
        if (policyCode is not null)
        {
            if (await policies.GetByCodeAsync(policyCode, caller.ClientId, cancellationToken) is { } policy) policyCode = policy.Code;
            else Add("EscalationPolicyCode", $"There is no escalation policy {policyCode}");
        }

        if (errors.Count > 0)
        {
            return errors;
        }

        rule.Name = name!;
        rule.Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();
        rule.Status = status;
        rule.EventTypes = eventTypes;
        rule.SourceModules = List(request.SourceModules);
        rule.MinSeverity = severity!;
        rule.Conditions = conditions;
        rule.Channels = channels.OfType<string>().Distinct().ToList();
        rule.TemplateCode = templateCode;
        rule.Recipients = recipients;
        rule.EscalationPolicyCode = policyCode;
        rule.Module = module;
        rule.Priority = priority;
        rule.Execution = new NotificationRuleExecution { Mode = execution! };
        rule.RetryPolicy = retry is null ? null : new NotificationRetryPolicy { DelaysMinutes = [.. retry.DelaysMinutes] };
        rule.Actions = actions;
        rule.ThrottleMinutes = request.ThrottleMinutes is null ? rule.ThrottleMinutes : request.ThrottleMinutes == 0 ? null : request.ThrottleMinutes;
        rule.EventCategory = category;
        return errors;
    }

    // ----- Events -----

    /// <summary>A module publishes an event (Idempotency-Key header or EventId: the same event is handled once).</summary>
    private static Task<IResult> PublishAsync(
        PublishNotificationEventRequest request, HttpContext context, NotificationEventProcessor processor, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var command = Command(request, caller);
            if (string.IsNullOrWhiteSpace(command.EventId) && context.Request.Headers["Idempotency-Key"].FirstOrDefault() is { Length: > 0 } key)
            {
                command = command with { EventId = key };
            }

            var result = await processor.PublishAsync(command, cancellationToken);
            var body = new { result.Record, result.Duplicate };
            return result.Duplicate ? Results.Ok(body) : Results.Created($"/api/notification-engine/events/{result.Record.Id}", body);
        }, A360Actions.Create);

    private static Task<IResult> SearchEventsAsync(
        string? eventType, string? sourceModule, string? status, string? search, DateTime? from, DateTime? to, int? limit, HttpContext context,
        NotificationEventRepository events, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(await events.SearchAsync(caller.ClientId, eventType, sourceModule, status, search, from?.ToUniversalTime(), to?.ToUniversalTime(),
                limit ?? 200, cancellationToken)), A360Actions.View);

    private static Task<IResult> GetEventAsync(
        string id, HttpContext context, NotificationEventRepository events, NotificationDeliveryRepository deliveries, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await events.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } record)
            {
                return Results.NotFound();
            }

            var sent = await deliveries.SearchAsync(new NotificationDeliveryQuery(caller.ClientId, EventId: record.EventId, Limit: 1000), cancellationToken);
            return Results.Ok(new { Event = record, Deliveries = sent.Select(NotificationDeliveryResponse.From) });
        }, A360Actions.View);

    private static PublishNotificationEventCommand Command(PublishNotificationEventRequest r, PlatformCaller caller) => new(
        r.EventId, r.EventType, r.SourceModule ?? (caller.Actor.IsService ? caller.Actor.Name : null), r.Severity, r.Title, r.Message, r.Reference, r.AssetId,
        r.Link, r.Data, r.RecipientUsers, r.RecipientRoles, r.OccurredAt, caller.ClientId, caller.TenantId);

    private static List<string> List(List<string>? values) =>
        (values ?? []).Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
}
