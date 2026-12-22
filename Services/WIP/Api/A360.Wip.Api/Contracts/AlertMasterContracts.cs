using A360.Wip.Domain.Entities;

namespace A360.Wip.Api.Contracts;

// ------------------------------------------------------------------ alerts

/// <summary>
/// Raise Alert / Edit. On create Title is required; Category defaults to Others and Severity to Medium. On edit a
/// field left null keeps its value and "" clears it. Related To: RelatedType plus RelatedId and / or RelatedTo (for a
/// Job Order the id or number is enough: the number, name and location are filled in).
/// </summary>
public sealed record SaveAlertRequest(
    string? Title = null,
    string? Description = null,
    string? Category = null,
    string? Severity = null,
    string? RelatedType = null,
    string? RelatedId = null,
    string? RelatedTo = null,
    string? Location = null,
    DateTime? RaisedAt = null,
    string? AssignedTo = null,
    List<string>? Channels = null,
    string? AssetId = null,
    string? AssetName = null,
    string? UserName = null)
{
    public Dictionary<string, string[]> Validate(bool isCreate)
    {
        var errors = new Dictionary<string, string[]>();

        if ((isCreate || Title is not null) && AlertText.Clean(Title) is null)
        {
            errors["Title"] = ["Title is required."];
        }

        if (AlertText.Clean(Category) is { } category && AlertDefaults.CategoryOf(category) is null)
        {
            errors["Category"] = [$"Category must be one of: {string.Join(", ", AlertDefaults.Categories)}."];
        }

        if (AlertText.Clean(Severity) is { } severity && AlertDefaults.SeverityOf(severity) is null)
        {
            errors["Severity"] = [$"Severity must be one of: {string.Join(", ", AlertDefaults.Severities)}."];
        }

        if (Channels?.FirstOrDefault(c => AlertDefaults.ChannelOf(c) is null) is { } channel)
        {
            errors["Channels"] = [$"Unknown channel '{channel}'. Use: {string.Join(", ", AlertDefaults.Channels)}."];
        }

        if (RaisedAt is { } at && at > DateTime.UtcNow.AddMinutes(5))
        {
            errors["RaisedAt"] = ["Time cannot be in the future."];
        }

        return errors;
    }

    public void ApplyTo(AlertMaster alert)
    {
        if (AlertText.Clean(Title) is { } title)
        {
            alert.Title = title;
        }

        if (Description is not null) alert.Description = AlertText.Clean(Description);
        if (AlertDefaults.CategoryOf(Category) is { } category) alert.Category = category;
        if (AlertDefaults.SeverityOf(Severity) is { } severity) alert.Severity = severity;
        if (RelatedType is not null) alert.RelatedType = AlertText.Clean(RelatedType);
        if (RelatedId is not null) alert.RelatedId = AlertText.Clean(RelatedId);
        if (RelatedTo is not null) alert.RelatedTo = AlertText.Clean(RelatedTo);
        if (Location is not null) alert.Location = AlertText.Clean(Location);
        if (RaisedAt is { } at) alert.RaisedAt = at.ToUniversalTime();
        if (AssignedTo is not null) alert.AssignedTo = AlertText.Clean(AssignedTo);
        if (Channels is not null) alert.Channels = AlertText.ChannelsOf(Channels);
        if (AssetId is not null) alert.AssetId = AlertText.Clean(AssetId);
        if (AssetName is not null) alert.AssetName = AlertText.Clean(AssetName);

        if (alert.RelatedTo is null && alert.AssetName is not null && (alert.RelatedType is null || alert.RelatedType == "Asset"))
        {
            alert.RelatedType ??= "Asset";
            alert.RelatedId ??= alert.AssetId;
            alert.RelatedTo = alert.AssetName;
        }
    }
}

/// <summary>Acknowledge / Start / Reopen, with an optional note.</summary>
public sealed record AlertActionRequest(string? Note = null, string? UserName = null);

public sealed record ResolveAlertRequest(string? Resolution = null, string? UserName = null);

