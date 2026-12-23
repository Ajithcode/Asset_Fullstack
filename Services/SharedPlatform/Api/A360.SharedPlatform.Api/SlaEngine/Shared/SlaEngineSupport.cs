using System.Globalization;
using A360.Domain.Notifications;
using A360.Repository.Outbox;
using A360.Repository.Sequences;
using A360.SharedPlatform.Api.NotificationEngine.EmailSms;
using A360.SharedPlatform.Api.NotificationEngine.EventBased;
using A360.SharedPlatform.Domain.NotificationEngine.EmailSms;
using A360.SharedPlatform.Domain.NotificationEngine.Templates;

namespace A360.SharedPlatform.Api.SlaEngine.Shared;

public sealed class SlaEngineSettings
{
    public const string SectionName = "SlaEngine";

    /// <summary>Share of a target's time after which it is At Risk, when the SLA doesn't say.</summary>
    public int DefaultAtRiskPercent { get; set; } = 80;

    public bool MonitorEnabled { get; set; } = true;
    public int MonitorScanSeconds { get; set; } = 30;

    /// <summary>Tell the alert's people in-app (Notifications module inbox).</summary>
    public bool NotificationsEnabled { get; set; } = true;

    /// <summary>
    /// Also publish each alert to the Notification Engine as an event (sla-engine.sla-at-risk / sla-engine.sla-breached),
    /// so its rules can add email, SMS and escalation.
    /// </summary>
    public bool PublishToNotificationEngine { get; set; } = true;

    /// <summary>Front-end paths; {id} is replaced. A clock with its own link (the module record) uses that instead.</summary>
    public string TrackerLink { get; set; } = "/shared-platform/sla-engine/monitoring/{id}";

    public string BreachLink { get; set; } = "/shared-platform/sla-engine/breach-alerts/{id}";

    /// <summary>Business services an SLA can belong to (SLA Definition screen).</summary>
    public List<string> BusinessServices { get; set; } = ["Incident Management", "Service Request", "Maintenance", "Defect Management"];

    /// <summary>Suggested kinds of record for Applicable To (any other record type is allowed too).</summary>
    public List<string> RecordTypes { get; set; } = ["Incident", "Defect", "Service Request", "Maintenance"];

    /// <summary>Usual roles for the Escalation Matrix, offered next to the roles people have.</summary>
    public List<string> EscalationRoles { get; set; } = ["Team Lead", "Service Manager", "Head of Operations", "Client Account Manager"];

    /// <summary>The compliance the business aims for (the SLA Met (Target) card).</summary>
    public int ComplianceTargetPercent { get; set; } = 95;

    /// <summary>The most clocks one chart or report reads (the newest ones; the answer says when there were more).</summary>
    public int MaxStatisticsRecords { get; set; } = 50000;
}

/// <summary>Record numbers from Administration › Numbering Sequences, falling back to SLA- / SLT- / SLB- counters.</summary>
public sealed class SlaNumbers(INumberingService numbering)
{
    public const string Module = "Shared Platform Services";

    private static readonly NumberingDefault Definition = new("platform_sla_definition", n => $"SLA-{n:D3}");
    private static readonly NumberingDefault Tracker = new("platform_sla_tracker", n => $"SLT-{n:D6}");
    private static readonly NumberingDefault Breach = new("platform_sla_breach", n => $"SLB-{n:D6}");

    public Task<string> DefinitionAsync(string? clientId, CancellationToken cancellationToken) =>
        numbering.NextAsync(Module, "SLA Definition", Definition, clientId, cancellationToken);

    public Task<string> TrackerAsync(string? clientId, CancellationToken cancellationToken) =>
        numbering.NextAsync(Module, "SLA Tracker", Tracker, clientId, cancellationToken);

    public Task<string> BreachAsync(string? clientId, CancellationToken cancellationToken) =>
        numbering.NextAsync(Module, "SLA Breach Alert", Breach, clientId, cancellationToken);
}

/// <summary>Whether an SLA's conditions hold on a record's data (field names and text ignore case).</summary>
public static class SlaConditionMatcher
{
    public static bool Matches(SlaPolicy policy, IReadOnlyDictionary<string, string> data) => policy.Conditions.All(c => Holds(c, data));

