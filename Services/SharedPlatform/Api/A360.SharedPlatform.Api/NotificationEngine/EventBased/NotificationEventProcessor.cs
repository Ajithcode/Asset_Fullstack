using System.Globalization;
using System.Text.RegularExpressions;
using A360.Domain.Notifications;
using A360.Repository.Repositories;
using A360.Repository.Transactions;
using MongoDB.Driver;

namespace A360.SharedPlatform.Api.NotificationEngine.EventBased;

/// <summary>An event a module publishes. <see cref="EventId"/> is the idempotency key (none: a new one is made).</summary>
public sealed record PublishNotificationEventCommand(
    string? EventId,
    string? EventType,
    string? SourceModule,
    string? Severity,
    string? Title,
    string? Message,
    string? Reference,
    string? AssetId,
    string? Link,
    Dictionary<string, string>? Data,
    List<string>? RecipientUsers,
    List<string>? RecipientRoles,
    DateTime? OccurredAt,
    string? ClientId,
    string? TenantId);

public sealed record PublishNotificationEventResult(NotificationEventRecord Record, bool Duplicate);

/// <summary>One send of a rule: these channels to these people (a rule with per-channel recipients has one per channel).</summary>
public sealed record NotificationPlanSend(IReadOnlyList<string> Channels, IReadOnlyList<string> Users, IReadOnlyList<string> Roles, IReadOnlyList<string> Addresses)
{
    public bool HasRecipients => Users.Count + Roles.Count + Addresses.Count > 0;
}

/// <summary>A rule that matches an event, and who it would tell (<see cref="Users"/> etc. are everyone across its sends).</summary>
public sealed record NotificationRulePlan(
    NotificationRule Rule, NotificationTemplate? Template, EscalationPolicy? Policy, IReadOnlyList<string> Users, IReadOnlyList<string> Roles,
    IReadOnlyList<string> Addresses, IReadOnlyList<string> Warnings, IReadOnlyList<NotificationPlanSend> Sends);

/// <summary>Which rules match an event: type, source module, severity and every condition.</summary>
public static partial class NotificationRuleMatcher
{
    [GeneratedRegex(@"^\s*([-+]?\d+(?:[.,]\d+)?)")]
    private static partial Regex LeadingNumber();

    public static bool Matches(NotificationRule rule, NotificationEventRecord e, IReadOnlyDictionary<string, string> values) =>
        rule.Status == NotificationRuleStatus.Active
        && (rule.EventTypes.Count == 0 || rule.EventTypes.Contains(e.EventType, StringComparer.OrdinalIgnoreCase))
        && (rule.SourceModules.Count == 0 || rule.SourceModules.Contains(e.SourceModule, StringComparer.OrdinalIgnoreCase))
        && NotificationSeverities.Rank(e.Severity) >= NotificationSeverities.Rank(rule.MinSeverity)
        && rule.Conditions.All(c => Holds(c, values));

    public static bool Holds(NotificationRuleCondition condition, IReadOnlyDictionary<string, string> values)
    {
        var field = condition.Field.Trim();
        if (field.StartsWith("data.", StringComparison.OrdinalIgnoreCase)) field = field[5..];
        var actual = values.TryGetValue(field, out var found) && !string.IsNullOrWhiteSpace(found) ? found.Trim() : null;
        var expected = condition.Value?.Trim() ?? "";
        if (expected.StartsWith("{{") && expected.EndsWith("}}"))
        {
            // Compared with another field of the event: "Current Qty <= {{reorderLevel}}".
            var other = expected[2..^2].Trim();
            if (other.StartsWith("data.", StringComparison.OrdinalIgnoreCase)) other = other[5..];
            if (!values.TryGetValue(other, out var otherValue) || string.IsNullOrWhiteSpace(otherValue))
            {
                return condition.Operator is NotificationConditionOperators.NotEquals or NotificationConditionOperators.NotExists && actual is null;
            }

            expected = otherValue.Trim();
        }

        return condition.Operator switch
        {
            NotificationConditionOperators.Exists => actual is not null,
            NotificationConditionOperators.NotExists => actual is null,
            NotificationConditionOperators.Equals => actual is not null && actual.Equals(expected, StringComparison.OrdinalIgnoreCase),
            NotificationConditionOperators.NotEquals => actual is null || !actual.Equals(expected, StringComparison.OrdinalIgnoreCase),
            NotificationConditionOperators.Contains => actual is not null && actual.Contains(expected, StringComparison.OrdinalIgnoreCase),
            NotificationConditionOperators.In => actual is not null
                                                 && expected.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                                                     .Contains(actual, StringComparer.OrdinalIgnoreCase),
            NotificationConditionOperators.GreaterThan => actual is not null && Compare(actual, expected) > 0,
            NotificationConditionOperators.GreaterOrEqual => actual is not null && Compare(actual, expected) >= 0,
            NotificationConditionOperators.LessThan => actual is not null && Compare(actual, expected) < 0,
            NotificationConditionOperators.LessOrEqual => actual is not null && Compare(actual, expected) <= 0,
            _ => false
        };
    }

