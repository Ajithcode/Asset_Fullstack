using System.Globalization;
using System.Text.RegularExpressions;
using A360.Domain.Notifications;
using A360.SharedPlatform.Api.Common;

namespace A360.SharedPlatform.Api.NotificationEngine.Shared;

/// <summary>A page of a list, as the screens show it.</summary>
public sealed record NotificationPage<T>(IReadOnlyList<T> Items, long Total, int Page, int PageSize)
{
    public static NotificationPage<T> Slice(IReadOnlyList<T> all, int? page, int? pageSize, int defaultSize = 10)
    {
        var size = Math.Clamp(pageSize ?? defaultSize, 1, 1000);
        var number = Math.Max(1, page ?? 1);
        return new NotificationPage<T>(all.Skip((number - 1) * size).Take(size).ToList(), all.Count, number, size);
    }
}

public sealed record NotificationCatalogEvent(string Module, string Code, string Label, string Category = NotificationEventCategories.StatusChange)
{
    /// <summary>A module sends this event today; the others are names agreed for modules to use.</summary>
    public bool Published => NotificationEventTypes.All.Contains(Code);
}

/// <summary>The Event Type picker of the Event-Based screen.</summary>
public static class NotificationEventCategories
{
    public const string Location = "Location";
    public const string DueDate = "Due Date";
    public const string StatusChange = "Status Change";
    public const string Threshold = "Threshold";
    public const string Security = "Security";
    public const string TimeExceeded = "Time Exceeded";

    public static readonly string[] All = [Location, DueDate, StatusChange, Threshold, Security, TimeExceeded];
}

public sealed record NotificationConditionField(string Key, string Label);

/// <summary>
/// What the screens' pickers list: modules, the events each publishes (code and screen label), condition fields and
/// template categories. Any other event type a module publishes may be used too; these are the known ones.
/// </summary>
public static class NotificationCatalog
{
    public static readonly string[] Modules =
    [
        "Maintenance", "Inspection", "Inventory", "IoT & Tracking", "Environment", "Access Control", "Visitor Mgmt", "Operations", "Workflow",
        "Asset", "SLA", "Movement & Custody", "Compliance", "Integration"
    ];

