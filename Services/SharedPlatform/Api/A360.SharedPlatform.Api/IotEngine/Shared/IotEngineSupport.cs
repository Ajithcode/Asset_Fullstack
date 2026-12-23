using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using A360.Domain.Notifications;
using A360.Repository.Outbox;
using A360.Repository.Sequences;
using A360.SharedPlatform.Api.NotificationEngine.EmailSms;
using A360.SharedPlatform.Api.NotificationEngine.EventBased;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.SharedPlatform.Api.IotEngine.Shared;

public sealed class IotEngineSettings
{
    public const string SectionName = "IotEngine";

    /// <summary>Header devices send their connection key in.</summary>
    public const string KeyHeader = "X-IoT-Key";

    /// <summary>Messages in one ingest call.</summary>
    public int MaxBatchSize { get; set; } = 500;

    /// <summary>Values in one message.</summary>
    public int MaxValuesPerMessage { get; set; } = 100;

    /// <summary>A device clock this far ahead of the server is refused.</summary>
    public int MaxClockSkewMinutes { get; set; } = 5;

    /// <summary>Readings are deleted this long after they arrived.</summary>
    public int ReadingRetentionDays { get; set; } = 90;

    public int RejectionRetentionDays { get; set; } = 14;

    /// <summary>Integration Logs are deleted this long after they were written.</summary>
    public int LogRetentionDays { get; set; } = 30;

    public int DefaultOfflineAfterMinutes { get; set; } = 15;

    /// <summary>Background check for devices gone silent.</summary>
    public bool MonitorEnabled { get; set; } = true;

    public int MonitorScanSeconds { get; set; } = 60;

    /// <summary>Roll-ups, retention and the event archive are brought up to date this often.</summary>
    public int KeeperScanSeconds { get; set; } = 300;

    /// <summary>With back-pressure on (Data Processing › Settings), a client sending more than this is asked to wait.</summary>
    public int MaxMessagesPerMinute { get; set; } = 60_000;

    /// <summary>Tell an event's people in-app (Notifications module inbox).</summary>
    public bool NotificationsEnabled { get; set; } = true;

    /// <summary>Also publish each event to the Notification Engine, so its rules can add email, SMS and escalation.</summary>
    public bool PublishToNotificationEngine { get; set; } = true;

    /// <summary>Front-end paths; {id} is replaced.</summary>
    public string EventLink { get; set; } = "/shared-platform/iot-engine/events/{id}";

    public string DeviceLink { get; set; } = "/shared-platform/iot-engine/devices/{id}";
}

/// <summary>Record numbers from Administration › Numbering Sequences, falling back to IOC- / IOD- / IOR- / IOE- counters.</summary>
public sealed class IotNumbers(INumberingService numbering)
{
    public const string Module = "Shared Platform Services";

    private static readonly NumberingDefault Connection = new("platform_iot_connection", n => $"IOC-{n:D3}");
    private static readonly NumberingDefault Device = new("platform_iot_device", n => $"IOD-{n:D5}");
    private static readonly NumberingDefault Rule = new("platform_iot_rule", n => $"IOR-{n:D3}");
    private static readonly NumberingDefault Event = new("platform_iot_event", n => $"IOE-{n:D6}");

    public Task<string> ConnectionAsync(string? clientId, CancellationToken cancellationToken) =>
        numbering.NextAsync(Module, "IoT Connection", Connection, clientId, cancellationToken);

    public Task<string> DeviceAsync(string? clientId, CancellationToken cancellationToken) =>
        numbering.NextAsync(Module, "IoT Device", Device, clientId, cancellationToken);

    public Task<string> RuleAsync(string? clientId, CancellationToken cancellationToken) =>
        numbering.NextAsync(Module, "IoT Event Rule", Rule, clientId, cancellationToken);

    public Task<string> EventAsync(string? clientId, CancellationToken cancellationToken) =>
        numbering.NextAsync(Module, "IoT Event", Event, clientId, cancellationToken);
}

