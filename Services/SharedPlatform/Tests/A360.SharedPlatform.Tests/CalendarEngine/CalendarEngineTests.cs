using A360.SharedPlatform.Tests.Infrastructure;

namespace A360.SharedPlatform.Tests.CalendarEngine;

internal static class Calendars
{
    public static List<WorkingDay> Week(string start = "09:00", string end = "17:00") =>
        CalendarText.Days.Select(day => new WorkingDay
        {
            Day = day, Shifts = day is "Saturday" or "Sunday" ? [] : [new WorkingShift { Start = start, End = end }]
        }).ToList();

    public static WorkCalendar OfficeHours(string timeZone = "UTC", params CalendarException[] exceptions) => new()
    {
        Code = "CAL-001", Name = "Office", TimeZone = timeZone, Week = Week(), HolidayCalendarCodes = ["HOL-001"], Exceptions = [.. exceptions],
        Status = WorkCalendarStatus.Active
    };

    public static HolidayList Holidays(params Holiday[] holidays) => new()
    {
        Code = "HOL-001", Name = "Public holidays", Status = HolidayListStatus.Active, Holidays = [.. holidays]
    };

    public static Holiday Christmas => new() { Key = "xmas", Name = "Christmas", Date = "2020-12-25", RecursAnnually = true };

    public static DateTime Utc(int month, int day, int hour, int minute = 0, int year = 2026) => new(year, month, day, hour, minute, 0, DateTimeKind.Utc);
}

/// <summary>Working Calendar arithmetic and Holiday Calendar rules, without a database.</summary>
public sealed class CalendarScheduleTests
{
    [Fact]
    public void Adding_working_time_skips_the_evening_and_the_weekend()
    {
        var schedule = new CalendarSchedule(Calendars.OfficeHours(), []);

        // Friday 4 Dec 16:00 + 2 h: 1 h on Friday, 1 h on Monday morning.
        Assert.Equal(Calendars.Utc(12, 7, 10), schedule.AddWorkingMinutes(Calendars.Utc(12, 4, 16), 120));
        Assert.Equal(Calendars.Utc(12, 7, 9, 30), schedule.AddWorkingMinutes(Calendars.Utc(12, 5, 12), 30));   // Saturday start
        Assert.Equal(120, schedule.WorkingMinutesBetween(Calendars.Utc(12, 4, 16), Calendars.Utc(12, 7, 10)));
        Assert.Equal(-120, schedule.WorkingMinutesBetween(Calendars.Utc(12, 7, 10), Calendars.Utc(12, 4, 16)));
        Assert.Equal(5 * 480, schedule.WorkingMinutesBetween(Calendars.Utc(11, 30, 0), Calendars.Utc(12, 7, 0)));   // a full week
    }

    [Fact]
    public void Holidays_close_days_but_optional_ones_and_inactive_lists_do_not()
    {
        var optional = new Holiday { Key = "eve", Name = "Christmas Eve", Date = "2026-12-24", Type = HolidayTypes.Optional };
        var schedule = new CalendarSchedule(Calendars.OfficeHours(), [Calendars.Holidays(Calendars.Christmas, optional)]);

        var christmas = schedule.Day(new DateOnly(2026, 12, 25));
        Assert.Equal((false, "Holiday", "Christmas"), (christmas.IsWorkingDay, christmas.Source, christmas.Reason));
        var eve = schedule.Day(new DateOnly(2026, 12, 24));
        Assert.True(eve.IsWorkingDay);
        Assert.False(Assert.Single(eve.Holidays).ClosesDay);

        // Thursday 24 Dec 16:00 + 2 h: 1 h Thursday, Friday is Christmas, 1 h on Monday 28th.
        Assert.Equal(Calendars.Utc(12, 28, 10), schedule.AddWorkingMinutes(Calendars.Utc(12, 24, 16), 120));

        var inactive = Calendars.Holidays(Calendars.Christmas);
        inactive.Status = HolidayListStatus.Inactive;
        Assert.True(new CalendarSchedule(Calendars.OfficeHours(), [inactive]).Day(new DateOnly(2026, 12, 25)).IsWorkingDay);
    }

