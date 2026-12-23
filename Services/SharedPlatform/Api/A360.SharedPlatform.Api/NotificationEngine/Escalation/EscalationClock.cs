namespace A360.SharedPlatform.Api.NotificationEngine.Escalation;

/// <summary>
/// How a policy's wait times pass (Escalation Settings): around the clock, in the business hours of the client's default
/// working calendar, or around the clock on its working days. Without such a calendar every hour counts.
/// </summary>
public sealed class EscalationClock(WorkCalendarRepository calendars, CalendarService calendarService)
{
    /// <summary>Turns "minutes after an instant" into the instant it is due.</summary>
    public async Task<Func<DateTime, int, DateTime>> ForAsync(EscalationSettings? settings, string? clientId, CancellationToken cancellationToken)
    {
        static DateTime Elapsed(DateTime start, int minutes) => start.AddMinutes(minutes);
        var business = settings?.WorkHours == EscalationWorkHours.Business;
        if (settings is null || (!business && !settings.SkipWeekends)) return Elapsed;
        if (await calendars.GetDefaultAsync(clientId, cancellationToken) is not { } calendar) return Elapsed;
        var schedule = await calendarService.ScheduleForAsync(calendar, clientId, cancellationToken);
        if (!schedule.HasWorkingTime) return Elapsed;
        return (start, minutes) =>
        {
            try
            {
                return business ? schedule.AddWorkingMinutes(start, minutes) : AddOnWorkingDays(schedule, start, minutes);
            }
            catch (PlatformException)
            {
                return Elapsed(start, minutes);  // the calendar has next to no working time: better told too soon than never
            }
        };
    }

    /// <summary>Counts all 24 hours of working days and none of the days off.</summary>
    public static DateTime AddOnWorkingDays(CalendarSchedule schedule, DateTime startUtc, int minutes)
    {
        if (minutes <= 0) return startUtc;
        var left = TimeSpan.FromMinutes(minutes);
        var at = startUtc;
        var date = schedule.LocalDate(startUtc);
        for (var i = 0; i <= CalendarSchedule.MaxDays; i++, date = date.AddDays(1))
        {
            var end = NotificationChannelRules.ToUtc(date.AddDays(1).ToDateTime(TimeOnly.MinValue), schedule.Zone);
            if (schedule.Day(date).IsWorkingDay)
            {
                if (end - at >= left) return at + left;
                left -= end - at;
            }

            at = end;
        }

        throw PlatformException.Conflict($"Calendar {schedule.Code} has too few working days.");
    }
}