    /// <summary>As numbers (a unit after the number is ignored: "30 °C", "80%"), else as dates ("Today" / "Now" allowed), else as text.</summary>
    private static int Compare(string left, string right)
    {
        if (Number(left) is { } a && Number(right) is { } b)
            return a.CompareTo(b);
        if (Date(left) is { } x && Date(right) is { } y)
            return x.CompareTo(y);
        return string.Compare(left, right, StringComparison.OrdinalIgnoreCase);
    }

    private static decimal? Number(string text)
    {
        if (decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var whole)) return whole;
        // A number with a unit; not a date such as 2026-12-01.
        return LeadingNumber().Match(text) is { Success: true } match && !DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out _)
               && decimal.TryParse(match.Groups[1].Value.Replace(',', '.'), NumberStyles.Number, CultureInfo.InvariantCulture, out var leading)
            ? leading
            : null;
    }

    private static DateTime? Date(string text) => text.Trim().ToLowerInvariant() switch
    {
        "today" => DateTime.UtcNow.Date,
        "now" => DateTime.UtcNow,
        _ => DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out var date) ? date : null
    };
}

/// <summary>
/// Event-based notifications: a module publishes an event; every matching rule tells its people on its channels with its
/// template, and a rule with an escalation policy raises an alert that escalates until acknowledged. The event, its
/// deliveries and its alerts are saved together; publishing the same event again does nothing.
/// </summary>
public sealed class NotificationEventProcessor(
    IMongoClient client,
    NotificationRuleRepository rules,
    NotificationEventRepository events,
    NotificationTemplateRepository templates,
    EscalationPolicyRepository policies,
    NotificationSender sender,
    NotificationAlertService alerts,
    NotificationEngineSettings settings,
    NotificationThrottleRepository throttles,
    TimeProvider? clock = null)
{
    private DateTime Now() => (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;

    /// <summary>The event as it would be saved; throws <see cref="PlatformException"/> (400) when it isn't valid.</summary>
    public NotificationEventRecord Read(PublishNotificationEventCommand command)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(command.EventType) || command.EventType.Length > 150) errors.Add("EventType is required (at most 150 characters).");
        if (string.IsNullOrWhiteSpace(command.SourceModule) || command.SourceModule.Length > 100) errors.Add("SourceModule is required.");
        if (string.IsNullOrWhiteSpace(command.Title) || command.Title.Length > 300) errors.Add("Title is required (at most 300 characters).");
        if (command.Message?.Length > 4000) errors.Add("Message is at most 4000 characters.");
        if (command.EventId?.Length > 200) errors.Add("EventId is at most 200 characters.");
        if ((command.RecipientUsers?.Count ?? 0) + (command.RecipientRoles?.Count ?? 0) > 500) errors.Add("At most 500 named recipients.");
        errors.AddRange(NotificationText.CheckData(command.Data));
        if (errors.Count > 0)
        {
            throw PlatformException.Invalid(string.Join(" ", errors));
        }

        var now = Now();
        return new NotificationEventRecord
        {
            Id = MongoObjectId.Create(),
            EventId = string.IsNullOrWhiteSpace(command.EventId) ? $"evt:{Guid.NewGuid():N}" : command.EventId.Trim(),
            EventType = command.EventType!.Trim(),
            SourceModule = command.SourceModule!.Trim(),
            Severity = NotificationSeverities.All.FirstOrDefault(s => s.Equals(command.Severity?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? NotificationSeverities.Info,
            Title = command.Title!.Trim(),
            Message = Clean(command.Message),
            Reference = Clean(command.Reference),
            AssetId = Clean(command.AssetId),
            Link = Clean(command.Link),
            Data = command.Data is null ? [] : new Dictionary<string, string>(command.Data.Where(d => d.Value is not null), StringComparer.Ordinal),
            RecipientUsers = List(command.RecipientUsers),
            RecipientRoles = List(command.RecipientRoles),
            OccurredAt = command.OccurredAt?.ToUniversalTime() ?? now,
            ReceivedAt = now,
            ClientId = command.ClientId,
            TenantId = command.TenantId,
            CreatedAt = now,
            CreatedBy = command.SourceModule.Trim(),
            Status = NotificationEventStatus.NoMatch
        };
    }

    /// <summary>The rules that match the event and who each would tell (nothing is saved or sent).</summary>
    public async Task<IReadOnlyList<NotificationRulePlan>> PlanAsync(NotificationEventRecord record, CancellationToken cancellationToken)
    {
        var values = NotificationText.Values(record, settings.AppBaseUrl);
        var plans = new List<NotificationRulePlan>();
        foreach (var rule in await rules.CandidatesAsync(record.ClientId, record.EventType, cancellationToken))
        {
            if (!NotificationRuleMatcher.Matches(rule, record, values))
            {
                continue;
            }

            var warnings = new List<string>();
            NotificationTemplate? template = null;
            if (rule.TemplateCode is { } templateCode)
            {
                template = await templates.GetByCodeAsync(templateCode, record.ClientId, cancellationToken);
                if (template is null || !NotificationTemplateStatus.Usable(template.Status))
                {
                    warnings.Add($"Template {templateCode} is missing, a draft or inactive; the event's own wording is used.");
                    template = null;
                }
            }

            EscalationPolicy? policy = null;
            if (rule.EscalationPolicyCode is { } policyCode)
            {
                policy = await policies.GetByCodeAsync(policyCode, record.ClientId, cancellationToken);
                if (policy is null || !EscalationPolicyStatus.Usable(policy.Status) || policy.Levels.Count == 0)
                {
                    warnings.Add($"Escalation policy {policyCode} is missing, paused or inactive; no alert is raised.");
                    policy = null;
                }
            }

            var sends = new List<NotificationPlanSend>();
            if (rule.Actions.Count > 0)
            {
                // Event-Based screen: each channel to its own people; a channel left blank goes to the people the event names.
                foreach (var action in rule.Actions)
                {
                    var (groupUsers, groupRoles) = NotificationRecipientGroups.Expand(action.Groups, values);
                    var blank = action.Users.Count + action.Roles.Count + action.Addresses.Count + action.Groups.Count == 0;
                    sends.Add(new NotificationPlanSend(
                        [action.Channel],
                        Distinct(action.Users.Concat(groupUsers).Concat(blank ? record.RecipientUsers : [])),
                        Distinct(action.Roles.Concat(groupRoles).Concat(blank ? record.RecipientRoles : [])),
                        Distinct(action.Addresses)));
                }
            }
            else
            {
                var r = rule.Recipients;
                var (groupUsers, groupRoles) = NotificationRecipientGroups.Expand(r.Groups, values);
                var users = r.Users.Concat(r.IncludeEventRecipients ? record.RecipientUsers : [])
                    .Concat(r.DataFields.SelectMany(field => values.TryGetValue(field, out var held)
                        ? held.Split([',', ';'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                        : []))
                    .Concat(groupUsers);
                var roles = r.Roles.Concat(r.IncludeEventRecipients ? record.RecipientRoles : []).Concat(groupRoles);
                sends.Add(new NotificationPlanSend(rule.Channels, Distinct(users), Distinct(roles), Distinct(r.Addresses)));
            }

            if (!sends.Any(s => s.HasRecipients))
            {
                warnings.Add("Nobody to tell for this event.");
            }

            plans.Add(new NotificationRulePlan(
                rule, template, policy, Distinct(sends.SelectMany(s => s.Users)), Distinct(sends.SelectMany(s => s.Roles)), Distinct(sends.SelectMany(s => s.Addresses)),
                warnings, sends));
        }

        return plans;
    }

    private static List<string> Distinct(IEnumerable<string> values) => values.Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    public async Task<PublishNotificationEventResult> PublishAsync(PublishNotificationEventCommand command, CancellationToken cancellationToken)
    {
        var record = Read(command);
        if (await events.GetByEventIdAsync(record.EventId, record.ClientId, cancellationToken) is { } existing)
        {
            return new PublishNotificationEventResult(existing, true);
        }

        var plans = await PlanAsync(record, cancellationToken);
        var escalationRules = await policies.TriggeredByAsync(record.ClientId, record.EventType, cancellationToken);
        var raised = new List<NotificationAlert>();
        try
        {
            await MongoTransactions.RunAsync(client, async token =>
            {
                record.Matches = [];
                raised.Clear();
                await events.CreateAsync(record, token);
                foreach (var plan in plans.Where(p => p.Sends.Any(s => s.HasRecipients)))
                {
                    if (plan.Rule.ThrottleMinutes is > 0 and var minutes
                        && !await throttles.TryFireAsync(plan.Rule.Id, record.Reference ?? record.AssetId ?? record.Title, minutes, record.ReceivedAt, token))
                    {
                        // Told about this record a moment ago: noted, nobody is told again.
                        record.Matches.Add(new NotificationRuleMatch { RuleId = plan.Rule.Id, RuleName = plan.Rule.Name, Suppressed = true });
                        continue;
                    }

                    var values = NotificationText.Values(record, settings.AppBaseUrl);
                    var alert = plan.Policy is null ? null : await alerts.RaiseAsync(record, plan, token);
                    if (alert is not null)
                    {
                        values["alert.number"] = alert.Number;
                        raised.Add(alert);
                    }

                    int inApp = 0, emails = 0, sms = 0;
                    var sends = plan.Sends.Where(s => s.HasRecipients).ToList();
                    for (var i = 0; i < sends.Count; i++)
                    {
                        var send = sends[i];
                        var sent = await sender.SendAsync(new NotificationSendRequest(
                            sends.Count == 1 ? $"nev:{record.Id}:{plan.Rule.Id}" : $"nev:{record.Id}:{plan.Rule.Id}:{i + 1}", NotificationDeliveryOrigins.Event,
                            send.Channels, plan.Template, values, send.Users, send.Roles, send.Addresses, record.EventType, record.SourceModule, record.Severity,
                            record.Reference, record.AssetId, record.Link, record.EventId, record.ClientId, record.TenantId, plan.Rule.Id, plan.Rule.Name,
                            RetryDelaysMinutes: plan.Rule.RetryPolicy?.DelaysMinutes, Execution: plan.Rule.Execution.Mode), token);
                        inApp += sent.InAppRecipients;
                        emails += sent.Emails;
                        sms += sent.Sms;
                    }

                    await rules.MarkExecutedAsync(plan.Rule.Id, record.ReceivedAt, token);
                    record.Matches.Add(new NotificationRuleMatch
                    {
                        RuleId = plan.Rule.Id, RuleName = plan.Rule.Name, Channels = sends.SelectMany(s => s.Channels).Distinct().ToList(), InAppRecipients = inApp,
                        Emails = emails, Sms = sms, AlertId = alert?.Id
                    });
                }

                // Escalation rules with this triggering event raise their own alert; their levels tell people from then on.
                foreach (var policy in escalationRules.Where(p => p.Levels.Count > 0))
                {
                    var alert = await alerts.RaiseForPolicyAsync(record, policy, token);
                    raised.Add(alert);
                    record.Matches.Add(new NotificationRuleMatch { RuleId = policy.Id, RuleName = $"Escalation: {policy.Name}", AlertId = alert.Id });
                }

                record.Status = record.Matches.Count > 0 ? NotificationEventStatus.Processed : NotificationEventStatus.NoMatch;
                await events.UpdateAsync(record.Id, record, token);
            }, cancellationToken);
        }
        catch (MongoException exception) when (IsDuplicateKey(exception))
        {
            // Published twice at the same moment: the other one did the work.
            return new PublishNotificationEventResult(
                await events.GetByEventIdAsync(record.EventId, record.ClientId, cancellationToken) ?? throw exception, true);
        }

        // A first level due at once ("0 – 4 hours") is told now rather than at the next escalation scan.
        await alerts.EscalateDueAsync(raised.Where(a => a.NextEscalationAt <= Now()).Select(a => a.Id), cancellationToken);
        return new PublishNotificationEventResult(record, false);
    }

    private static bool IsDuplicateKey(MongoException exception) =>
        exception is MongoWriteException { WriteError.Category: ServerErrorCategory.DuplicateKey }
        || (exception is MongoCommandException command && command.Code == 11000);

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static List<string> List(List<string>? values) =>
        (values ?? []).Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
}