    public static bool Holds(SlaCondition condition, IReadOnlyDictionary<string, string> data)
    {
        var present = data.TryGetValue(condition.Field.Trim(), out var actual) && !string.IsNullOrWhiteSpace(actual);
        var expected = condition.Value?.Trim() ?? "";
        return condition.Operator switch
        {
            SlaConditionOperators.Exists => present,
            SlaConditionOperators.NotExists => !present,
            _ when !present => condition.Operator == SlaConditionOperators.NotEquals,
            SlaConditionOperators.Equals => string.Equals(actual!.Trim(), expected, StringComparison.OrdinalIgnoreCase),
            SlaConditionOperators.NotEquals => !string.Equals(actual!.Trim(), expected, StringComparison.OrdinalIgnoreCase),
            SlaConditionOperators.Contains => actual!.Contains(expected, StringComparison.OrdinalIgnoreCase),
            SlaConditionOperators.In => expected.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Contains(actual!.Trim(), StringComparer.OrdinalIgnoreCase),
            SlaConditionOperators.GreaterThan => Compare(actual!, expected) > 0,
            SlaConditionOperators.LessThan => Compare(actual!, expected) < 0,
            _ => false
        };
    }

    /// <summary>As numbers when both are numbers, else as dates, else as text.</summary>
    private static int Compare(string actual, string expected)
    {
        if (double.TryParse(actual, NumberStyles.Float, CultureInfo.InvariantCulture, out var a)
            && double.TryParse(expected, NumberStyles.Float, CultureInfo.InvariantCulture, out var b))
        {
            return a.CompareTo(b);
        }

        if (DateTime.TryParse(actual, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out var da)
            && DateTime.TryParse(expected, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out var db))
        {
            return da.CompareTo(db);
        }

        return string.Compare(actual.Trim(), expected, StringComparison.OrdinalIgnoreCase);
    }
}

public static class SlaText
{
    /// <summary>"45 min", "8 h", "2 d 4 h".</summary>
    public static string Duration(double minutes)
    {
        var span = TimeSpan.FromMinutes(Math.Abs(Math.Round(minutes)));
        var text = span.TotalMinutes < 60 ? $"{span.TotalMinutes:0} min"
            : span.TotalHours < 24 ? (span.Minutes == 0 ? $"{(int)span.TotalHours} h" : $"{(int)span.TotalHours} h {span.Minutes} min")
            : span.Hours == 0 ? $"{span.Days} d" : $"{span.Days} d {span.Hours} h";
        return minutes < 0 ? "-" + text : text;
    }

    public static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    public static List<string> List(IEnumerable<string>? values) =>
        (values ?? []).Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>"user:{name}" / "role:{name}" in lower case.</summary>
    public static List<string> Keys(IEnumerable<string> users, IEnumerable<string> roles) =>
        users.Select(u => "user:" + u.Trim().ToLowerInvariant()).Concat(roles.Select(r => "role:" + r.Trim().ToLowerInvariant())).Distinct().ToList();

    /// <summary>Problems with a record's data: at most 100 fields, names without '.' or a leading '$', values at most 1000 characters.</summary>
    public static List<string> CheckData(IReadOnlyDictionary<string, string>? data)
    {
        var errors = new List<string>();
        if (data is null) return errors;
        if (data.Count > 100) errors.Add("At most 100 data fields.");
        foreach (var (key, value) in data)
        {
            if (string.IsNullOrWhiteSpace(key) || key.Length > 100 || key.Contains('.') || key.StartsWith('$')) errors.Add($"Data field name \"{key}\" isn't allowed.");
            if (value?.Length > 1000) errors.Add($"Data field \"{key}\" is longer than 1000 characters.");
        }

        return errors;
    }
}

/// <summary>
/// Tells the people of an alert: in-app through the shared Notifications outbox, and (if set) as an event to the
/// Notification Engine, whose rules may add email, SMS and escalation. Both are queued in the alert's transaction and
/// keyed by the alert, so each goes out once.
/// </summary>
public sealed class SlaNotifier(IOutbox outbox, SlaEngineSettings settings)
{
    public const string SourceModule = "Shared Platform Services";

