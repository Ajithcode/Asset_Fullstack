using System.Text.RegularExpressions;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;

namespace A360.SharedPlatform.Api.CalendarEngine.WorkingCalendar;

/// <summary>
/// A working calendar. On create, the week can be copied from another calendar (<paramref name="CopyWeekFrom"/>: its code
/// or id, with its breaks); with neither a week nor a copy it starts as Monday to Friday 09:00–17:00. On update, a list
/// left out (null) stays as it is.
/// </summary>
/// <param name="Scope">Organization (default), Site, Department or Team.</param>
/// <param name="AppliesTo">The sites / departments / teams it is for (Applicability tab).</param>
public sealed record SaveWorkingCalendarRequest(
    string? Code, string? Name, string? Description, string? Status, string? TimeZone, List<WorkingDay>? Week, List<string>? HolidayCalendarCodes,
    List<CalendarException>? Exceptions, string? Scope = null, List<CalendarTarget>? AppliesTo = null, List<WorkingBreak>? Breaks = null,
    string? CopyWeekFrom = null);

public sealed record AddWorkingTimeRequest(string? CalendarCode, DateTime? Start, double? Minutes);

public sealed record WorkingTimeBetweenRequest(string? CalendarCode, DateTime? From, DateTime? To);

/// <summary>
/// Working Calendar: working hours per weekday in a time zone, the holiday calendars it takes days off from, date
/// exceptions and the default calendar (Shared Platform Services permissions); plus working-time arithmetic any
/// signed-in caller or module may use (/api/calendar-engine/working-time).
/// </summary>
public static class WorkingCalendarEndpoints
{
    private const string Entity = "WorkingCalendar";
    private const int MaxRangeDays = 400;

    public static void MapWorkingCalendarEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/calendar-engine/working-calendars").WithTags("Calendar Engine · Working Calendar");
        group.MapGet("", SearchAsync).WithName("GetWorkingCalendars");
        group.MapGet("/options", () => Results.Ok(new
        {
            Statuses = WorkCalendarStatus.All,
            Scopes = CalendarScopes.All,
            AppliesToTypes = CalendarTargetTypes.Kinds,
            Days = CalendarText.Days,
            TimeZones = TimeZoneInfo.GetSystemTimeZones().Select(z => new { z.Id, z.DisplayName }),
            Template = DefaultWeek()
        })).WithName("GetWorkingCalendarOptions");
        group.MapGet("/next-code", NextCodeAsync).WithName("GetNextWorkingCalendarCode");
        group.MapGet("/{id}", GetAsync).WithName("GetWorkingCalendar");
        group.MapGet("/{id}/summary", SummaryAsync).WithName("GetWorkingCalendarSummary");
        group.MapGet("/{id}/days", DaysAsync).WithName("GetWorkingCalendarDays");
        group.MapPost("", CreateAsync).WithName("CreateWorkingCalendar");
        group.MapPut("/{id}", UpdateAsync).WithName("UpdateWorkingCalendar");
        group.MapPost("/{id}/default", MakeDefaultAsync).WithName("MakeWorkingCalendarDefault");
        group.MapPost("/{id}/duplicate", DuplicateAsync).WithName("DuplicateWorkingCalendar");
        group.MapDelete("/{id}", DeleteAsync).WithName("DeleteWorkingCalendar");