/// <summary>Bulk acknowledge / resolve / delete of the selected alerts.</summary>
public sealed record BulkAlertRequest(List<string>? Ids, string? Note = null, string? UserName = null);

public sealed record AlertResponse(
    string Id,
    string AlertId,
    string Title,
    string? Description,
    string Category,
    string Severity,
    int SeverityRank,
    string? RelatedType,
    string? RelatedId,
    string? RelatedTo,
    string? Location,
    DateTime? Time,
    string Status,
    string? Source,
    string? RuleId,
    string? RuleName,
    IReadOnlyList<string> Channels,
    string? AssignedTo,
    DateTime? AcknowledgedAt,
    string? AcknowledgedBy,
    DateTime? StartedAt,
    DateTime? ResolvedAt,
    string? ResolvedBy,
    string? Resolution,
    double? MinutesToAcknowledge,
    double? MinutesToResolve,
    IReadOnlyList<string> AllowedActions,
    IReadOnlyList<AlertEvent> History,
    string? AssetId,
    string? AssetName,
    DateTime? CreatedAt,
    string? CreatedBy,
    DateTime? UpdatedAt,
    string? UpdatedBy)
{
    public static AlertResponse From(AlertMaster a)
    {
        var status = AlertStatuses.Of(a.Status);
        var time = AlertText.TimeOf(a);
        var severity = AlertText.SeverityOf(a);

        return new AlertResponse(
            a.Id,
            a.AlertId,
            a.Title ?? a.AlertType ?? a.TriggerCondition ?? a.AlertId,
            a.Description ?? (a.Title is null ? a.TriggerCondition : null),
            AlertText.CategoryOf(a),
            severity,
            AlertDefaults.Rank(severity),
            a.RelatedType ?? (a.AssetId is not null || a.AssetName is not null ? "Asset" : null),
            a.RelatedId ?? a.AssetId,
            a.RelatedTo ?? a.AssetName,
            a.Location,
            time,
            status,
            a.Source ?? (a.Title is null && a.AlertType is not null ? "Rule" : "Manual"),
            a.RuleId,
            a.RuleName,
            a.Channels.Count > 0 ? a.Channels : AlertText.ChannelsOf(a.NotificationChannel is null ? [] : [a.NotificationChannel]),
            a.AssignedTo ?? a.RecipientRole,
            a.AcknowledgedAt,
            a.AcknowledgedBy,
            a.StartedAt,
            a.ResolvedAt,
            a.ResolvedBy,
            a.Resolution,
            AlertText.Minutes(time, a.AcknowledgedAt),
            AlertText.Minutes(time, a.ResolvedAt),
            AlertLifecycle.AllowedActions(status),
            a.History,
            a.AssetId,
            a.AssetName,
            a.CreatedAt,
            a.CreatedBy,
            a.UpdatedAt,
            a.UpdatedBy);
    }
}

/// <summary>Tab counts: Active (Open, not yet acknowledged), Acknowledged, In Progress, Resolved, All.</summary>
/// <summary>Unresolved = Open + Acknowledged + In Progress.</summary>
public sealed record AlertTabCounts(long Active, long Acknowledged, long InProgress, long Resolved, long All, long Unresolved = 0);

public sealed record AlertPageResponse(IReadOnlyList<AlertResponse> Items, long Total, int Page, int PageSize, AlertTabCounts Tabs);

public sealed record AlertTrendPoint(DateTime Date, string Label, int Critical, int High, int Medium, int Low, int Total);

public sealed record AlertCount(string Name, int Count, double Percent);

/// <summary>
/// Cards: Critical / High / Medium / Low = unresolved alerts of that severity; Resolved (Today); Total Alerts (30 days).
/// Charts: Alerts Trend (last 7 days by severity), Alerts by Category and Alert Status (both over the last 30 days).
/// </summary>
public sealed record AlertSummaryResponse(
    int Critical,
    int High,
    int Medium,
    int Low,
    int ResolvedToday,
    int TotalLast30Days,
    IReadOnlyList<AlertTrendPoint> Trend,
    IReadOnlyList<AlertCount> ByCategory,
    IReadOnlyList<AlertCount> ByStatus,
    double? AverageMinutesToAcknowledge,
    double? AverageMinutesToResolve,
    int Rules,
    int RulesEnabled);

