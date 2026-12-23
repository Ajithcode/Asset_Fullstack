namespace A360.SharedPlatform.Api.NotificationEngine.EmailSms;

/// <summary>
/// What the Channels & Settings tab and a rule's Execution mean in time: batches, the daily digest and quiet hours, in the
/// time zone of the client's default working calendar (UTC without one).
/// </summary>
public sealed class NotificationChannelRules(NotificationChannelSetupRepository setups, WorkCalendarRepository calendars)
{
    public const int BatchMinutes = 15;
    public static readonly TimeOnly DigestTime = new(8, 0);

    public Task<NotificationChannelSetup> InForceAsync(string? clientId, CancellationToken cancellationToken) => setups.InForceAsync(clientId, cancellationToken);

    public async Task<TimeZoneInfo> ZoneAsync(string? clientId, CancellationToken cancellationToken) =>
        CalendarText.Zone((await calendars.GetDefaultAsync(clientId, cancellationToken))?.TimeZone ?? "UTC");

    public static bool Enabled(NotificationChannelSetup setup, string channel) => channel switch
    {
        NotificationChannelNames.Email => setup.EmailEnabled,
        NotificationChannelNames.Sms => setup.SmsEnabled,
        _ => setup.InAppEnabled
    };

    public static string DisabledText(string channel) => $"{NotificationCatalog.ChannelLabel(channel)} is switched off in Channels & Settings.";

    /// <summary>Until when a message waits, and why; null: it goes now.</summary>
    public static (DateTime? Until, string? Reason) Hold(
        string? execution, string channel, string origin, string severity, NotificationChannelSetup setup, TimeZoneInfo zone, DateTime now)
    {
        if (origin == NotificationDeliveryOrigins.Test) return (null, null);
        (DateTime? Until, string? Reason) hold = execution switch
        {
            NotificationExecutionModes.Batched => (NextBatch(now), $"Waiting for the next batch (every {BatchMinutes} min)"),
            NotificationExecutionModes.Daily => (NextDigest(now, zone), $"Waiting for the daily digest ({DigestTime:HH\\:mm})"),
            _ => (null, null)
        };
        var urgent = origin == NotificationDeliveryOrigins.Escalation || severity == A360.Domain.Notifications.NotificationSeverities.Critical;
        return channel == NotificationChannelNames.InApp && !urgent && QuietUntil(hold.Until ?? now, setup, zone) is { } quiet
            ? (quiet, $"Quiet hours until {setup.QuietEnd}")
            : hold;
    }

    /// <summary>The next quarter of an hour.</summary>
    public static DateTime NextBatch(DateTime now)
    {
        var step = TimeSpan.FromMinutes(BatchMinutes).Ticks;
        return new DateTime((now.Ticks / step + 1) * step, DateTimeKind.Utc);
    }

    public static DateTime NextDigest(DateTime now, TimeZoneInfo zone) => NextAt(DigestTime, now, zone);

    /// <summary>The next time the local clock shows <paramref name="time"/>.</summary>
    public static DateTime NextAt(TimeOnly time, DateTime now, TimeZoneInfo zone)
    {
        var today = DateOnly.FromDateTime(Local(now, zone));
        var at = ToUtc(today.ToDateTime(time), zone);
        return at > now ? at : ToUtc(today.AddDays(1).ToDateTime(time), zone);
    }

    /// <summary>The end of the quiet hours <paramref name="at"/> falls in; null outside them.</summary>
    public static DateTime? QuietUntil(DateTime at, NotificationChannelSetup setup, TimeZoneInfo zone)
    {
        if (!TimeOnly.TryParseExact(setup.QuietStart, "HH:mm", out var start) || !TimeOnly.TryParseExact(setup.QuietEnd, "HH:mm", out var end) || start == end) return null;
        var time = TimeOnly.FromDateTime(Local(at, zone));
        var quiet = start < end ? time >= start && time < end : time >= start || time < end;
        return quiet ? NextAt(end, at, zone) : null;
    }

    public static DateTime Local(DateTime utc, TimeZoneInfo zone) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone);

    /// <summary>A local time in UTC; one that a clock change skips moves an hour on.</summary>
    public static DateTime ToUtc(DateTime local, TimeZoneInfo zone)
    {
        local = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        return TimeZoneInfo.ConvertTimeToUtc(zone.IsInvalidTime(local) ? local.AddHours(1) : local, zone);
    }
}
