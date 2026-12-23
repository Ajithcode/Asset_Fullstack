using System.Globalization;
using A360.Domain.Notifications;
using A360.Repository.Transactions;
using A360.SharedPlatform.Api.Common;
using MongoDB.Driver;

namespace A360.SharedPlatform.Api.NotificationEngine.EventBased;

/// <summary>Sends schedule-based notifications when their time comes: each run once, however many workers look.</summary>
public sealed class NotificationScheduleService(
    IMongoClient client,
    NotificationScheduleRepository schedules,
    NotificationTemplateRepository templates,
    NotificationSender sender,
    NotificationChannelRules channelRules,
    PlatformUsers users,
    TimeProvider? clock = null)
{
    public const string EventType = "notification-engine.schedule";

    /// <summary>The first run after <paramref name="after"/>, in UTC.</summary>
    public static DateTime NextRun(NotificationSchedule schedule, TimeZoneInfo zone, DateTime after)
    {
        var time = TimeOnly.ParseExact(schedule.Time, "HH:mm", CultureInfo.InvariantCulture);
        var date = DateOnly.FromDateTime(NotificationChannelRules.Local(after, zone));
        for (var i = 0; i < 62; i++, date = date.AddDays(1))
        {
            var fits = schedule.Frequency switch
            {
                NotificationScheduleFrequencies.Weekly => date.DayOfWeek.ToString() == schedule.DayOfWeek,
                NotificationScheduleFrequencies.Monthly => date.Day == schedule.DayOfMonth,
                _ => true
            };
            if (fits && NotificationChannelRules.ToUtc(date.ToDateTime(time), zone) is var at && at > after) return at;
        }

        throw new InvalidOperationException($"Schedule {schedule.Number} has no next run.");
    }

    /// <summary>Runs what is due; a run missed while the service was down goes out once, late. Returns how many ran.</summary>
    public async Task<int> RunDueAsync(CancellationToken cancellationToken)
    {
        var ran = 0;
        foreach (var schedule in await schedules.DueAsync((clock ?? TimeProvider.System).GetUtcNow().UtcDateTime, 200, cancellationToken))
        {
            if (await RunAsync(schedule, cancellationToken)) ran++;
        }

        return ran;
    }

    private async Task<bool> RunAsync(NotificationSchedule schedule, CancellationToken cancellationToken)
    {
        var now = (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;
        var dueAt = schedule.NextRunAt!.Value;
        var zone = await channelRules.ZoneAsync(schedule.ClientId, cancellationToken);
        var next = NextRun(schedule, zone, now);
        var to = await NotificationRecipientParser.ClassifyAsync(schedule.Recipients, users, cancellationToken);
        var (_, teams) = NotificationRecipientGroups.Expand(to.Groups, new Dictionary<string, string>());
        var result = await MongoTransactions.RunAsync(client, async token =>
        {
            if (!await schedules.TakeRunAsync(schedule, dueAt, next, now, token)) return null;
            var template = schedule.TemplateCode is null ? null : await templates.GetByCodeAsync(schedule.TemplateCode, schedule.ClientId, token);
            if (template is not null && !NotificationTemplateStatus.Usable(template.Status)) template = null;
            return await sender.SendAsync(new NotificationSendRequest(
                $"nsc:{schedule.Id}:{dueAt:yyyyMMddHHmm}", NotificationDeliveryOrigins.Schedule, schedule.Channels, template, Values(schedule, NotificationChannelRules.Local(dueAt, zone)),
                to.Users, [.. to.Roles, .. teams], to.Addresses, EventType, schedule.Module, NotificationSeverities.Info, schedule.Number, null, null, null, schedule.ClientId,
                schedule.TenantId, schedule.Id, schedule.Name), token);
        }, cancellationToken);
        if (result is null) return false;

        var sent = result.InAppRecipients + result.Emails + result.Sms;
        await schedules.NoteResultAsync(schedule.Id, sent == 0 ? "Nobody could be told"
            : $"{sent} notification(s)" + (result.Skipped > 0 ? $", {result.Skipped} skipped" : ""), cancellationToken);
        return true;
    }

    private static Dictionary<string, string> Values(NotificationSchedule schedule, DateTime local) => new(StringComparer.OrdinalIgnoreCase)
    {
        ["title"] = schedule.Name, ["message"] = schedule.Message ?? $"{schedule.Frequency} reminder · {schedule.Module}", ["severity"] = NotificationSeverities.Info,
        ["sourceModule"] = schedule.Module, ["reference"] = schedule.Number, ["date"] = local.ToString("dd MMM yyyy", CultureInfo.InvariantCulture),
        ["time"] = schedule.Time, ["frequency"] = schedule.Frequency
    };
}