        var time = routes.MapGroup("/api/calendar-engine/working-time").WithTags("Calendar Engine · Working Calendar");
        time.MapPost("/add", AddAsync).WithName("AddWorkingTime");
        time.MapPost("/between", BetweenAsync).WithName("GetWorkingTimeBetween");
        time.MapGet("/check", CheckAsync).WithName("CheckWorkingTime");
    }

    /// <summary>The code a new calendar would get (e.g. CAL-009), without taking it.</summary>
    internal static Task<IResult> NextCodeAsync(
        HttpContext context, CalendarNumbers numbers, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(new { Code = await numbers.NextWorkingCodeAsync(caller.ClientId, cancellationToken) }), A360Actions.Create);

    /// <summary>The cards for a month (this month by default): Total Working Days, Total Working Hours, Non-Working Days, Holidays.</summary>
    internal static Task<IResult> SummaryAsync(
        string id, int? year, int? month, HttpContext context, WorkCalendarRepository calendars, CalendarService service, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await calendars.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } calendar)
            {
                return Results.NotFound();
            }

            var today = DateTime.UtcNow;
            var (y, m) = (year ?? today.Year, month ?? today.Month);
            if (y is < 1900 or > 2200 || m is < 1 or > 12)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["Month"] = ["Year is 1900 to 2200, month 1 to 12"] });
            }

            var schedule = await service.ScheduleForAsync(calendar, caller.ClientId, cancellationToken);
            var first = new DateOnly(y, m, 1);
            var days = Enumerable.Range(0, DateTime.DaysInMonth(y, m)).Select(i => schedule.Day(first.AddDays(i))).ToList();
            var minutes = days.Sum(d => d.WorkingMinutes);
            return Results.Ok(new
            {
                calendar.Code,
                Year = y,
                Month = m,
                Label = first.ToString("MMMM yyyy", System.Globalization.CultureInfo.InvariantCulture),
                TotalWorkingDays = days.Count(d => d.IsWorkingDay),
                TotalWorkingMinutes = minutes,
                TotalWorkingHours = CalendarText.Hours(minutes),
                NonWorkingDays = days.Count(d => !d.IsWorkingDay),
                Holidays = days.Count(d => d.Source == "Holiday"),
                ExceptionDays = days.Count(d => d.Source == "Exception")
            });
        }, A360Actions.View);

    internal static Task<IResult> SearchAsync(
        string? status, string? search, HttpContext context, WorkCalendarRepository calendars, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(await calendars.SearchAsync(caller.ClientId, status, search, cancellationToken)), A360Actions.View);

    internal static Task<IResult> GetAsync(
        string id, HttpContext context, WorkCalendarRepository calendars, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            await calendars.GetVisibleAsync(id, caller.ClientId, cancellationToken) is { } calendar ? Results.Ok(calendar) : Results.NotFound(), A360Actions.View);

    /// <summary>Each date from..to (at most 400 days; this month when not given) with its working shifts, holidays and totals.</summary>
    internal static Task<IResult> DaysAsync(
        string id, string? from, string? to, HttpContext context, WorkCalendarRepository calendars, CalendarService service, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await calendars.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } calendar)
            {
                return Results.NotFound();
            }

            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            var start = new DateOnly(today.Year, today.Month, 1);
            var end = start.AddMonths(1).AddDays(-1);
            if ((from is not null && !CalendarText.TryDate(from, out start)) || (to is not null && !CalendarText.TryDate(to, out end)))
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["From"] = ["Dates are yyyy-MM-dd"] });
            }

            if (end < start || end.DayNumber - start.DayNumber >= MaxRangeDays)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["To"] = [$"'to' is on or after 'from', at most {MaxRangeDays} days later"] });
            }

            var schedule = await service.ScheduleForAsync(calendar, caller.ClientId, cancellationToken);
            var days = new List<CalendarDay>();
            for (var date = start; date <= end; date = date.AddDays(1)) days.Add(schedule.Day(date));
            return Results.Ok(new
            {
                calendar.Code,
                calendar.TimeZone,
                From = start,
                To = end,
                WorkingDays = days.Count(d => d.IsWorkingDay),
                WorkingHours = Math.Round(days.Sum(d => d.WorkingMinutes) / 60.0, 2),
                Holidays = days.Count(d => d.Source == "Holiday"),
                Days = days
            });
        }, A360Actions.View);

    internal static Task<IResult> CreateAsync(
        SaveWorkingCalendarRequest request, HttpContext context, WorkCalendarRepository calendars, HolidayListRepository holidays, CalendarSettingsRepository settings,
        CalendarNumbers numbers, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var now = DateTime.UtcNow;
            if (request.HolidayCalendarCodes is null && (await settings.GetForAsync(caller.ClientId, cancellationToken))?.AutoHolidays == true)
            {
                // Calendar Settings: apply public holidays to new calendars.
                var lists = await holidays.SearchAsync(caller.ClientId, HolidayListStatus.Active, null, null, cancellationToken);
                request = request with
                {
                    HolidayCalendarCodes = lists.Where(l => l.Holidays.Any(h => h.Type == HolidayTypes.Public && h.ClosesDay)).Select(l => l.Code).ToList()
                };
            }

            var calendar = new WorkCalendar
            {
                Status = WorkCalendarStatus.Active, ClientId = caller.ClientId, TenantId = caller.TenantId, CreatedAt = now, CreatedBy = caller.Actor.Name,
                UpdatedAt = now, UpdatedBy = caller.Actor.Name
            };
            if (await ApplyAsync(calendar, request, calendars, holidays, caller, cancellationToken) is { Count: > 0 } errors)
            {
                return Results.ValidationProblem(errors);
            }

            calendar.Code ??= await numbers.WorkingAsync(caller.ClientId, cancellationToken);
            Note(calendar, caller, "Created", request.Week is null && CalendarText.Clean(request.CopyWeekFrom) is { } source
                ? $"Calendar created (schedule copied from {source})" : "Calendar created");
            calendar = await calendars.CreateAsync(calendar, cancellationToken);
            if (await calendars.GetDefaultAsync(caller.ClientId, cancellationToken) is null && calendar.Status == WorkCalendarStatus.Active)
            {
                await calendars.SetDefaultAsync(calendar, cancellationToken);  // the first calendar is the default
            }

            await eventLogger.LogAsync(Entity, calendar.Id, $"{calendar.Code} {calendar.Name}", EventAction.Created, cancellationToken);
            return Results.Created($"/api/calendar-engine/working-calendars/{calendar.Id}", calendar);
        }, A360Actions.Create);

    internal static Task<IResult> UpdateAsync(
        string id, SaveWorkingCalendarRequest request, HttpContext context, WorkCalendarRepository calendars, HolidayListRepository holidays,
        SlaPolicyRepository slas, WorkflowDefinitionRepository workflows, WorkflowVersionRepository workflowVersions, WorkflowSlaRuleRepository workflowSlaRules,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await calendars.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } calendar || (calendar.ClientId != caller.ClientId && !caller.Actor.FullAccess))
            {
                return Results.NotFound();
            }

            var oldCode = calendar.Code;
            var before = CalendarSnapshot.Of(calendar);
            if (await ApplyAsync(calendar, request, calendars, holidays, caller, cancellationToken) is { Count: > 0 } errors)
            {
                return Results.ValidationProblem(errors);
            }

            if (!oldCode.Equals(calendar.Code, StringComparison.OrdinalIgnoreCase) && (await slas.CodesUsingCalendarAsync(oldCode, cancellationToken)).Count > 0)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["Code"] = ["The code can't change while SLA definitions use the calendar"] });
            }

            if (!oldCode.Equals(calendar.Code, StringComparison.OrdinalIgnoreCase)
                && (await WorkflowsUsingAsync(oldCode, workflows, workflowVersions, workflowSlaRules, cancellationToken)).Count > 0)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["Code"] = ["The code can't change while workflow SLAs use the calendar"] });
            }

            if (calendar.IsDefault && calendar.Status == WorkCalendarStatus.Inactive)
            {
                return Results.Conflict(new { message = $"{calendar.Code} is the default calendar; make another one the default before setting it Inactive." });
            }

            var changes = before.ChangesTo(CalendarSnapshot.Of(calendar)).ToList();
            if (oldCode != calendar.Code) changes.Insert(0, $"Code changed to {calendar.Code}");
            if (changes.Count > 0) Note(calendar, caller, "Updated", string.Join("; ", changes));
            calendar.UpdatedAt = DateTime.UtcNow;
            calendar.UpdatedBy = caller.Actor.Name;
            await calendars.UpdateAsync(calendar.Id, calendar, cancellationToken);
            await eventLogger.LogAsync(Entity, calendar.Id, $"{calendar.Code} {calendar.Name}", EventAction.Updated, cancellationToken);
            return Results.Ok(calendar);
        }, A360Actions.Edit);

    /// <summary>A copy with the next code, "(Copy)" after the name, Active and not the default.</summary>
    internal static Task<IResult> DuplicateAsync(
        string id, HttpContext context, WorkCalendarRepository calendars, CalendarNumbers numbers, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await calendars.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } calendar)
            {
                return Results.NotFound();
            }

            const string suffix = " (Copy)";
            var (sourceCode, now) = (calendar.Code, DateTime.UtcNow);
            calendar.Id = null!;  // the copy is saved as a new record
            calendar.Code = await numbers.WorkingAsync(caller.ClientId, cancellationToken);
            calendar.Name = (calendar.Name.Length > 150 - suffix.Length ? calendar.Name[..(150 - suffix.Length)] : calendar.Name) + suffix;
            calendar.IsDefault = false;
            calendar.Status = WorkCalendarStatus.Active;
            (calendar.ClientId, calendar.TenantId) = (caller.ClientId, caller.TenantId);
            (calendar.CreatedAt, calendar.CreatedBy, calendar.UpdatedAt, calendar.UpdatedBy) = (now, caller.Actor.Name, now, caller.Actor.Name);
            calendar.History = [];
            Note(calendar, caller, "Created", $"Duplicated from {sourceCode}");
            calendar = await calendars.CreateAsync(calendar, cancellationToken);
            await eventLogger.LogAsync(Entity, calendar.Id, $"{calendar.Code} {calendar.Name}", EventAction.Created, cancellationToken);
            return Results.Created($"/api/calendar-engine/working-calendars/{calendar.Id}", calendar);
        }, A360Actions.Create);

    /// <summary>Makes the calendar the default and notes it in its history.</summary>
    internal static async Task SetDefaultAsync(WorkCalendar calendar, WorkCalendarRepository calendars, PlatformCaller caller, CancellationToken cancellationToken)
    {
        await calendars.SetDefaultAsync(calendar, cancellationToken);
        Note(calendar, caller, "MadeDefault", "Calendar set as default");
        await calendars.UpdateAsync(calendar.Id, calendar, cancellationToken);
    }

    internal static void Note(WorkCalendar calendar, PlatformCaller caller, string action, string remarks) =>
        calendar.History.Add(new CalendarAuditEntry { At = DateTime.UtcNow, Action = action, By = caller.Actor.Name, Remarks = remarks });

    internal static Task<IResult> MakeDefaultAsync(
        string id, HttpContext context, WorkCalendarRepository calendars, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await calendars.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } calendar || (calendar.ClientId != caller.ClientId && !caller.Actor.FullAccess))
            {
                return Results.NotFound();
            }

            if (calendar.Status != WorkCalendarStatus.Active)
            {
                return Results.Conflict(new { message = $"{calendar.Code} is inactive and can't be the default." });
            }

            await SetDefaultAsync(calendar, calendars, caller, cancellationToken);
            await eventLogger.LogAsync(Entity, calendar.Id, $"{calendar.Code} {calendar.Name}", "MadeDefault", cancellationToken);
            return Results.Ok(calendar);
        }, A360Actions.Edit);

    internal static Task<IResult> DeleteAsync(
        string id, HttpContext context, WorkCalendarRepository calendars, SlaPolicyRepository slas, WorkflowDefinitionRepository workflows,
        WorkflowVersionRepository workflowVersions, WorkflowSlaRuleRepository workflowSlaRules, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await calendars.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } calendar || (calendar.ClientId != caller.ClientId && !caller.Actor.FullAccess))
            {
                return Results.NotFound();
            }

            if (calendar.IsDefault)
            {
                return Results.Conflict(new { message = $"{calendar.Code} is the default calendar; make another one the default first." });
            }

            if (await slas.CodesUsingCalendarAsync(calendar.Code, cancellationToken) is { Count: > 0 } usedBy)
            {
                return Results.Conflict(new { message = $"SLA definition(s) {string.Join(", ", usedBy)} count in {calendar.Code}. Change them first, or set the calendar Inactive." });
            }

            if (await WorkflowsUsingAsync(calendar.Code, workflows, workflowVersions, workflowSlaRules, cancellationToken) is { Count: > 0 } workflowCodes)
            {
                return Results.Conflict(new { message = $"Workflow(s) / workflow SLA rule(s) {string.Join(", ", workflowCodes)} count SLAs in {calendar.Code}. Change them first, or set the calendar Inactive." });
            }

            calendar.IsDeleted = true;
            calendar.UpdatedAt = DateTime.UtcNow;
            calendar.UpdatedBy = caller.Actor.Name;
            await calendars.UpdateAsync(calendar.Id, calendar, cancellationToken);
            await eventLogger.LogAsync(Entity, calendar.Id, $"{calendar.Code} {calendar.Name}", EventAction.Deleted, cancellationToken);
            return Results.NoContent();
        }, A360Actions.Delete);

    // ----- Working-time arithmetic (any signed-in caller or module) -----

    private static Task<IResult> AddAsync(
        AddWorkingTimeRequest request, HttpContext context, CalendarService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (request.Start is null || request.Minutes is not (>= 0 and <= 5_256_000))
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["Minutes"] = ["Start is required; minutes are 0 to 5256000 (10 years)"] });
            }

            var schedule = await service.ScheduleAsync(request.CalendarCode, caller.ClientId, cancellationToken);
            var start = request.Start.Value.ToUniversalTime();
            var end = schedule.AddWorkingMinutes(start, request.Minutes.Value);
            return Results.Ok(new { CalendarCode = schedule.Code, Start = start, request.Minutes, End = end, CalendarMinutes = Math.Round((end - start).TotalMinutes, 2) });
        });

    private static Task<IResult> BetweenAsync(
        WorkingTimeBetweenRequest request, HttpContext context, CalendarService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (request.From is null || request.To is null)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["From"] = ["From and To are required"] });
            }

            var schedule = await service.ScheduleAsync(request.CalendarCode, caller.ClientId, cancellationToken);
            var from = request.From.Value.ToUniversalTime();
            var to = request.To.Value.ToUniversalTime();
            return Results.Ok(new { CalendarCode = schedule.Code, From = from, To = to, WorkingMinutes = schedule.WorkingMinutesBetween(from, to) });
        });

    /// <summary>Whether an instant (now when not given) is working time, and when working time next starts.</summary>
    private static Task<IResult> CheckAsync(
        string? calendarCode, DateTime? at, HttpContext context, CalendarService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var schedule = await service.ScheduleAsync(calendarCode, caller.ClientId, cancellationToken);
            var instant = at?.ToUniversalTime() ?? DateTime.UtcNow;
            var day = schedule.Day(schedule.LocalDate(instant));
            return Results.Ok(new
            {
                CalendarCode = schedule.Code,
                At = instant,
                IsWorkingTime = schedule.IsWorkingTime(instant),
                NextWorkingTime = schedule.NextWorkingTime(instant),
                Day = day
            });
        });

    private static async Task<Dictionary<string, string[]>> ApplyAsync(
        WorkCalendar calendar, SaveWorkingCalendarRequest request, WorkCalendarRepository calendars, HolidayListRepository holidays, PlatformCaller caller,
        CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        void Add(string field, string message) => errors[field] = errors.TryGetValue(field, out var list) ? [.. list, message] : [message];

        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > 150) Add("Name", "Name is required (at most 150 characters)");
        if (request.Description?.Length > 2000) Add("Description", "Description is at most 2000 characters");
        var code = CalendarText.Clean(request.Code);
        if (code is not null && (code.Length > 30 || !Regex.IsMatch(code, "^[A-Za-z0-9][A-Za-z0-9_-]*$")))
            Add("Code", "Code is at most 30 letters, digits, '-' or '_'");
        else if (code is not null && !code.Equals(calendar.Code, StringComparison.OrdinalIgnoreCase) && await calendars.CodeTakenAsync(code, caller.ClientId, calendar.Id, cancellationToken))
            Add("Code", $"Code {code} is already used");

        var status = request.Status is null ? calendar.Status ?? WorkCalendarStatus.Active
            : WorkCalendarStatus.All.FirstOrDefault(s => s.Equals(request.Status.Trim(), StringComparison.OrdinalIgnoreCase));
        if (status is null) Add("Status", "Status is Active or Inactive");

        var scope = request.Scope is null ? calendar.Scope ?? CalendarScopes.Organization
            : CalendarScopes.All.FirstOrDefault(x => x.Equals(request.Scope.Trim(), StringComparison.OrdinalIgnoreCase));
        if (scope is null) Add("Scope", $"Scope is one of {string.Join(", ", CalendarScopes.All)}");
        var appliesTo = request.AppliesTo ?? calendar.AppliesTo ?? [];
        foreach (var error in CalendarText.CheckTargets(appliesTo, "Applies to")) Add("AppliesTo", error);

        // Copy the week (and breaks) from another calendar when asked and no week is given.
        WorkCalendar? copied = null;
        if (CalendarText.Clean(request.CopyWeekFrom) is { } from && request.Week is null)
        {
            copied = await calendars.GetByCodeAsync(from, caller.ClientId, cancellationToken) ?? await calendars.GetVisibleAsync(from, caller.ClientId, cancellationToken);
            if (copied is null) Add("CopyWeekFrom", $"There is no working calendar {from}");
        }

        var breaks = request.Breaks ?? copied?.Breaks.Select(b => new WorkingBreak { Name = b.Name, Start = b.Start, End = b.End, Days = [.. b.Days], Paid = b.Paid }).ToList()
                     ?? calendar.Breaks ?? [];
        foreach (var error in CalendarText.CheckBreaks(breaks)) Add("Breaks", error);

        var timeZone = CalendarText.Clean(request.TimeZone) ?? calendar.TimeZone ?? "UTC";
        if (!CalendarText.TryZone(timeZone, out _)) Add("TimeZone", $"\"{timeZone}\" isn't a known time zone (e.g. Asia/Kolkata, Europe/London, UTC)");

        // The week: every day once; days not given are days off.
        var week = new List<WorkingDay>();
        var givenWeek = request.Week
                        ?? copied?.Week.Select(d => new WorkingDay { Day = d.Day, Shifts = d.Shifts.Select(x => new WorkingShift { Start = x.Start, End = x.End }).ToList() }).ToList()
                        ?? (calendar.Week is { Count: > 0 } ? calendar.Week : DefaultWeek());
        foreach (var day in givenWeek)
        {
            if (CalendarText.CanonicalDay(day.Day) is not { } name) { Add("Week", $"\"{day.Day}\" isn't a day of the week"); continue; }
            if (week.Any(d => d.Day == name)) { Add("Week", $"{name} is given twice"); continue; }
            foreach (var error in CalendarText.CheckShifts(day.Shifts, name)) Add("Week", error);
            week.Add(new WorkingDay { Day = name, Shifts = day.Shifts ?? [] });
        }

        week = CalendarText.Days.Select(name => week.FirstOrDefault(d => d.Day == name) ?? new WorkingDay { Day = name }).ToList();
        if (week.All(d => d.Shifts.Count == 0)) Add("Week", "Give working hours for at least one day");

        var exceptions = request.Exceptions ?? calendar.Exceptions ?? [];
        if (exceptions.Count > 1000) Add("Exceptions", "At most 1000 exceptions");
        foreach (var exception in exceptions)
        {
            exception.Name = exception.Name?.Trim() ?? "";
            if (!CalendarText.TryDate(exception.Date, out _)) Add("Exceptions", $"\"{exception.Date}\" isn't a date (yyyy-MM-dd)");
            if (exception.Name.Length is 0 or > 150) Add("Exceptions", $"{exception.Date}: a name is required (at most 150 characters)");
            exception.Shifts ??= [];
            foreach (var error in CalendarText.CheckShifts(exception.Shifts, exception.Date)) Add("Exceptions", error);
        }

        foreach (var duplicate in exceptions.GroupBy(e => e.Date?.Trim()).Where(g => g.Count() > 1))
        {
            Add("Exceptions", $"{duplicate.Key} has more than one exception");
        }

        var holidayCodes = new List<string>();
        foreach (var holidayCode in (request.HolidayCalendarCodes ?? calendar.HolidayCalendarCodes ?? []).Where(c => !string.IsNullOrWhiteSpace(c)).Select(c => c.Trim()).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (await holidays.GetByCodeAsync(holidayCode, caller.ClientId, cancellationToken) is { } list) holidayCodes.Add(list.Code);
            else Add("HolidayCalendarCodes", $"There is no holiday calendar {holidayCode}");
        }

        if (errors.Count > 0)
        {
            return errors;
        }

        calendar.Code = code ?? calendar.Code!;  // null for a new calendar until it is numbered
        calendar.Name = request.Name!.Trim();
        calendar.Description = CalendarText.Clean(request.Description);
        calendar.Status = status;
        calendar.TimeZone = timeZone;
        calendar.Week = week;
        calendar.HolidayCalendarCodes = holidayCodes;
        calendar.Exceptions = exceptions.OrderBy(e => e.Date, StringComparer.Ordinal).ToList();
        calendar.Scope = scope!;
        calendar.AppliesTo = appliesTo;
        calendar.Breaks = breaks;
        return errors;
    }

    /// <summary>Monday to Friday 09:00–17:00 as a starting point.</summary>
    private static List<WorkingDay> DefaultWeek() =>
        CalendarText.Days.Select(day => new WorkingDay
        {
            Day = day,
            Shifts = day is "Saturday" or "Sunday" ? [] : [new WorkingShift { Start = "09:00", End = "17:00" }]
        }).ToList();

    /// <summary>Workflows (Workflow Engine) whose draft or live version counts step SLAs in the calendar, and workflow SLA rules counting in it.</summary>
    private static async Task<IReadOnlyList<string>> WorkflowsUsingAsync(
        string calendarCode, WorkflowDefinitionRepository workflows, WorkflowVersionRepository versions, WorkflowSlaRuleRepository slaRules,
        CancellationToken cancellationToken) =>
        [
            .. await workflows.CodesUsingCalendarAsync(calendarCode, await versions.UsingCalendarAsync(calendarCode, cancellationToken), cancellationToken),
            .. await slaRules.CodesUsingCalendarAsync(calendarCode, cancellationToken)
        ];
}