/// <summary>Connection keys: random, shown once, kept as SHA-256.</summary>
public static class IotKeys
{
    public static string NewKey() => "iot_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();

    public static string Hash(string key) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key.Trim()))).ToLowerInvariant();

    public static string Prefix(string key) => key[..Math.Min(10, key.Length)];
}

public static class IotText
{
    private static readonly Regex KeyPattern = new("^[A-Za-z0-9_-]{1,64}$", RegexOptions.Compiled);
    private static readonly Regex CodePattern = new("^[A-Za-z0-9][A-Za-z0-9_-]{0,29}$", RegexOptions.Compiled);

    public static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    public static List<string> List(IEnumerable<string>? values) =>
        (values ?? []).Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>"user:{name}" / "role:{name}" in lower case.</summary>
    public static List<string> Keys(IEnumerable<string> users, IEnumerable<string> roles) =>
        users.Select(u => "user:" + u.Trim().ToLowerInvariant()).Concat(roles.Select(r => "role:" + r.Trim().ToLowerInvariant())).Distinct().ToList();

    /// <summary>A metric key: letters, digits, '_' or '-', at most 64 (stored as a field name, so no '.' or '$').</summary>
    public static bool IsMetricKey(string? key) => key is not null && KeyPattern.IsMatch(key);

    public static bool IsCode(string? code) => code is not null && CodePattern.IsMatch(code);

    /// <summary>A number without trailing noise, e.g. 71.2 / 80 / true.</summary>
    public static string Format(double? number, bool? flag, string? text) =>
        number is { } n ? n.ToString("0.######", CultureInfo.InvariantCulture) : flag is { } f ? (f ? "true" : "false") : text ?? "";

    public static string WithUnit(string value, string? unit) => string.IsNullOrWhiteSpace(unit) ? value : $"{value} {unit}";

    public static string Pick(string? value, string[] allowed, string fallback) =>
        value is null ? fallback : allowed.FirstOrDefault(a => a.Equals(value.Trim(), StringComparison.OrdinalIgnoreCase)) ?? "";
}

/// <summary>Validation errors in the shape of Results.ValidationProblem.</summary>
public sealed class IotErrors : Dictionary<string, string[]>
{
    public void Add(string field, string message) => this[field] = TryGetValue(field, out var list) ? [.. list, message] : [message];
}

/// <summary>Read-only look-up of Tracking › IoT Devices, to link a device there (and take its asset and site).</summary>
public sealed class TrackingDevices(IMongoDatabase database)
{
    public const string Collection = "IoTDevice";

    public sealed record TrackingDevice(string DeviceId, string? Name, string? AssetId, string? AssetCode, string? SiteId);

    public async Task<TrackingDevice?> FindAsync(string deviceId, string? clientId, CancellationToken cancellationToken)
    {
        var f = Builders<BsonDocument>.Filter;
        var filter = f.Ne("is_deleted", true) & f.Eq("device_id", deviceId.Trim());
        if (!string.IsNullOrWhiteSpace(clientId)) filter &= f.Eq("client_id", clientId) | f.Exists("client_id", false) | f.Eq("client_id", BsonNull.Value);
        var document = await database.GetCollection<BsonDocument>(Collection).Find(filter, new FindOptions { Collation = new Collation("en", strength: CollationStrength.Secondary) })
            .FirstOrDefaultAsync(cancellationToken);
        if (document is null) return null;

        string? Text(string field) => document.TryGetValue(field, out var v) && v.IsString && !string.IsNullOrWhiteSpace(v.AsString) ? v.AsString.Trim() : null;
        return new TrackingDevice(Text("device_id")!, Text("device_name"), Text("asset_registration_id"), Text("asset_code"), Text("site_id"));
    }
}

