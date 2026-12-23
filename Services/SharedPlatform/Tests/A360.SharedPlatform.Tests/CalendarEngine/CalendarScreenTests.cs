using System.Text.Json;
using A360.Repository.Sequences;
using A360.SharedPlatform.Tests.Infrastructure;
using A360.SharedPlatform.Tests.IssueExceptionEngine;
using Microsoft.AspNetCore.Http;
using MongoDB.Driver;

namespace A360.SharedPlatform.Tests.CalendarEngine;

/// <summary>Breaks, labels, holiday types and cancelled holidays, without a database.</summary>
public sealed class CalendarScreenRuleTests
{
    [Fact]
    public void Unpaid_breaks_are_cut_out_of_the_week_and_paid_ones_are_not()
    {
        List<WorkingShift> day = [new() { Start = "08:00", End = "17:00" }];
        var lunch = new WorkingBreak { Name = "Lunch", Start = "13:00", End = "13:30" };
        var tea = new WorkingBreak { Name = "Tea", Start = "10:00", End = "10:15", Paid = true };
        var saturdayOnly = new WorkingBreak { Name = "Sat", Start = "09:00", End = "10:00", Days = ["Saturday"] };

        var shifts = CalendarText.WithoutBreaks(day, [lunch, tea, saturdayOnly], "Monday");
        Assert.Equal(["08:00–13:00", "13:30–17:00"], shifts.Select(s => $"{s.Start}–{s.End}"));
        Assert.Equal("9h", new WorkingDay { Day = "Monday", Shifts = day }.Total);
        Assert.Equal("08:00 – 17:00", new WorkingDay { Day = "Monday", Shifts = day }.Hours);
        Assert.Equal("166h 30m", CalendarText.Hours(9990));

        var calendar = Calendars.OfficeHours();
        calendar.Breaks = [lunch];
        Assert.Equal(450, new CalendarSchedule(calendar, []).Day(new DateOnly(2026, 12, 7)).WorkingMinutes);  // 8 h less 30 min
    }

    [Theory]
    [InlineData("Public Holiday", HolidayTypes.Public)]
    [InlineData("organization", HolidayTypes.Organization)]
    [InlineData("Company", HolidayTypes.Organization)]
    [InlineData("Optional Holiday", HolidayTypes.Optional)]
    [InlineData("Festival", null)]
    public void Holiday_types_are_read_as_the_screen_names_them(string text, string? type) => Assert.Equal(type, HolidayTypes.Of(text));

    [Fact]
    public void A_cancelled_holiday_closes_no_day()
    {
        var christmas = Calendars.Christmas;
        var schedule = () => new CalendarSchedule(Calendars.OfficeHours(), [Calendars.Holidays(christmas)]);
        Assert.Equal("Holiday", schedule().Day(new DateOnly(2026, 12, 25)).Source);
        christmas.Status = HolidayStatus.Cancelled;
        Assert.Equal("Week", schedule().Day(new DateOnly(2026, 12, 25)).Source);
    }
}

/// <summary>The Working Calendar and Holiday Calendar screens, called the way the HTTP routes call them.</summary>
[Collection(MongoCollection.Name)]
public sealed class CalendarScreenTests(MongoFixture mongo)
{
    private static readonly IssueActor Admin = new("admin", true);
    private static readonly NullEventLogger Log = new();
    private static HttpContext Http => new DefaultHttpContext();

    private sealed record Engine(IMongoDatabase Database, WorkCalendarRepository Calendars, HolidayListRepository Lists, CalendarNumbers Numbers, CalendarService Service);

    private async Task<Engine> CreateAsync()
    {
        var database = mongo.NewDatabase();
        var calendars = new WorkCalendarRepository(database);
        var lists = new HolidayListRepository(database);
        await calendars.CreateIndexesAsync();
        await lists.CreateIndexesAsync();
        await database.CreateCollectionAsync(MongoSequenceGenerator.CollectionName);
        return new Engine(database, calendars, lists, new CalendarNumbers(new NumberingService(database, new MongoSequenceGenerator(database))),
            new CalendarService(calendars, lists));
    }

