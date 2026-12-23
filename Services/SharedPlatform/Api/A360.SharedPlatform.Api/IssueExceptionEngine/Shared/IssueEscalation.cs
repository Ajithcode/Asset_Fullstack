using A360.Domain.Notifications;
using A360.Repository.Outbox;
using A360.SharedPlatform.Api.NotificationEngine.EventBased;

namespace A360.SharedPlatform.Api.IssueExceptionEngine.Shared;

/// <summary>One line of the escalation matrix, as the screens show it.</summary>
public sealed record IssueEscalationStep(string Level, string When, string Notify);

/// <summary>Something people should hear about a record (outbox payload).</summary>
public sealed record IssueAlert(
    string EventId, string EventType, string Severity, string Title, string Message, string Reference, string? AssetId, Dictionary<string, string> Data,
    List<string> Users, List<string> Roles, string? ClientId, string? TenantId, DateTime At);

/// <summary>
/// Tells people about a record: in-app (Notifications module) to the people and roles of the level, and as an event to the
/// Notification Engine. Queued in the shared outbox under the event's id, so the same news goes out once.
/// </summary>
public sealed class IssueNotifier(IOutbox outbox, IssueExceptionEngineSettings settings)
{
    public const string SourceModule = "Shared Platform Services";

    public static IReadOnlyList<string> Supervisors(IssueExceptionEngineSettings settings) => settings.SupervisorRoles.Count > 0 ? settings.SupervisorRoles : ["Supervisor"];
    public static IReadOnlyList<string> Managers(IssueExceptionEngineSettings settings) => settings.ManagerRoles.Count > 0 ? settings.ManagerRoles : ["Manager"];

    /// <summary>The matrix the engine follows; empty when it doesn't tell anybody.</summary>
    public static IReadOnlyList<IssueEscalationStep> Matrix(IssueExceptionEngineSettings settings)
    {
        if (!settings.NotificationsEnabled) return [];
        var steps = new List<IssueEscalationStep> { new("L1", "When assigned", "The person it is assigned to") };
        if (!settings.EscalationWorkerEnabled) return steps;
        steps.Add(new("L2", $"< {IssueTimes.Duration(TimeSpan.FromMinutes(settings.EscalateMinutesBefore)).Replace(" 0 min", "")} to SLA", $"Role: {string.Join(", ", Supervisors(settings))}"));
        steps.Add(new("L3", "SLA breached", $"Role: {string.Join(", ", Managers(settings))}"));
        return steps;
    }

    /// <summary>Level 1: the person it is assigned to (nobody is told of what they assigned to themselves).</summary>
    public Task AssignedAsync(IssueRecord record, PlatformCaller caller, DateTime now, CancellationToken cancellationToken) =>
        IssueAccess.Is(caller, record.AssignedTo) ? Task.CompletedTask
            : RaiseAsync(record, $"issue:{record.Id}:assigned:{now:yyyyMMddHHmmssfff}", NotificationEventTypes.IssueAssigned, record.Priority,
                $"{record.Number} assigned to you", $"{record.Type}: {record.Title}. {Due(record)}", [record.AssignedTo.Key], [], now, cancellationToken);

    /// <summary>Levels 2 and 3. The assignee hears of it too.</summary>
    public Task EscalatedAsync(IssueRecord record, int level, DateTime now, CancellationToken cancellationToken) =>
        RaiseAsync(record, $"issue:{record.Id}:L{level}:{record.DueAt:yyyyMMddHHmmss}", level == 3 ? NotificationEventTypes.IssueSlaBreached : NotificationEventTypes.IssueSlaAtRisk,
            level == 3 && NotificationSeverities.Rank(record.Priority) < NotificationSeverities.Rank(NotificationSeverities.High) ? NotificationSeverities.High : record.Priority,
            $"{record.Number} {(level == 3 ? "is past its target" : "is close to its target")}", $"{record.Type}: {record.Title}, assigned to {record.AssignedTo}. {Due(record)}",
            [record.AssignedTo.Key], [.. level == 3 ? Managers(settings) : Supervisors(settings)], now, cancellationToken);