/// <summary>
/// Tells an event's people: in-app through the shared Notifications outbox, and (if set) as an event to the Notification
/// Engine, whose rules may add email, SMS and escalation. Both are queued in the event's transaction and keyed by it.
/// </summary>
public sealed class IotNotifier(IOutbox outbox, IotEngineSettings settings)
{
    public const string SourceModule = "Shared Platform Services";

    /// <param name="options">The client's settings: which channels, and whether events are passed on at all.</param>
    public async Task EventRaisedAsync(IotEvent iotEvent, CancellationToken cancellationToken, IotClientSettings? options = null)
    {
        if (options?.Processing.ModulesOutput == false) return;
        if (settings.NotificationsEnabled && options?.Events.InApp != false && iotEvent.NotifiedUsers.Count + iotEvent.NotifiedRoles.Count > 0)
        {
            await outbox.EnqueueAsync(PlatformNotifications.MessageType, $"iot-event:{iotEvent.Id}:inapp", new NotificationEvent(
                EventIdOf(iotEvent), EventTypeOf(iotEvent), SourceModule, iotEvent.Title, MessageOf(iotEvent), iotEvent.Severity, iotEvent.AssetId,
                iotEvent.DeviceNumber ?? iotEvent.Number, LinkOf(iotEvent, settings), iotEvent.NotifiedUsers, iotEvent.NotifiedRoles, iotEvent.ClientId,
                iotEvent.RaisedAt), cancellationToken);
        }

        if (settings.PublishToNotificationEngine)
        {
            await outbox.EnqueueAsync(IotNotificationEngineHandler.MessageType, $"iot-event:{iotEvent.Id}:engine", new IotEventMessage(iotEvent.Id), cancellationToken);
        }

        if (options is { Events: { Email: true } or { Sms: true } })
        {
            // The rule's people; addresses are only named in the default recipients.
            var toDefaults = iotEvent.NotifiedUsers.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(options.Events.Recipients.Users)
                             && iotEvent.NotifiedRoles.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(options.Events.Recipients.Roles);
            await ChannelsAsync(iotEvent, 0, iotEvent.NotifiedUsers, iotEvent.NotifiedRoles, toDefaults ? options.Events.Recipients.Addresses : [], options, cancellationToken);
        }

        if (iotEvent.FollowUp is { Action: IotRuleActions.RaiseIncident, Status: IotFollowUpStatus.Requested })
        {
            await outbox.EnqueueAsync(IotIncidentHandler.MessageType, $"iot-event:{iotEvent.Id}:incident", new IotEventMessage(iotEvent.Id), cancellationToken);
        }
    }

    /// <summary>Tells an escalation level's people, on the client's channels.</summary>
    public async Task EscalatedAsync(IotEvent iotEvent, int level, IotAudience people, IotClientSettings options, CancellationToken cancellationToken)
    {
        if (!options.Processing.ModulesOutput) return;
        if (settings.NotificationsEnabled && options.Events.InApp && people.Users.Count + people.Roles.Count > 0)
        {
            var key = $"iot-event:{iotEvent.Id}:L{level}";
            await outbox.EnqueueAsync(PlatformNotifications.MessageType, $"{key}:inapp", new NotificationEvent(
                key, EventTypeOf(iotEvent), SourceModule, EscalationTitle(iotEvent, level), MessageOf(iotEvent), iotEvent.Severity, iotEvent.AssetId,
                iotEvent.DeviceNumber ?? iotEvent.Number, LinkOf(iotEvent, settings), people.Users, people.Roles, iotEvent.ClientId, iotEvent.EscalatedAt ?? iotEvent.RaisedAt), cancellationToken);
        }

        await ChannelsAsync(iotEvent, level, people.Users, people.Roles, people.Addresses, options, cancellationToken);
    }

    public static string EscalationTitle(IotEvent iotEvent, int level) => $"Escalated (level {level}): {iotEvent.Title}";