    public static readonly NotificationCatalogEvent[] Events =
    [
        new("Maintenance", "maintenance.work-order-created", "Work Order – Created"),
        new("Maintenance", "maintenance.work-order-assigned", "Work Order – Assigned"),
        new("Maintenance", "maintenance.work-order-completed", "Work Order – Completed"),
        new("Maintenance", "maintenance.work-order-overdue", "WO Due / Overdue", NotificationEventCategories.DueDate),
        new("Maintenance", "maintenance.work-order-approval-pending", "WO Approval Pending"),
        new("Maintenance", "maintenance.calibration-due", "Calibration – Due (T-7 Days)", NotificationEventCategories.DueDate),
        new("Maintenance", "maintenance.pm-due", "PM – Due (T-3 Days)", NotificationEventCategories.DueDate),
        new("Maintenance", "maintenance.meter-reading-overdue", "Meter – Reading Overdue", NotificationEventCategories.DueDate),
        new("Inspection", "inspection.due", "Inspection – Due (T-3 Days)", NotificationEventCategories.DueDate),
        new("Inspection", "inspection.failed", "Inspection Result = Fail"),
        new("Inspection", "inspection.overdue", "Inspection Overdue", NotificationEventCategories.DueDate),
        new("Inventory", "inventory.stock-below-reorder", "Stock Below Reorder", NotificationEventCategories.Threshold),
        new("Inventory", "inventory.stock-below-minimum", "Stock Below Minimum", NotificationEventCategories.Threshold),
        new("Inventory", "inventory.goods-received", "Goods Received"),
        new("IoT & Tracking", "iot.geofence-exit", "Geofence Exit", NotificationEventCategories.Location),
        new("IoT & Tracking", "iot.geofence-entry", "Geofence Entry", NotificationEventCategories.Location),
        new("IoT & Tracking", "iot.engine-idle", "Engine Idle", NotificationEventCategories.Threshold),
        new("IoT & Tracking", "iot.critical-alert", "Critical Alert Raised", NotificationEventCategories.Threshold),
        new("IoT & Tracking", NotificationEventTypes.IotEventRaised, "IoT Event Raised", NotificationEventCategories.Threshold),
        new("IoT & Tracking", NotificationEventTypes.IotDeviceOffline, "Device Offline"),
        new("Environment", "environment.sensor-threshold-breach", "Sensor Threshold Breach", NotificationEventCategories.Threshold),
        new("Environment", "environment.alarm-raised", "Alarm Raised", NotificationEventCategories.Security),
        new("Access Control", "access-control.access-denied", "Access Denied", NotificationEventCategories.Security),
        new("Access Control", "access-control.door-held-open", "Door Held Open", NotificationEventCategories.Security),
        new("Visitor Mgmt", "visitor.visit-time-exceeded", "Visit Time Exceeded", NotificationEventCategories.TimeExceeded),
        new("Visitor Mgmt", "visitor.checked-in", "Visitor Checked In"),
        new("Operations", "operations.usage-threshold", "Usage Threshold", NotificationEventCategories.Threshold),
        new("Operations", "operations.downtime-started", "Downtime Started"),
        new("Asset", "asset.contract-expiring", "Contract – Expiry (T-30 Days)", NotificationEventCategories.DueDate),
        new("Asset", "asset.permit-expiring", "Permit – Expiring (T-1 Day)", NotificationEventCategories.DueDate),
        new("Workflow", NotificationEventTypes.WorkflowTaskAssigned, "Approval Request"),
        new("Workflow", NotificationEventTypes.WorkflowTaskEscalated, "Approval Escalated"),
        new("Workflow", NotificationEventTypes.WorkflowSlaBreached, "Workflow SLA Breached", NotificationEventCategories.TimeExceeded),
        new("Workflow", NotificationEventTypes.WorkflowFinished, "Workflow Finished"),
        new("Workflow", NotificationEventTypes.WorkflowNotice, "Workflow Notice"),
        new("SLA", NotificationEventTypes.SlaAtRisk, "SLA – At Risk", NotificationEventCategories.TimeExceeded),
        new("SLA", NotificationEventTypes.SlaBreached, "SLA – Breach", NotificationEventCategories.TimeExceeded),
        new("Movement & Custody", NotificationEventTypes.CheckOutOverdue, "Check-out Overdue", NotificationEventCategories.TimeExceeded),
        new("Movement & Custody", NotificationEventTypes.ExceptionRaised, "Movement Exception Raised"),
        new("Movement & Custody", NotificationEventTypes.OwnershipChangeDecided, "Ownership Change Decided"),
        new("Issue & Exception", NotificationEventTypes.IssueAssigned, "Issue Assigned"),
        new("Issue & Exception", NotificationEventTypes.IssueSlaAtRisk, "Issue – SLA At Risk", NotificationEventCategories.TimeExceeded),
        new("Issue & Exception", NotificationEventTypes.IssueSlaBreached, "Issue – SLA Breached", NotificationEventCategories.TimeExceeded),
        new("Compliance", NotificationEventTypes.ChecklistFailed, "Checklist Failed"),
        new("Integration", NotificationEventTypes.IntegrationErpPostingFailed, "ERP Posting Failed"),
        new("Integration", NotificationEventTypes.IntegrationSyncFailed, "Data Sync Failed"),
        new("Integration", NotificationEventTypes.IntegrationSystemDown, "Integration System Down")
    ];