    private static string Due(IssueRecord record) => record.DueAt is { } due ? $"Due {due:dd MMM yyyy HH:mm} UTC." : "";

    private async Task RaiseAsync(
        IssueRecord record, string eventId, string type, string severity, string title, string message, List<string> users, List<string> roles, DateTime now,
        CancellationToken cancellationToken)
    {
        if (!settings.NotificationsEnabled) return;
        await outbox.EnqueueAsync(PlatformNotifications.MessageType, $"{eventId}:inapp", new NotificationEvent(
            eventId, type, SourceModule, title, message, severity, record.AssetId, record.Number, settings.RecordLink, users, roles, record.ClientId, now), cancellationToken);
        if (!settings.PublishToNotificationEngine) return;
        await outbox.EnqueueAsync(IssueNotificationEngineHandler.MessageType, $"{eventId}:engine", new IssueAlert(
            eventId, type, severity, title, message, record.Number, record.AssetId,
            new() { ["priority"] = record.Priority, ["type"] = record.Type, ["category"] = record.Category, ["title"] = record.Title, ["site"] = record.Location ?? "", ["assignedTo"] = record.AssignedTo.ToString() },
            users, roles, record.ClientId, record.TenantId, now), cancellationToken);
    }
}

/// <summary>Publishes an Issue &amp; Exception event to the Notification Engine's intake (idempotent on its event id).</summary>
public sealed class IssueNotificationEngineHandler(IServiceScopeFactory scopes, IssueExceptionEngineSettings settings) : IOutboxHandler
{
    public const string MessageType = "issue-exception-engine.notification-event";

    public string Type => MessageType;

    public async Task HandleAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        var a = message.PayloadAs<IssueAlert>();
        using var scope = scopes.CreateScope();
        await scope.ServiceProvider.GetRequiredService<NotificationEventProcessor>().PublishAsync(new PublishNotificationEventCommand(
            a.EventId, a.EventType, IssueNotifier.SourceModule, a.Severity, a.Title, a.Message, a.Reference, a.AssetId, settings.RecordLink, a.Data, a.Users, a.Roles, a.At,
            a.ClientId, a.TenantId), cancellationToken);
    }
}

/// <summary>Moves unresolved records up the escalation matrix as their target comes close and passes.</summary>
public sealed class IssueEscalationService(IssueRecordRepository records, IssueNotifier notifier, IssueExceptionEngineSettings settings)
{
    public const string Actor = "system (escalation)";

    public async Task<int> ScanAsync(DateTime now, CancellationToken cancellationToken)
    {
        var escalated = 0;
        foreach (var record in await records.EscalationsDueAsync(now, now.AddMinutes(settings.EscalateMinutesBefore), 200, cancellationToken))
        {
            var level = record.DueAt <= now ? 3 : 2;
            // Told first: should this stop in between, the next scan tells it again under the same id, which goes out once.
            await notifier.EscalatedAsync(record, level, now, cancellationToken);
            var entry = new IssueHistoryEntry { At = now, By = Actor, Action = $"Escalated to L{level}", Note = level == 3 ? "SLA breached" : "SLA at risk" };
            if (await records.SetEscalationAsync(record.Id, level, record.DueAt, entry, cancellationToken)) escalated++;
        }

        return escalated;
    }
}

public sealed class IssueEscalationWorker(IServiceScopeFactory scopes, IssueExceptionEngineSettings settings, ILogger<IssueEscalationWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!settings.EscalationWorkerEnabled || !settings.NotificationsEnabled) return;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(Math.Max(10, settings.EscalationScanSeconds)));
        try
        {
            do
            {
                try
                {
                    using var scope = scopes.CreateScope();
                    await scope.ServiceProvider.GetRequiredService<IssueEscalationService>().ScanAsync(IssueTimes.Now(), stoppingToken);
                }
                catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
                {
                    logger.LogWarning(exception, "Issue escalation scan failed; retrying next run.");
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException)
        {
            // stopping
        }
    }
}