    public async Task AlertRaisedAsync(SlaBreach breach, CancellationToken cancellationToken)
    {
        if (settings.NotificationsEnabled && breach.NotifiedUsers.Count + breach.NotifiedRoles.Count > 0)
        {
            await outbox.EnqueueAsync(PlatformNotifications.MessageType, $"sla-breach:{breach.Id}:inapp", new NotificationEvent(
                EventIdOf(breach), EventTypeOf(breach), SourceModule, TitleOf(breach), MessageOf(breach), breach.Severity, breach.AssetId, breach.Reference ?? breach.TrackerNumber,
                LinkOf(breach, settings), breach.NotifiedUsers, breach.NotifiedRoles, breach.ClientId, breach.RaisedAt), cancellationToken);
        }

        if (settings.PublishToNotificationEngine)
        {
            await outbox.EnqueueAsync(SlaNotificationEngineHandler.MessageType, $"sla-breach:{breach.Id}:engine", new SlaAlertMessage(breach.Id), cancellationToken);
        }
    }

    /// <summary>
    /// Tells a level of the escalation matrix, on its channels, once per <paramref name="key"/> (queued in the caller's
    /// transaction; see <see cref="SlaEscalationHandler"/>).
    /// </summary>
    public async Task EscalatedAsync(
        string key, SlaEscalationLevel level, IReadOnlyList<string> users, IReadOnlyList<string> roles, string title, string message, string eventType, string severity,
        string? reference, string? assetId, string link, string? clientId, string? tenantId, CancellationToken cancellationToken)
    {
        if (users.Count + roles.Count == 0) return;
        await outbox.EnqueueAsync(SlaEscalationHandler.MessageType, key, new SlaEscalationMessage(
            key, level.Level, level.Channel, [.. users], [.. roles], $"[Level {level.Level}] {title}", $"{message} {level.Action}", eventType, severity, reference, assetId,
            link, clientId, tenantId), cancellationToken);
    }

    public static string EventIdOf(SlaBreach breach) => $"sla-breach:{breach.Id}";

    public static string EventTypeOf(SlaBreach breach) =>
        breach.Kind == SlaBreachKinds.AtRisk ? NotificationEventTypes.SlaAtRisk : NotificationEventTypes.SlaBreached;

    public static string TitleOf(SlaBreach breach) =>
        $"{(breach.Kind == SlaBreachKinds.AtRisk ? "SLA at risk" : "SLA breached")}: {breach.TargetName} — {breach.Reference ?? breach.TrackerNumber}"
        + (breach.Title is { Length: > 0 } title ? $" {title}" : "");

    public static string MessageOf(SlaBreach breach) =>
        $"{breach.DefinitionName}: {breach.TargetName} ({SlaText.Duration(breach.TargetMinutes)}{(breach.CalendarCode is null ? "" : " working time")}) "
        + (breach.Kind == SlaBreachKinds.AtRisk ? "is due" : "was due") + $" {breach.DueAt:dd MMM yyyy HH:mm} UTC. {breach.Number}";

    public static string LinkOf(SlaBreach breach, SlaEngineSettings settings) => breach.Link ?? settings.BreachLink.Replace("{id}", breach.Id);
}

/// <summary>A level of the escalation matrix to tell (outbox payload).</summary>
public sealed record SlaEscalationMessage(
    string Key, int Level, string Channel, List<string> Users, List<string> Roles, string Title, string Message, string EventType, string Severity,
    string? Reference, string? AssetId, string Link, string? ClientId, string? TenantId);

/// <summary>Sends an escalation in-app, by email and / or SMS through the Notification Engine's sender (each address once).</summary>
public sealed class SlaEscalationHandler(IServiceScopeFactory scopes, SlaEngineSettings settings) : IOutboxHandler
{
    public const string MessageType = "sla-engine.escalation";

    public string Type => MessageType;

