using System.Globalization;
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

/// <summary>A rule that matches an event, and who it would tell.</summary>
public sealed record NotificationRulePlan(
    NotificationRule Rule, NotificationTemplate? Template, EscalationPolicy? Policy, IReadOnlyList<string> Users, IReadOnlyList<string> Roles,
    IReadOnlyList<string> Addresses, IReadOnlyList<string> Warnings);

/// <summary>Which rules match an event: type, source module, severity and every condition.</summary>
public static class NotificationRuleMatcher
{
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
            NotificationConditionOperators.LessThan => actual is not null && Compare(actual, expected) < 0,
            _ => false
        };
    }

    /// <summary>As numbers, else as dates, else as text.</summary>
    private static int Compare(string left, string right)
    {
        if (decimal.TryParse(left, NumberStyles.Number, CultureInfo.InvariantCulture, out var a) && decimal.TryParse(right, NumberStyles.Number, CultureInfo.InvariantCulture, out var b))
            return a.CompareTo(b);
        if (DateTime.TryParse(left, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out var x)
            && DateTime.TryParse(right, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out var y))
            return x.CompareTo(y);
        return string.Compare(left, right, StringComparison.OrdinalIgnoreCase);
    }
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
                if (template is null || template.Status == NotificationTemplateStatus.Inactive)
                {
                    warnings.Add($"Template {templateCode} is missing or inactive; the event's own wording is used.");
                    template = null;
                }
            }

            EscalationPolicy? policy = null;
            if (rule.EscalationPolicyCode is { } policyCode)
            {
                policy = await policies.GetByCodeAsync(policyCode, record.ClientId, cancellationToken);
                if (policy is null || policy.Status == EscalationPolicyStatus.Inactive || policy.Levels.Count == 0)
                {
                    warnings.Add($"Escalation policy {policyCode} is missing or inactive; no alert is raised.");
                    policy = null;
                }
            }

            var r = rule.Recipients;
            var users = r.Users.Concat(r.IncludeEventRecipients ? record.RecipientUsers : [])
                .Concat(r.DataFields.SelectMany(field => values.TryGetValue(field, out var held)
                    ? held.Split([',', ';'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                    : []))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var roles = r.Roles.Concat(r.IncludeEventRecipients ? record.RecipientRoles : []).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (users.Count + roles.Count + r.Addresses.Count == 0)
            {
                warnings.Add("Nobody to tell for this event.");
            }

            plans.Add(new NotificationRulePlan(rule, template, policy, users, roles, r.Addresses, warnings));
        }

        return plans;
    }

    public async Task<PublishNotificationEventResult> PublishAsync(PublishNotificationEventCommand command, CancellationToken cancellationToken)
    {
        var record = Read(command);
        if (await events.GetByEventIdAsync(record.EventId, record.ClientId, cancellationToken) is { } existing)
        {
            return new PublishNotificationEventResult(existing, true);
        }

        var plans = await PlanAsync(record, cancellationToken);
        try
        {
            await MongoTransactions.RunAsync(client, async token =>
            {
                record.Matches = [];
                await events.CreateAsync(record, token);
                foreach (var plan in plans.Where(p => p.Users.Count + p.Roles.Count + p.Addresses.Count > 0))
                {
                    var values = NotificationText.Values(record, settings.AppBaseUrl);
                    var alert = plan.Policy is null ? null : await alerts.RaiseAsync(record, plan, token);
                    if (alert is not null)
                    {
                        values["alert.number"] = alert.Number;
                    }

                    var sent = await sender.SendAsync(new NotificationSendRequest(
                        $"nev:{record.Id}:{plan.Rule.Id}", NotificationDeliveryOrigins.Event, plan.Rule.Channels, plan.Template, values, plan.Users, plan.Roles,
                        plan.Addresses, record.EventType, record.SourceModule, record.Severity, record.Reference, record.AssetId, record.Link, record.EventId,
                        record.ClientId, record.TenantId, plan.Rule.Id, plan.Rule.Name), token);
                    record.Matches.Add(new NotificationRuleMatch
                    {
                        RuleId = plan.Rule.Id, RuleName = plan.Rule.Name, Channels = [.. plan.Rule.Channels], InAppRecipients = sent.InAppRecipients,
                        Emails = sent.Emails, Sms = sent.Sms, AlertId = alert?.Id
                    });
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

        return new PublishNotificationEventResult(record, false);
    }

    private static bool IsDuplicateKey(MongoException exception) =>
        exception is MongoWriteException { WriteError.Category: ServerErrorCategory.DuplicateKey }
        || (exception is MongoCommandException command && command.Code == 11000);

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static List<string> List(List<string>? values) =>
        (values ?? []).Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
}