    [Fact]
    public void A_date_exception_wins_over_the_week_and_over_a_holiday()
    {
        var saturday = new CalendarException { Date = "2026-12-26", Name = "Stock take", Shifts = [new WorkingShift { Start = "10:00", End = "14:00" }] };
        var christmas = new CalendarException { Date = "2026-12-25", Name = "Skeleton crew", Shifts = [new WorkingShift { Start = "09:00", End = "11:00" }] };
        var schedule = new CalendarSchedule(Calendars.OfficeHours("UTC", saturday, christmas), [Calendars.Holidays(Calendars.Christmas)]);

        Assert.Equal(("Exception", 120.0), (schedule.Day(new DateOnly(2026, 12, 25)).Source, schedule.Day(new DateOnly(2026, 12, 25)).WorkingMinutes));
        // Thursday 16:00 + 4 h: 1 h Thursday, 2 h Christmas morning, 1 h on Saturday from 10:00.
        Assert.Equal(Calendars.Utc(12, 26, 11), schedule.AddWorkingMinutes(Calendars.Utc(12, 24, 16), 240));
    }

    [Fact]
    public void Shifts_are_local_to_the_calendars_time_zone()
    {
        var schedule = new CalendarSchedule(Calendars.OfficeHours("Asia/Kolkata"), []);

        // 03:00 UTC is 08:30 in India: work starts at 09:00 IST (03:30 UTC); an hour later is 04:30 UTC.
        Assert.False(schedule.IsWorkingTime(Calendars.Utc(12, 1, 3)));
        Assert.Equal(Calendars.Utc(12, 1, 3, 30), schedule.NextWorkingTime(Calendars.Utc(12, 1, 3)));
        Assert.Equal(Calendars.Utc(12, 1, 4, 30), schedule.AddWorkingMinutes(Calendars.Utc(12, 1, 3), 60));
        Assert.True(schedule.IsWorkingTime(Calendars.Utc(12, 1, 11)));    // 16:30 IST
        Assert.False(schedule.IsWorkingTime(Calendars.Utc(12, 1, 11, 45))); // 17:15 IST
    }

    [Fact]
    public void A_clock_change_shortens_the_working_day()
    {
        // Europe/London springs forward on Sunday 29 March 2026 at 01:00: a 00:00–03:00 shift is 2 hours long.
        var calendar = Calendars.OfficeHours("Europe/London");
        calendar.Week = CalendarText.Days.Select(d => new WorkingDay { Day = d, Shifts = [new WorkingShift { Start = "00:00", End = "03:00" }] }).ToList();
        var schedule = new CalendarSchedule(calendar, []);

        Assert.Equal(120, schedule.WorkingMinutesBetween(Calendars.Utc(3, 29, 0), Calendars.Utc(3, 29, 12)));
        Assert.Equal(180, schedule.WorkingMinutesBetween(Calendars.Utc(3, 28, 0), Calendars.Utc(3, 28, 12)));
    }

    [Fact]
    public void Yearly_and_multi_day_holidays_cover_the_right_dates()
    {
        var newYear = new Holiday { Key = "ny", Name = "New Year break", Date = "2025-12-31", Days = 2, RecursAnnually = true };
        var leap = new Holiday { Key = "leap", Name = "Leap day", Date = "2024-02-29", RecursAnnually = true };
        var once = new Holiday { Key = "once", Name = "Election day", Date = "2026-05-04" };

        Assert.True(CalendarSchedule.Covers(newYear, new DateOnly(2027, 1, 1)));     // started on 31 Dec 2026
        Assert.False(CalendarSchedule.Covers(newYear, new DateOnly(2025, 1, 1)));    // before its first year
        Assert.True(CalendarSchedule.Covers(leap, new DateOnly(2028, 2, 29)));
        Assert.False(CalendarSchedule.Covers(leap, new DateOnly(2027, 3, 1)));
        Assert.True(CalendarSchedule.Covers(once, new DateOnly(2026, 5, 4)));
        Assert.False(CalendarSchedule.Covers(once, new DateOnly(2027, 5, 4)));

        var year = HolidayCalendarEndpoints.Occurrences(Calendars.Holidays(newYear, once), 2026);
        Assert.Equal([new DateOnly(2026, 1, 1), new DateOnly(2026, 5, 4), new DateOnly(2026, 12, 31)], year.Select(o => o.Date));
    }