    public static readonly NotificationConditionField[] ConditionFields =
    [
        new("assetType", "Asset Type"), new("zone", "Zone"), new("severity", "Severity"), new("result", "Result"), new("temperature", "Temperature"),
        new("usage", "Usage"), new("count", "Count"), new("elapsed", "Elapsed"), new("dueDate", "WO Due Date"), new("currentQty", "Current Qty"),
        new("reorderLevel", "Reorder Level"), new("alarmType", "Alarm Type"), new("idleTime", "Idle Time"), new("accessResult", "Access Result"),
        new("checkOut", "Check-out"), new("sourceModule", "Source Module"), new("reference", "Reference"), new("assetId", "Asset"), new("priority", "Priority"), new("site", "Site")
    ];

    public static readonly string[] TemplateCategories =
        ["Maintenance", "Inspection", "Workflow", "Operations", "Inventory", "IoT & Tracking", "Environment", "Access Control", "Visitor Mgmt", "Compliance", "Asset", "General"];

    public static NotificationCatalogEvent? Event(string? code) => Events.FirstOrDefault(e => e.Code.Equals(code, StringComparison.OrdinalIgnoreCase));

    /// <summary>The screen label of an event type (the code itself when it isn't in the catalogue).</summary>
    public static string EventLabel(string? code) =>
        code is null ? "" : Events.FirstOrDefault(e => e.Code.Equals(code, StringComparison.OrdinalIgnoreCase))?.Label ?? code;

    /// <summary>An event type by code or screen label ("Geofence Exit" → iot.geofence-exit); other values are kept as typed.</summary>
    public static string EventCode(string value)
    {
        var text = value.Trim();
        return Events.FirstOrDefault(e => e.Code.Equals(text, StringComparison.OrdinalIgnoreCase) || e.Label.Equals(text, StringComparison.OrdinalIgnoreCase))?.Code ?? text;
    }

    /// <summary>A condition field by key or label ("Asset Type" → assetType); other values are kept as typed.</summary>
    public static string FieldKey(string value)
    {
        var text = value.Trim();
        return ConditionFields.FirstOrDefault(f => f.Key.Equals(text, StringComparison.OrdinalIgnoreCase) || f.Label.Equals(text, StringComparison.OrdinalIgnoreCase))?.Key ?? text;
    }

    public static string FieldLabel(string key)
    {
        var field = key.StartsWith("data.", StringComparison.OrdinalIgnoreCase) ? key[5..] : key;
        return ConditionFields.FirstOrDefault(f => f.Key.Equals(field, StringComparison.OrdinalIgnoreCase))?.Label ?? field;
    }

    public static string ChannelLabel(string channel) => channel switch
    {
        NotificationChannelNames.InApp => "In-App",
        NotificationChannelNames.Sms => "SMS",
        _ => channel
    };

    /// <summary>A channel by name or screen label ("In-App", "SMS").</summary>
    public static string? Channel(string? value) =>
        NotificationChannelNames.Canonical(value) ?? (value?.Trim().Replace("-", "").Replace(" ", "") is { } compact ? NotificationChannelNames.Canonical(compact) : null);
}

/// <summary>
/// The recipient groups the screens offer. People relative to the event (Requestor, Assignee, Supervisor) are read from
/// the event's data fields; teams are roles (Administration › Roles) of the same name.
/// </summary>
public static class NotificationRecipientGroups
{
    public const string Requestor = "Requestor";
    public const string Assignee = "Assignee";
    public const string Supervisor = "Supervisor";

    private static readonly Dictionary<string, string[]> DataFields = new(StringComparer.OrdinalIgnoreCase)
    {
        [Requestor] = ["requestor", "requester", "requestedBy", "raisedBy", "createdBy"],
        [Assignee] = ["assignee", "assignedTo"],
        [Supervisor] = ["supervisor"]
    };

    public static readonly string[] Teams = ["Head of Maintenance", "Asset Operations Team", "Inventory Team", "Inspection Team", "Operations Leadership"];