    private static Task<IResult> CreateCalendarAsync(Engine e, SaveWorkingCalendarRequest request) =>
        WorkingCalendarEndpoints.CreateAsync(request, Http, e.Calendars, e.Lists, new CalendarSettingsRepository(e.Database), e.Numbers, Admin, Admin, Log, default);

    private static Task<IResult> UpdateCalendarAsync(Engine e, string id, SaveWorkingCalendarRequest request) =>
        WorkingCalendarEndpoints.UpdateAsync(id, request, Http, e.Calendars, e.Lists, new SlaPolicyRepository(e.Database), new WorkflowDefinitionRepository(e.Database),
            new WorkflowVersionRepository(e.Database), new WorkflowSlaRuleRepository(e.Database), Admin, Admin, Log, default);

    private static Task<IResult> AddHolidayAsync(Engine e, SaveHolidayRequest request) =>
        HolidayEndpoints.CreateAsync(request, Http, e.Lists, e.Calendars, e.Numbers, Admin, Admin, Log, default);

    private static Task<IResult> HolidaysAsync(Engine e, int year = 2026) =>
        HolidayEndpoints.SearchAsync(year, "india", null, null, null, null, Http, e.Lists, Admin, Admin, default);

    private static Task<IResult> CardsAsync(Engine e) => HolidayEndpoints.SummaryAsync(2026, "India", null, Http, e.Lists, Admin, Admin, default);

    [Fact]
    public async Task A_calendar_copies_its_week_and_breaks_and_its_month_cards_count_working_time()
    {
        var e = await CreateAsync();
        Assert.Equal("CAL-001", Json(await WorkingCalendarEndpoints.NextCodeAsync(Http, e.Numbers, Admin, Admin, default)).GetProperty("code").GetString());

        var corporate = Json(await CreateCalendarAsync(e, new SaveWorkingCalendarRequest(null, "Corporate – India", null, null, "Asia/Kolkata",
            Calendars.Week("08:00", "17:00"), null, null, Breaks: [new WorkingBreak { Name = "Lunch", Start = "13:00", End = "13:30" }])), 201);
        Assert.Equal("CAL-001", corporate.GetProperty("code").GetString());
        Assert.Equal("Organization", corporate.GetProperty("scope").GetString());
        Assert.Equal("CAL-002", Json(await WorkingCalendarEndpoints.NextCodeAsync(Http, e.Numbers, Admin, Admin, default)).GetProperty("code").GetString());

        // Create Working Calendar: code, name, scope, time zone, copy weekly schedule from.
        var site = Json(await CreateCalendarAsync(e, new SaveWorkingCalendarRequest("CAL-009", "Chennai plant", null, null, "Asia/Kolkata", null, null, null,
            Scope: "site", AppliesTo: [new CalendarTarget { Type = "site", RefId = "S-1", Name = "Chennai" }], CopyWeekFrom: "cal-001")), 201);
        Assert.Equal(("CAL-009", "Site"), (site.GetProperty("code").GetString(), site.GetProperty("scope").GetString()));
        var monday = site.GetProperty("week")[0];
        Assert.Equal((true, "08:00 – 17:00", "9h"), (monday.GetProperty("working").GetBoolean(), monday.GetProperty("hours").GetString(), monday.GetProperty("total").GetString()));
        Assert.Equal("Lunch", site.GetProperty("breaks")[0].GetProperty("name").GetString());
        Assert.Equal(400, Status(await CreateCalendarAsync(e, new SaveWorkingCalendarRequest(null, "x", null, null, null, null, null, null, Scope: "Galaxy",
            CopyWeekFrom: "CAL-404"))));

        // November 2026: 21 weekdays of 8 h 30 min; then an organization holiday on Tuesday 24th.
        var id = site.GetProperty("id").GetString()!;
        var cards = Json(await WorkingCalendarEndpoints.SummaryAsync(id, 2026, 11, Http, e.Calendars, e.Service, Admin, Admin, default));
        Assert.Equal((21, "178h 30m", 9), (cards.GetProperty("totalWorkingDays").GetInt32(), cards.GetProperty("totalWorkingHours").GetString(),
            cards.GetProperty("nonWorkingDays").GetInt32()));
        Assert.Equal("November 2026", cards.GetProperty("label").GetString());

        var holiday = Json(await AddHolidayAsync(e, new SaveHolidayRequest(null, "India", "Mid-Year Closing Day", "2026-11-24", "Organization Holiday", null, null)), 201);
        var listCode = holiday.GetProperty("holiday").GetProperty("holidayCalendarCode").GetString()!;
        var renamed = Json(await UpdateCalendarAsync(e, id, new SaveWorkingCalendarRequest(null, "Chennai plant (day)", null, null, null, null, [listCode], null)));
        Assert.Equal("08:00 – 17:00", renamed.GetProperty("week")[0].GetProperty("hours").GetString());   // left out: kept
        Assert.Equal("Site", renamed.GetProperty("scope").GetString());
        cards = Json(await WorkingCalendarEndpoints.SummaryAsync(id, 2026, 11, Http, e.Calendars, e.Service, Admin, Admin, default));
        Assert.Equal((20, "170h", 10, 1), (cards.GetProperty("totalWorkingDays").GetInt32(), cards.GetProperty("totalWorkingHours").GetString(),
            cards.GetProperty("nonWorkingDays").GetInt32(), cards.GetProperty("holidays").GetInt32()));
    }