    private async Task ChannelsAsync(
        IotEvent iotEvent, int level, List<string> users, List<string> roles, List<string> addresses, IotClientSettings options, CancellationToken cancellationToken)
    {
        var channels = new List<string>();
        if (options.Events.Email) channels.Add(NotificationChannelNames.Email);
        if (options.Events.Sms) channels.Add(NotificationChannelNames.Sms);
        if (channels.Count == 0 || users.Count + roles.Count + addresses.Count == 0) return;
        await outbox.EnqueueAsync(IotEventChannelHandler.MessageType, $"iot-event:{iotEvent.Id}:L{level}:channels",
            new IotChannelMessage(iotEvent.Id, level, channels, [.. users], [.. roles], [.. addresses]), cancellationToken);
    }

    public static string EventIdOf(IotEvent iotEvent) => $"iot-event:{iotEvent.Id}";

    public static string EventTypeOf(IotEvent iotEvent) =>
        iotEvent.Kind == IotEventKinds.Offline ? NotificationEventTypes.IotDeviceOffline : NotificationEventTypes.IotEventRaised;

    public static string MessageOf(IotEvent iotEvent) =>
        (iotEvent.Message is { Length: > 0 } message ? message + " " : "")
        + $"{iotEvent.Number} at {iotEvent.RaisedAt:dd MMM yyyy HH:mm} UTC.";

    public static string LinkOf(IotEvent iotEvent, IotEngineSettings settings) => iotEvent.Link ?? settings.EventLink.Replace("{id}", iotEvent.Id);
}

/// <summary>An event to hand to the Notification Engine (outbox payload).</summary>
public sealed record IotEventMessage(string EventId);

/// <summary>Email / SMS about an event or its escalation (level 1 …; 0: raised).</summary>
public sealed record IotChannelMessage(string EventId, int Level, List<string> Channels, List<string> Users, List<string> Roles, List<string> Addresses);

/// <summary>Sends an event's email / SMS through the Notification Engine (its delivery log, limits and retries); once per event, level and address.</summary>
public sealed class IotEventChannelHandler(IServiceScopeFactory scopes, IotEngineSettings settings) : IOutboxHandler
{
    public const string MessageType = "iot-engine.event-channels";

    public string Type => MessageType;

    public async Task HandleAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        using var scope = scopes.CreateScope();
        var payload = message.PayloadAs<IotChannelMessage>();
        if (await scope.ServiceProvider.GetRequiredService<IotEventRepository>().GetByIdAsync(payload.EventId, cancellationToken) is not { } e) return;
        await scope.ServiceProvider.GetRequiredService<NotificationSender>().SendAsync(Request(e, payload, settings), cancellationToken);
    }

    public static NotificationSendRequest Request(IotEvent e, IotChannelMessage payload, IotEngineSettings settings)
    {
        var command = IotNotificationEngineHandler.Command(e, settings);
        var title = payload.Level == 0 ? e.Title : IotNotifier.EscalationTitle(e, payload.Level);
        var values = new Dictionary<string, string>(command.Data ?? new Dictionary<string, string>(), StringComparer.OrdinalIgnoreCase)
        {
            ["title"] = title, ["message"] = IotNotifier.MessageOf(e), ["severity"] = e.Severity, ["sourceModule"] = IotNotifier.SourceModule,
            ["reference"] = e.DeviceNumber ?? e.Number, ["link"] = IotNotifier.LinkOf(e, settings)
        };
        return new NotificationSendRequest($"iot-event:{e.Id}:L{payload.Level}", payload.Level == 0 ? NotificationDeliveryOrigins.Event : NotificationDeliveryOrigins.Escalation,
            payload.Channels, null, values, payload.Users, payload.Roles, payload.Addresses, IotNotifier.EventTypeOf(e), IotNotifier.SourceModule, e.Severity,
            e.DeviceNumber ?? e.Number, e.AssetId, IotNotifier.LinkOf(e, settings), IotNotifier.EventIdOf(e), e.ClientId, e.TenantId, e.RuleId, e.RuleName,
            EscalationLevel: payload.Level == 0 ? null : payload.Level);
    }
}