    [Fact]
    public void Shift_times_are_checked()
    {
        Assert.Empty(CalendarText.CheckShifts([new WorkingShift { Start = "13:00", End = "24:00" }, new WorkingShift { Start = "08:00", End = "12:00" }], "Monday"));
        Assert.Contains("overlap", Assert.Single(CalendarText.CheckShifts(
            [new WorkingShift { Start = "08:00", End = "12:00" }, new WorkingShift { Start = "11:00", End = "15:00" }], "Monday")));
        Assert.Contains("ends before", Assert.Single(CalendarText.CheckShifts([new WorkingShift { Start = "22:00", End = "06:00" }], "Monday")));
        Assert.Single(CalendarText.CheckShifts([new WorkingShift { Start = "9am", End = "17:00" }], "Monday"));
    }

    [Fact]
    public void A_calendar_without_working_hours_refuses_arithmetic()
    {
        var calendar = Calendars.OfficeHours();
        calendar.Week = [];
        var schedule = new CalendarSchedule(calendar, []);

        Assert.Equal(409, Assert.Throws<PlatformException>(() => schedule.AddWorkingMinutes(Calendars.Utc(12, 1, 9), 10)).StatusCode);
        Assert.Null(schedule.NextWorkingTime(Calendars.Utc(12, 1, 9)));
    }
}

[Collection(MongoCollection.Name)]
public sealed class CalendarServiceTests(MongoFixture mongo)
{
    [Fact]
    public async Task The_default_calendar_is_used_with_its_holiday_calendars_and_only_one_is_default()
    {
        var database = mongo.NewDatabase();
        var calendars = new WorkCalendarRepository(database);
        var lists = new HolidayListRepository(database);
        await calendars.CreateIndexesAsync();
        await lists.CreateIndexesAsync();
        var service = new CalendarService(calendars, lists);

        await Assert.ThrowsAsync<PlatformException>(() => service.ScheduleAsync(null, "c1", default));

        await lists.CreateAsync(Calendars.Holidays(Calendars.Christmas));
        var office = Calendars.OfficeHours();
        office.ClientId = "c1";
        office = await calendars.CreateAsync(office);
        await calendars.SetDefaultAsync(office);
        var night = Calendars.OfficeHours();
        night.Code = "CAL-002";
        night.ClientId = "c1";
        night.Week = Calendars.Week("18:00", "24:00");
        night.HolidayCalendarCodes = [];
        night = await calendars.CreateAsync(night);

        // Thursday 24 Dec 16:00 + 2 h on the default: Christmas (shared list) is skipped.
        Assert.Equal(Calendars.Utc(12, 28, 10), await service.AddWorkingMinutesAsync(null, "c1", Calendars.Utc(12, 24, 16), 120, default));
        Assert.Equal(Calendars.Utc(12, 24, 20), await service.AddWorkingMinutesAsync("cal-002", "c1", Calendars.Utc(12, 24, 16), 120, default));

        await calendars.SetDefaultAsync(night);
        Assert.Equal("CAL-002", (await calendars.GetDefaultAsync("c1"))!.Code);
        Assert.False((await calendars.GetByIdAsync(office.Id))!.IsDefault);
        Assert.Equal(["CAL-001"], await calendars.CodesUsingHolidaysAsync("hol-001"));

        night.Status = WorkCalendarStatus.Inactive;
        await calendars.UpdateAsync(night.Id, night);
        Assert.Equal(409, (await Assert.ThrowsAsync<PlatformException>(() => service.ScheduleAsync("CAL-002", "c1", default))).StatusCode);
    }
}