/// <summary>Which buttons an alert offers in its status.</summary>
public static class AlertLifecycle
{
    public const string Acknowledge = "acknowledge";
    public const string Start = "start";
    public const string Resolve = "resolve";
    public const string Reopen = "reopen";
    public const string Edit = "edit";
    public const string Delete = "delete";

    public static IReadOnlyList<string> AllowedActions(string status) => status switch
    {
        AlertStatuses.Open => [Acknowledge, Start, Resolve, Edit, Delete],
        AlertStatuses.Acknowledged => [Start, Resolve, Edit, Delete],
        AlertStatuses.InProgress => [Resolve, Edit, Delete],
        _ => [Reopen, Delete]
    };

    public static bool Allows(string status, string action) => AllowedActions(status).Contains(action);
}

// ------------------------------------------------------------------ rules

/// <summary>
/// Create Alert Rule / Edit: Rule Name* and Condition* are required on create; Category defaults to IoT / Tracking and
/// Severity to High. On edit a field left null keeps its value.
/// </summary>
public sealed record SaveAlertRuleRequest(
    string? RuleName = null,
    string? Condition = null,
    string? Category = null,
    string? Severity = null,
    bool? Enabled = null,
    List<string>? Channels = null,
    List<string>? Recipients = null,
    string? Description = null,
    string? UserName = null)
{
    public Dictionary<string, string[]> Validate(bool isCreate)
    {
        var errors = new Dictionary<string, string[]>();

        if ((isCreate || RuleName is not null) && AlertText.Clean(RuleName) is null)
        {
            errors["RuleName"] = ["Rule Name is required."];
        }

        if ((isCreate || Condition is not null) && AlertText.Clean(Condition) is null)
        {
            errors["Condition"] = ["Condition is required."];
        }

        if (AlertText.Clean(Category) is { } category && AlertDefaults.CategoryOf(category) is null)
        {
            errors["Category"] = [$"Category must be one of: {string.Join(", ", AlertDefaults.Categories)}."];
        }

        if (AlertText.Clean(Severity) is { } severity && AlertDefaults.SeverityOf(severity) is null)
        {
            errors["Severity"] = [$"Severity must be one of: {string.Join(", ", AlertDefaults.Severities)}."];
        }

        if (Channels?.FirstOrDefault(c => AlertDefaults.ChannelOf(c) is null) is { } channel)
        {
            errors["Channels"] = [$"Unknown channel '{channel}'. Use: {string.Join(", ", AlertDefaults.Channels)}."];
        }

        return errors;
    }

    public void ApplyTo(AlertRule rule)
    {
        if (AlertText.Clean(RuleName) is { } name) rule.RuleName = name;
        if (AlertText.Clean(Condition) is { } condition) rule.Condition = condition;
        if (AlertDefaults.CategoryOf(Category) is { } category) rule.Category = category;
        if (AlertDefaults.SeverityOf(Severity) is { } severity) rule.Severity = severity;
        if (Enabled is { } enabled) rule.Enabled = enabled;
        if (Channels is not null) rule.Channels = AlertText.ChannelsOf(Channels);
        if (Recipients is not null) rule.Recipients = Recipients.Select(AlertText.Clean).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (Description is not null) rule.Description = AlertText.Clean(Description);
    }
}

public sealed record SetAlertRuleEnabledRequest(bool Enabled, string? UserName = null);

/// <summary>Fires a rule: raises an alert with the rule's category and severity. Title defaults to the rule name.</summary>
public sealed record TriggerAlertRuleRequest(
    string? Title = null,
    string? Description = null,
    string? RelatedType = null,
    string? RelatedId = null,
    string? RelatedTo = null,
    string? Location = null,
    DateTime? RaisedAt = null,
    string? UserName = null);