/// <summary>Raise Incident: logs the event in the Issue &amp; Exception Engine, assigned to the rule's person. The incident takes the event's id, so it is logged once.</summary>
public sealed class IotIncidentHandler(IServiceScopeFactory scopes) : IOutboxHandler
{
    public const string MessageType = "iot-engine.raise-incident";
    public const string SourceModule = "IoT Engine";

    public string Type => MessageType;

    public async Task HandleAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        using var scope = scopes.CreateScope();
        var services = scope.ServiceProvider;
        var events = services.GetRequiredService<IotEventRepository>();
        if (await events.GetByIdAsync(message.PayloadAs<IotEventMessage>().EventId, cancellationToken) is not { FollowUp: { Status: not IotFollowUpStatus.Done } followUp } e) return;

        var now = IssueTimes.Now();
        var records = services.GetRequiredService<IssueRecordRepository>();
        var record = await records.GetByIdAsync(e.Id, cancellationToken);
        if (record is null)
        {
            var errors = new Dictionary<string, string[]>();
            if (await services.GetRequiredService<IssuePeople>().ResolveAsync(followUp.AssignTo, "AssignTo", "Assigned to", errors, cancellationToken) is not { } assignee)
            {
                followUp.Status = IotFollowUpStatus.Failed;
                followUp.Note = $"The incident wasn't logged: {string.Join("; ", errors.Values.SelectMany(v => v))}.";
                await events.SetFollowUpAsync(e.Id, followUp, new IotEventEntry { At = now, Action = IotEventActions.FollowUp, By = IotEventService.Actor, Remarks = followUp.Note }, cancellationToken);
                return;
            }

            var settings = services.GetRequiredService<IssueExceptionEngineSettings>();
            record = new IssueRecord
            {
                Id = e.Id, Type = IssueTypes.Incident, Category = "IoT Event", Title = e.Title.Length > 200 ? e.Title[..200] : e.Title, Description = IotNotifier.MessageOf(e),
                Priority = IssuePriorities.All.Contains(e.Severity) ? e.Severity : IssuePriorities.Low, AssignedTo = assignee, Asset = e.AssetCode, AssetId = e.AssetId,
                Location = e.Location ?? e.SiteName, SourceModule = SourceModule, SourceId = e.Id, SourceNumber = e.Number, Status = IssueStatus.Open, Stage = IssueStages.Reported,
                ReportedBy = new IssuePerson { Key = SourceModule, Name = SourceModule }, ClientId = e.ClientId, TenantId = e.TenantId, CreatedAt = now, CreatedBy = SourceModule,
                UpdatedAt = now, UpdatedBy = SourceModule, EscalationLevel = 1
            };
            record.DueAt = IssueTimes.DueAt(now, record.Priority, settings);
            record.Number = await services.GetRequiredService<IssueNumbers>().RecordAsync(record.Type, e.ClientId, cancellationToken);
            record.History.Add(new IssueHistoryEntry { At = now, By = SourceModule, Action = "Reported", Note = $"Raised by rule {e.RuleCode} from event {e.Number}, assigned to {record.AssignedTo}" });
            record = await records.CreateAsync(record, cancellationToken);
            await services.GetRequiredService<IssueNotifier>().AssignedAsync(
                record, new PlatformCaller(PlatformActor.System(SourceModule), null, e.ClientId, e.TenantId), now, cancellationToken);
        }

        followUp.Status = IotFollowUpStatus.Done;
        followUp.Reference = record.Number;
        followUp.HandledBy = IotEventService.Actor;
        followUp.HandledAt = now;
        await events.SetFollowUpAsync(e.Id, followUp, new IotEventEntry { At = now, Action = IotEventActions.FollowUp, By = IotEventService.Actor, Remarks = $"Incident {record.Number} raised" }, cancellationToken);
    }
}