    [Fact]
    public async Task Holidays_are_added_by_region_listed_by_year_cancelled_and_deleted()
    {
        var e = await CreateAsync();
        var newYear = Json(await AddHolidayAsync(e, new SaveHolidayRequest(null, "India", "New Year's Day", "2026-01-01", "Public Holiday", null, "First day")), 201);
        var listId = newYear.GetProperty("holiday").GetProperty("holidayCalendarId").GetString()!;
        Assert.Equal("Holidays – India", newYear.GetProperty("holiday").GetProperty("holidayCalendarName").GetString());   // the region's list, made for it
        Json(await AddHolidayAsync(e, new SaveHolidayRequest(null, "India", "Republic Day", "2026-01-26T00:00:00", "public", null, null)), 201);
        var foundation = Json(await AddHolidayAsync(e, new SaveHolidayRequest(listId, null, "Company Foundation Day", "2026-04-05", "Organization",
            [new CalendarTarget { Type = "Organization" }], null)), 201);
        Json(await AddHolidayAsync(e, new SaveHolidayRequest(null, "India", "Diwali (optional)", "2026-11-08", "Optional", null, null)), 201);
        Assert.Single(await e.Lists.SearchAsync("c1", null, null, null));                         // all in one list

        Assert.Equal(409, Status(await AddHolidayAsync(e, new SaveHolidayRequest(null, "India", "republic day", "2026-01-26", "Public", null, null))));
        var invalid = Json(await AddHolidayAsync(e, new SaveHolidayRequest(null, "India", null, "26/01/2026", "Festival",
            [new CalendarTarget { Type = "All" }, new CalendarTarget { Type = "Site" }], null)), 400).GetProperty("errors");
        foreach (var field in new[] { "Name", "Date", "Type", "ApplicableTo" }) Assert.True(invalid.TryGetProperty(field, out _), field);

        var list = Json(await HolidaysAsync(e));
        Assert.Equal(4, list.GetProperty("total").GetInt32());
        Assert.Equal(("New Year's Day", "All (India)", "Thursday"), (list.GetProperty("items")[0].GetProperty("name").GetString(),
            list.GetProperty("items")[0].GetProperty("applicableToLabel").GetString(), list.GetProperty("items")[0].GetProperty("dayOfWeek").GetString()));
        Assert.Equal(0, Json(await HolidaysAsync(e, 2027)).GetProperty("total").GetInt32());
        var cards = Json(await CardsAsync(e));
        Assert.Equal((4, 2, 1, 1, 0), (cards.GetProperty("total").GetInt32(), cards.GetProperty("public").GetInt32(), cards.GetProperty("organization").GetInt32(),
            cards.GetProperty("optional").GetInt32(), cards.GetProperty("cancelled").GetInt32()));

        var key = foundation.GetProperty("holiday").GetProperty("key").GetString()!;
        var cancelled = Json(await HolidayEndpoints.UpdateAsync(listId, key, new SaveHolidayRequest(null, null, null, null, null, null, null, Status: "cancelled"),
            Http, e.Lists, e.Calendars, Admin, Admin, Log, default));
        Assert.Equal("Cancelled", cancelled.GetProperty("holiday").GetProperty("status").GetString());
        Assert.Equal("Company Foundation Day", cancelled.GetProperty("holiday").GetProperty("name").GetString());   // left out: kept
        Assert.Equal(["Cancelled", "Created"], cancelled.GetProperty("auditHistory").EnumerateArray().Select(h => h.GetProperty("action").GetString()));
        cards = Json(await CardsAsync(e));
        Assert.Equal((4, 0, 1), (cards.GetProperty("total").GetInt32(), cards.GetProperty("organization").GetInt32(), cards.GetProperty("cancelled").GetInt32()));

        Assert.Equal(204, Status(await HolidayEndpoints.DeleteAsync(listId, key, Http, e.Lists, Admin, Admin, Log, default)));
        Assert.Equal(404, Status(await HolidayEndpoints.GetAsync(listId, key, null, Http, e.Lists, e.Calendars, Admin, Admin, default)));
        Assert.Equal(3, Json(await HolidaysAsync(e)).GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task One_holiday_is_linked_to_and_unlinked_from_a_calendar()
    {
        var e = await CreateAsync();
        var calendarId = Json(await CreateCalendarAsync(e, new SaveWorkingCalendarRequest(null, "Office", null, null, "UTC", null, null, null)), 201)
            .GetProperty("id").GetString()!;
        var first = Json(await AddHolidayAsync(e, new SaveHolidayRequest(null, "India", "Tuesday off", "2026-11-24", "Public", null, null)), 201).GetProperty("holiday");
        var second = Json(await AddHolidayAsync(e, new SaveHolidayRequest(null, "India", "Wednesday off", "2026-11-25", "Public", null, null)), 201).GetProperty("holiday");
        var listId = first.GetProperty("holidayCalendarId").GetString()!;
        Task<IResult> Link(JsonElement holiday, bool linked) => HolidayEndpoints.LinkAsync(listId, holiday.GetProperty("key").GetString()!, calendarId,
            new LinkHolidayRequest(linked), Http, e.Lists, e.Calendars, Admin, Admin, Log, default);
        async Task<string> Source(int day) =>
            (await e.Service.ScheduleForAsync((await e.Calendars.GetByIdAsync(calendarId))!, "c1", default)).Day(new DateOnly(2026, 11, day)).Source;

        Json(await Link(first, true));
        Assert.Equal(("Holiday", "Week"), (await Source(24), await Source(25)));   // only the linked one
        var detail = Json(await HolidayEndpoints.GetAsync(listId, second.GetProperty("key").GetString()!, null, Http, e.Lists, e.Calendars, Admin, Admin, default));
        Assert.Equal(0, detail.GetProperty("linkedCalendars").GetArrayLength());

        Json(await Link(second, true));
        Json(await Link(first, false));
        Assert.Equal(("Week", "Holiday"), (await Source(24), await Source(25)));

        var calendar = Json(await Link(second, false));   // the last one: the holiday calendar goes too
        Assert.Equal((0, 0), (calendar.GetProperty("holidayCalendarCodes").GetArrayLength(), calendar.GetProperty("excludedHolidays").GetArrayLength()));
        Assert.Equal(5, calendar.GetProperty("history").GetArrayLength());         // created + four changes
    }

    [Fact]
    public async Task Changes_are_noted_and_a_calendar_is_duplicated()
    {
        var e = await CreateAsync();
        var id = Json(await CreateCalendarAsync(e, new SaveWorkingCalendarRequest(null, "Office", null, null, "UTC", null, null, null)), 201).GetProperty("id").GetString()!;
        var week = Calendars.Week();
        week[4].Shifts = [];
        var updated = Json(await UpdateCalendarAsync(e, id, new SaveWorkingCalendarRequest(null, "Head office", null, null, null, week, null, null)));
        Assert.Equal("Name changed to Head office; Friday set to non-working", updated.GetProperty("history")[1].GetProperty("remarks").GetString());

        var copy = Json(await WorkingCalendarEndpoints.DuplicateAsync(id, Http, e.Calendars, e.Numbers, Admin, Admin, Log, default), 201);
        Assert.Equal(("CAL-002", "Head office (Copy)", false), (copy.GetProperty("code").GetString(), copy.GetProperty("name").GetString(), copy.GetProperty("isDefault").GetBoolean()));
        Assert.NotEqual(id, copy.GetProperty("id").GetString());
        Assert.Equal("Duplicated from CAL-001", Assert.Single(copy.GetProperty("history").EnumerateArray()).GetProperty("remarks").GetString());
    }

    [Fact]
    public async Task Shifts_assignments_and_settings_are_kept()
    {
        var e = await CreateAsync();
        var (shifts, assignments, settings) = (new CalendarShiftRepository(e.Database), new CalendarAssignmentRepository(e.Database), new CalendarSettingsRepository(e.Database));
        await settings.CreateIndexesAsync();
        Json(await CreateCalendarAsync(e, new SaveWorkingCalendarRequest(null, "Office", null, null, "UTC", null, null, null)), 201);
        Json(await CreateCalendarAsync(e, new SaveWorkingCalendarRequest(null, "Plant", null, null, "UTC", null, null, null)), 201);

        Json(await CalendarSetupEndpoints.CreateShiftAsync(new SaveCalendarShiftRequest("Night", "CAL-002", "22:00", "06:00", ["monday"], 30), Http, shifts, e.Calendars, e.Numbers,
            Admin, Admin, Log, default), 201);
        var shift = Assert.Single(Json(await CalendarSetupEndpoints.ShiftsAsync(Http, shifts, e.Calendars, Admin, Admin, default)).EnumerateArray());
        Assert.Equal(("SH-01", "CAL-002", "Monday"), (shift.GetProperty("code").GetString(), shift.GetProperty("calendarCode").GetString(), shift.GetProperty("days")[0].GetString()));

        Task<IResult> Assign(string from) => CalendarSetupEndpoints.CreateAssignmentAsync(new SaveCalendarAssignmentRequest("CAL-001", "Chennai", "site", from), Http, assignments,
            e.Calendars, Admin, Admin, Log, default);
        Assert.Equal("Assigned", Json(await Assign("2020-01-01"), 201).GetProperty("status").GetString());
        Assert.Equal("Pending", Json(await Assign("2199-01-01"), 201).GetProperty("status").GetString());
        Assert.Equal(409, Status(await Assign("2020-01-01")));
        Assert.Equal(400, Status(await Assign("soon")));

        Json(await AddHolidayAsync(e, new SaveHolidayRequest(null, "India", "Republic Day", "2026-01-26", "Public", null, null)), 201);
        var saved = Json(await CalendarSetupEndpoints.SaveSettingsAsync(new CalendarSettingsView("Sunday", "Asia/Kolkata", "CAL-002", null, "April", true), Http, settings,
            e.Calendars, Admin, Admin, Log, default));
        Assert.Equal(("Sunday", "CAL-002", "24-hour"), (saved.GetProperty("weekStart").GetString(), saved.GetProperty("defaultCalendar").GetString(),
            saved.GetProperty("timeFormat").GetString()));
        var next = Json(await CreateCalendarAsync(e, new SaveWorkingCalendarRequest(null, "With holidays", null, null, "UTC", null, null, null)), 201);
        Assert.Equal(1, next.GetProperty("holidayCalendarCodes").GetArrayLength());   // auto holidays
    }

    private static int Status(IResult result) => (result as IStatusCodeHttpResult)?.StatusCode ?? 200;

    private static JsonElement Json(IResult result, int status = 200)
    {
        var value = (result as IValueHttpResult)?.Value;
        Assert.True(Status(result) == status, $"Expected {status}, got {Status(result)}: {JsonSerializer.Serialize(value)}");
        return JsonSerializer.SerializeToElement(value, new JsonSerializerOptions(JsonSerializerDefaults.Web));
    }
}