public sealed record AlertRuleResponse(
    string Id,
    string RuleId,
    string RuleName,
    string Condition,
    string Category,
    string Severity,
    bool Enabled,
    IReadOnlyList<string> Channels,
    IReadOnlyList<string> Recipients,
    string? Description,
    DateTime? LastTriggeredAt,
    int TriggerCount,
    int OpenAlerts,
    DateTime? CreatedAt,
    string? CreatedBy,
    DateTime? UpdatedAt,
    string? UpdatedBy)
{
    public static AlertRuleResponse From(AlertRule r, int openAlerts = 0) =>
        new(r.Id, r.RuleId, r.RuleName, r.Condition, r.Category, r.Severity, r.Enabled, r.Channels, r.Recipients, r.Description,
            r.LastTriggeredAt, r.TriggerCount, openAlerts, r.CreatedAt, r.CreatedBy, r.UpdatedAt, r.UpdatedBy);
}

// ------------------------------------------------------------------ channels

/// <summary>WebhookUrl: the incoming-webhook URL of Microsoft Teams / Slack (absolute http(s); "" clears it).</summary>
public sealed record AlertChannelRequest(string? Channel, bool Enabled, List<string>? Recipients = null, string? MinSeverity = null, string? WebhookUrl = null);

/// <summary>The status menu: Open, Acknowledged, In Progress or Resolved (any move); Note is recorded (the resolution when resolving).</summary>
public sealed record SetAlertStatusRequest(string? Status, string? Note = null, string? UserName = null);

/// <summary>Notification Channels: the channels sent replace their current settings; channels not sent are kept.</summary>
public sealed record SaveAlertChannelsRequest(List<AlertChannelRequest>? Channels, string? UserName = null);

public sealed record AlertChannelResponse(string Channel, bool Enabled, IReadOnlyList<string> Recipients, string? MinSeverity, string? WebhookUrl = null, bool UsesWebhook = false);

public static class AlertText
{
    public static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    public static List<string> ChannelsOf(IEnumerable<string?> channels) =>
        channels.Select(AlertDefaults.ChannelOf).OfType<string>().Distinct().ToList();

    public static DateTime? TimeOf(AlertMaster a) => a.RaisedAt ?? a.CreatedAt;

    public static string SeverityOf(AlertMaster a) =>
        AlertDefaults.SeverityOf(a.Severity) ?? AlertDefaults.LegacySeverity(a.EscalationLevel);

    public static string CategoryOf(AlertMaster a) =>
        AlertDefaults.CategoryOf(a.Category) ?? AlertDefaults.LegacyCategory(a.AlertType);

    public static double? Minutes(DateTime? from, DateTime? to) =>
        from is { } f && to is { } t && t >= f ? Math.Round((t - f).TotalMinutes, 1) : null;

    /// <summary>The channel settings of a client, with the defaults (In-App, Email, Mobile Push on; SMS, Teams, Slack off) for channels never saved.</summary>
    public static List<AlertChannel> ChannelsWithDefaults(AlertChannelSettings? settings) =>
        AlertDefaults.Channels
            .Select(name => settings?.Channels.FirstOrDefault(c => c.Channel == name)
                ?? new AlertChannel { Channel = name, Enabled = AlertDefaults.EnabledByDefault(name) })
            .ToList();

    /// <summary>The channels an alert of this severity goes out on: the rule's (if any) that are enabled, else every enabled one.</summary>
    public static List<string> SendOn(IEnumerable<AlertChannel> settings, IReadOnlyCollection<string>? ruleChannels, string severity) =>
        settings
            .Where(c => c.Enabled)
            .Where(c => ruleChannels is not { Count: > 0 } || ruleChannels.Contains(c.Channel))
            .Where(c => AlertDefaults.SeverityOf(c.MinSeverity) is not { } min || AlertDefaults.Rank(severity) <= AlertDefaults.Rank(min))
            .Select(c => c.Channel)
            .ToList();
}
