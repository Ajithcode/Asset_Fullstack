namespace A360.SharedPlatform.Api.CalendarEngine.Shared;

/// <summary>
/// Working-time arithmetic for modules and other engines (e.g. SLA due times in business hours): loads a working
/// calendar by code, or the client's default, with its active holiday calendars.
/// </summary>
public sealed class CalendarService(WorkCalendarRepository calendars, HolidayListRepository holidays)
{
    /// <summary>The schedule of the calendar named by <paramref name="code"/>, or the default one; throws 404 / 409 when there is none to use.</summary>
    public async Task<CalendarSchedule> ScheduleAsync(string? code, string? clientId, CancellationToken cancellationToken)
    {
        var calendar = string.IsNullOrWhiteSpace(code)
            ? await calendars.GetDefaultAsync(clientId, cancellationToken) ?? throw PlatformException.NotFound("There is no default working calendar; name one.")
            : await calendars.GetByCodeAsync(code.Trim(), clientId, cancellationToken) ?? throw PlatformException.NotFound($"There is no working calendar {code.Trim()}.");
        if (calendar.Status == WorkCalendarStatus.Inactive)
        {
            throw PlatformException.Conflict($"Working calendar {calendar.Code} is inactive.");
        }

        return await ScheduleForAsync(calendar, clientId, cancellationToken);
    }

    public async Task<CalendarSchedule> ScheduleForAsync(WorkCalendar calendar, string? clientId, CancellationToken cancellationToken) =>
        new(calendar, await holidays.GetByCodesAsync(calendar.HolidayCalendarCodes, clientId ?? calendar.ClientId, cancellationToken));

    /// <summary>The calendar's schedule even when it is inactive (for work already counting in it); null when it doesn't exist.</summary>
    public async Task<CalendarSchedule?> FindScheduleAsync(string code, string? clientId, CancellationToken cancellationToken) =>
        await calendars.GetByCodeAsync(code.Trim(), clientId, cancellationToken) is { } calendar ? await ScheduleForAsync(calendar, clientId, cancellationToken) : null;

    public async Task<DateTime> AddWorkingMinutesAsync(string? code, string? clientId, DateTime startUtc, double minutes, CancellationToken cancellationToken) =>
        (await ScheduleAsync(code, clientId, cancellationToken)).AddWorkingMinutes(startUtc, minutes);

    public async Task<double> WorkingMinutesBetweenAsync(string? code, string? clientId, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken) =>
        (await ScheduleAsync(code, clientId, cancellationToken)).WorkingMinutesBetween(fromUtc, toUtc);
}