/// <summary>Names typed or picked on the screens → users, roles and addresses.</summary>
public sealed class IotPeople(PlatformUsers users)
{
    public sealed record Found(IotAudience People, IReadOnlyList<string> Unknown);

    /// <summary>Each name is a role of an active user, an active user (user name, id, email or full name) or an email address; anything else is unknown.</summary>
    public async Task<Found> ClassifyAsync(IEnumerable<string>? names, CancellationToken cancellationToken)
    {
        var people = new IotAudience();
        var unknown = new List<string>();
        var wanted = IotText.List(names);
        if (wanted.Count == 0) return new Found(people, unknown);
        var active = await users.ActiveAsync(cancellationToken);
        foreach (var name in wanted)
        {
            bool Is(string? value) => string.Equals(value, name, StringComparison.OrdinalIgnoreCase);
            if (active.Select(u => u.Role).FirstOrDefault(Is) is { } role) people.Roles.Add(role);
            else if (active.FirstOrDefault(u => Is(u.Key) || Is(u.UserId) || Is(u.UserName) || Is(u.Email)) is { } user) people.Users.Add(user.Key);
            else if (active.Where(u => Is(u.Name)).ToList() is { Count: 1 } named) people.Users.Add(named[0].Key);
            else if (System.Net.Mail.MailAddress.TryCreate(name, out var mail) && mail.Address == name) people.Addresses.Add(name);
            else unknown.Add(name);
        }

        return new Found(people, unknown);
    }
}

/// <summary>Publishes an IoT event to the Notification Engine's event intake (idempotent on the event's id).</summary>
public sealed class IotNotificationEngineHandler(IServiceScopeFactory scopes, IotEngineSettings settings) : IOutboxHandler
{
    public const string MessageType = "iot-engine.notification-event";

    public string Type => MessageType;

    public async Task HandleAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        using var scope = scopes.CreateScope();
        var services = scope.ServiceProvider;
        var iotEvent = await services.GetRequiredService<IotEventRepository>().GetByIdAsync(message.PayloadAs<IotEventMessage>().EventId, cancellationToken);
        if (iotEvent is not null)
        {
            await services.GetRequiredService<NotificationEventProcessor>().PublishAsync(Command(iotEvent, settings), cancellationToken);
        }
    }

    public static PublishNotificationEventCommand Command(IotEvent e, IotEngineSettings settings)
    {
        var data = new Dictionary<string, string>(StringComparer.Ordinal) { ["eventNumber"] = e.Number, ["eventKind"] = e.Kind };
        void Put(string key, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value)) data[key] = value;
        }

        Put("ruleCode", e.RuleCode);
        Put("ruleName", e.RuleName);
        Put("deviceNumber", e.DeviceNumber);
        Put("deviceKey", e.DeviceKey);
        Put("deviceName", e.DeviceName);
        Put("deviceType", e.DeviceType);
        Put("assetCode", e.AssetCode);
        Put("siteId", e.SiteId);
        Put("metric", e.MetricKey);
        Put("unit", e.Unit);
        Put("condition", e.Condition);
        Put("value", e.TriggerValue);
        Put("recordModule", e.SourceModule);
        Put("recordType", e.RecordType);
        Put("recordId", e.RecordId);

        return new PublishNotificationEventCommand(
            IotNotifier.EventIdOf(e), IotNotifier.EventTypeOf(e), IotNotifier.SourceModule, e.Severity, e.Title, IotNotifier.MessageOf(e),
            e.DeviceNumber ?? e.Number, e.AssetId, IotNotifier.LinkOf(e, settings), data, [.. e.NotifiedUsers], [.. e.NotifiedRoles], e.RaisedAt, e.ClientId, e.TenantId);
    }
}