    public static IReadOnlyList<string> ChannelsOf(string channel) => channel switch
    {
        SlaEscalationChannels.EmailInApp => [NotificationChannelNames.Email, NotificationChannelNames.InApp],
        SlaEscalationChannels.EmailSms => [NotificationChannelNames.Email, NotificationChannelNames.Sms],
        SlaEscalationChannels.Sms => [NotificationChannelNames.Sms],
        SlaEscalationChannels.InApp => [NotificationChannelNames.InApp],
        _ => [NotificationChannelNames.Email]
    };

    public async Task HandleAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        var item = message.PayloadAs<SlaEscalationMessage>();
        var channels = ChannelsOf(item.Channel).Where(c => c != NotificationChannelNames.InApp || settings.NotificationsEnabled).ToList();
        if (channels.Count == 0) return;
        var values = new Dictionary<string, string>
        {
            ["title"] = item.Title, ["message"] = item.Message, ["severity"] = item.Severity, ["sourceModule"] = SlaNotifier.SourceModule, ["link"] = item.Link
        };
        if (item.Reference is not null) values["reference"] = item.Reference;
        using var scope = scopes.CreateScope();
        await scope.ServiceProvider.GetRequiredService<NotificationSender>().SendAsync(new NotificationSendRequest(
            item.Key, NotificationDeliveryOrigins.Escalation, channels, null, values, item.Users, item.Roles, [], item.EventType, SlaNotifier.SourceModule,
            item.Severity, item.Reference, item.AssetId, item.Link, null, item.ClientId, item.TenantId, EscalationLevel: item.Level), cancellationToken);
    }
}

/// <summary>An alert to hand to the Notification Engine (outbox payload).</summary>
public sealed record SlaAlertMessage(string BreachId);

/// <summary>Publishes an SLA alert to the Notification Engine's event intake (idempotent on the alert's event id).</summary>
public sealed class SlaNotificationEngineHandler(IServiceScopeFactory scopes, SlaEngineSettings settings) : IOutboxHandler
{
    public const string MessageType = "sla-engine.notification-event";

    public string Type => MessageType;

    public async Task HandleAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        using var scope = scopes.CreateScope();
        var services = scope.ServiceProvider;
        var breach = await services.GetRequiredService<SlaBreachRepository>().GetByIdAsync(message.PayloadAs<SlaAlertMessage>().BreachId, cancellationToken);
        if (breach is null)
        {
            return;
        }

        var tracker = await services.GetRequiredService<SlaTrackerRepository>().GetByIdAsync(breach.TrackerId, cancellationToken);
        await services.GetRequiredService<NotificationEventProcessor>().PublishAsync(Command(breach, tracker, settings), cancellationToken);
    }

    public static PublishNotificationEventCommand Command(SlaBreach breach, SlaTracker? tracker, SlaEngineSettings settings)
    {
        var data = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, value) in (tracker?.Data ?? []).Take(85))  // the event takes at most 100 fields
        {
            data[key] = value;
        }

        data["slaCode"] = breach.DefinitionCode;
        data["slaName"] = breach.DefinitionName;
        data["targetKey"] = breach.TargetKey;
        data["targetName"] = breach.TargetName;
        data["targetMinutes"] = breach.TargetMinutes.ToString(CultureInfo.InvariantCulture);
        if (breach.CalendarCode is not null) data["calendarCode"] = breach.CalendarCode;
        data["dueAt"] = breach.DueAt.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);
        data["alertNumber"] = breach.Number;
        data["alertKind"] = breach.Kind;
        data["trackerNumber"] = breach.TrackerNumber;
        data["recordModule"] = breach.SourceModule;
        data["recordType"] = breach.RecordType;
        data["recordId"] = breach.RecordId;

        return new PublishNotificationEventCommand(
            SlaNotifier.EventIdOf(breach), SlaNotifier.EventTypeOf(breach), SlaNotifier.SourceModule, breach.Severity, SlaNotifier.TitleOf(breach),
            SlaNotifier.MessageOf(breach), breach.Reference ?? breach.TrackerNumber, breach.AssetId, SlaNotifier.LinkOf(breach, settings), data,
            [.. breach.NotifiedUsers], [.. breach.NotifiedRoles], breach.RaisedAt, breach.ClientId, breach.TenantId);
    }
}