    public static readonly string[] All = [Requestor, Assignee, Supervisor, .. Teams];

    public static string? Canonical(string? value) => All.FirstOrDefault(g => g.Equals(value?.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>The users the groups name in this event's values, and the team roles.</summary>
    public static (List<string> Users, List<string> Roles) Expand(IEnumerable<string> groups, IReadOnlyDictionary<string, string> values)
    {
        var users = new List<string>();
        var roles = new List<string>();
        foreach (var group in groups)
        {
            if (DataFields.TryGetValue(group, out var fields))
            {
                // The first field the event fills is the person (e.g. assignee, else assignedTo).
                var held = fields.Select(f => values.TryGetValue(f, out var v) && !string.IsNullOrWhiteSpace(v) ? v : null).FirstOrDefault(v => v is not null);
                if (held is not null) users.AddRange(held.Split([',', ';'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
            }
            else if (Canonical(group) is { } team)
            {
                roles.Add(team);
            }
        }

        return (users.Distinct(StringComparer.OrdinalIgnoreCase).ToList(), roles.Distinct(StringComparer.OrdinalIgnoreCase).ToList());
    }

    /// <summary>The data fields the groups read (for the rule test and descriptions).</summary>
    public static IEnumerable<string> FieldsOf(string group) => DataFields.TryGetValue(group, out var fields) ? fields : [];
}

public sealed record ClassifiedRecipients(List<string> Groups, List<string> Users, List<string> Roles, List<string> Addresses);

/// <summary>
/// Sorts recipients typed on a screen ("Escalate to…", an event rule's channel): a recipient group, an email address or
/// phone number, an active user (user id, user name, sign-in id or email), and otherwise a role.
/// </summary>
public static class NotificationRecipientParser
{
    public static async Task<ClassifiedRecipients> ClassifyAsync(IEnumerable<string>? names, PlatformUsers users, CancellationToken cancellationToken)
    {
        var result = new ClassifiedRecipients([], [], [], []);
        foreach (var name in (names ?? []).Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim()).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (NotificationRecipientGroups.Canonical(name) is { } group) result.Groups.Add(group);
            else if (NotificationDirectory.IsEmail(name) || NotificationDirectory.IsPhone(name)) result.Addresses.Add(name);
            else if (await users.FindAsync(name, cancellationToken) is { } user) result.Users.Add(user.UserName ?? user.UserId ?? user.Key);
            else result.Roles.Add(name);
        }

        return result;
    }

    /// <summary>Recipient lists typed as one string: "Supervisor, ops@corp.example; Head of Maintenance".</summary>
    public static List<string> Split(IEnumerable<string>? values) =>
        (values ?? []).SelectMany(v => (v ?? "").Split([',', ';', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
}

public sealed record NotificationRetryPreset(string Value, string Label, int[] DelaysMinutes);

/// <summary>The Retry Policy picker: presets, and the label of any policy ("3 retries (5 min, 15 min, 30 min)").</summary>
public static class NotificationRetryPresets
{
    public static readonly NotificationRetryPreset[] All =
    [
        new("none", "No retry", []),
        new("3-5-15-30", "3 retries (5 min, 15 min, 30 min)", [5, 15, 30]),
        new("3-1-5-15", "3 retries (1 min, 5 min, 15 min)", [1, 5, 15]),
        new("1-10", "1 retry (10 min)", [10]),
        new("5-5-15-30-60-120", "5 retries (5 min, 15 min, 30 min, 1 hr, 2 hrs)", [5, 15, 30, 60, 120])
    ];

    public static NotificationRetryPreset Default => All[1];

    /// <summary>A preset by value or label; null when unknown.</summary>
    public static NotificationRetryPreset? Find(string? value) =>
        All.FirstOrDefault(p => p.Value.Equals(value?.Trim(), StringComparison.OrdinalIgnoreCase) || p.Label.Equals(value?.Trim(), StringComparison.OrdinalIgnoreCase));

    public static string Label(NotificationRetryPolicy? policy) =>
        policy is null ? "Default (outbox retries)"
        : policy.DelaysMinutes.Count == 0 ? "No retry"
        : $"{policy.DelaysMinutes.Count} {(policy.DelaysMinutes.Count == 1 ? "retry" : "retries")} ({string.Join(", ", policy.DelaysMinutes.Select(NotificationWindows.Label))})";
}

public static class NotificationExecutionLabels
{
    public static readonly object[] Options = [.. NotificationExecutionModes.All.Select(m => new { Value = m, Label = Label(m) })];

    public static string Label(string? mode) => mode switch
    {
        NotificationExecutionModes.Realtime or null => "Real-time (immediate)",
        NotificationExecutionModes.Batched => $"Batched (every {NotificationChannelRules.BatchMinutes} min)",
        NotificationExecutionModes.Daily => $"Daily digest ({NotificationChannelRules.DigestTime:HH\\:mm})",
        _ => mode
    };

    /// <summary>A mode by value or label ("Real-time (immediate)"); null when unknown.</summary>
    public static string? Canonical(string? value)
    {
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text)) return null;
        return NotificationExecutionModes.All.FirstOrDefault(m => m.Equals(text, StringComparison.OrdinalIgnoreCase) || Label(m).Equals(text, StringComparison.OrdinalIgnoreCase))
               ?? (text.StartsWith("real", StringComparison.OrdinalIgnoreCase) || text.Equals("immediate", StringComparison.OrdinalIgnoreCase)
                   ? NotificationExecutionModes.Realtime : null);
    }
}

/// <summary>Time windows typed on the screens: "5 min", "10 mins", "1 hr", "2 hours", "1 day", "30" (minutes).</summary>
public static partial class NotificationWindows
{
    [GeneratedRegex(@"^\s*(\d+(?:\.\d+)?)\s*(m|min|mins|minute|minutes|h|hr|hrs|hour|hours|d|day|days)?(?:\s+sustained)?\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex Window();

    /// <summary>Minutes in the window; null when it can't be read.</summary>
    public static int? Minutes(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || Window().Match(text) is not { Success: true } match) return null;
        var amount = double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
        var unit = match.Groups[2].Value.ToLowerInvariant();
        var minutes = unit.StartsWith('h') ? amount * 60 : unit.StartsWith('d') ? amount * 1440 : amount;
        return (int)Math.Round(minutes);
    }

    public static string Label(int minutes) =>
        minutes % 1440 == 0 && minutes > 0 ? $"{minutes / 1440} {(minutes == 1440 ? "day" : "days")}"
        : minutes % 60 == 0 && minutes > 0 ? $"{minutes / 60} {(minutes == 60 ? "hr" : "hrs")}"
        : $"{minutes} min";
}

/// <summary>"Asset Type = Vehicle AND Zone = Yard", "Temperature > 30 °C (5 min)".</summary>
public static class NotificationConditionText
{
    public static string Summary(IEnumerable<NotificationRuleCondition> conditions) =>
        string.Join(" AND ", conditions.Select(c =>
        {
            var symbol = NotificationConditionOperators.Symbols.GetValueOrDefault(c.Operator, c.Operator);
            var text = c.Operator is NotificationConditionOperators.Exists or NotificationConditionOperators.NotExists
                ? $"{NotificationCatalog.FieldLabel(c.Field)} {symbol}"
                : $"{NotificationCatalog.FieldLabel(c.Field)} {symbol} {Value(c.Value)}";
            return string.IsNullOrWhiteSpace(c.Window) ? text : $"{text} ({c.Window.Trim()})";
        }));

    private static string Value(string? value) =>
        value is not null && value.StartsWith("{{") && value.EndsWith("}}") ? NotificationCatalog.FieldLabel(value[2..^2].Trim()) : value ?? "";
}
