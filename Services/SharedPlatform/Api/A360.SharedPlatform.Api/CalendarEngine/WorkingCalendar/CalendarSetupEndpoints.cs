using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;

namespace A360.SharedPlatform.Api.CalendarEngine.WorkingCalendar;

/// <param name="CalendarCode">The working calendar the shift is worked in.</param>
/// <param name="Days">Monday … Sunday; none: every day.</param>
public sealed record SaveCalendarShiftRequest(string? Name, string? CalendarCode, string? Start, string? End, List<string>? Days, int? Headcount);

public sealed record CalendarShiftRow(string Id, string Code, string Name, string CalendarCode, string Start, string End, IReadOnlyList<string> Days, int Headcount);

/// <param name="Type">Organization, Site, Department or Team.</param>
/// <param name="From">Effective From, yyyy-MM-dd.</param>
public sealed record SaveCalendarAssignmentRequest(string? CalendarCode, string? AssignedTo, string? Type, string? From);

/// <param name="Status">Assigned, or Pending until its effective date.</param>
public sealed record CalendarAssignmentRow(string Id, string CalendarCode, string AssignedTo, string Type, string From, string Status);

/// <summary>The Calendar Settings tab. On save, a field left out stays as it is.</summary>
public sealed record CalendarSettingsView(string? WeekStart, string? TimeZone, string? DefaultCalendar, string? TimeFormat, string? FiscalStart, bool? AutoHolidays);

/// <summary>
/// The other tabs of the Calendar Engine screens: Shift Calendar (/shifts), Calendar Assignments (/assignments) and
/// Calendar Settings (/settings). Shared Platform Services permissions.
/// </summary>
public static class CalendarSetupEndpoints
{
    private static readonly string[] Months =
        ["January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December"];

    public static void MapCalendarSetupEndpoints(this IEndpointRouteBuilder routes)
    {
        var shifts = routes.MapGroup("/api/calendar-engine/shifts").WithTags("Calendar Engine · Shift Calendar");
        shifts.MapGet("", ShiftsAsync).WithName("GetCalendarShifts");
        shifts.MapPost("", CreateShiftAsync).WithName("CreateCalendarShift");
        shifts.MapPut("/{id}", UpdateShiftAsync).WithName("UpdateCalendarShift");
        shifts.MapDelete("/{id}", DeleteShiftAsync).WithName("DeleteCalendarShift");

        var assignments = routes.MapGroup("/api/calendar-engine/assignments").WithTags("Calendar Engine · Calendar Assignments");
        assignments.MapGet("", AssignmentsAsync).WithName("GetCalendarAssignments");
        assignments.MapPost("", CreateAssignmentAsync).WithName("CreateCalendarAssignment");
        assignments.MapDelete("/{id}", DeleteAssignmentAsync).WithName("DeleteCalendarAssignment");

        var settings = routes.MapGroup("/api/calendar-engine/settings").WithTags("Calendar Engine · Calendar Settings");
        settings.MapGet("", SettingsAsync).WithName("GetCalendarSettings");
        settings.MapPut("", SaveSettingsAsync).WithName("SaveCalendarSettings");
    }

    // ----- Shift Calendar -----

    internal static Task<IResult> ShiftsAsync(
        HttpContext context, CalendarShiftRepository shifts, WorkCalendarRepository calendars, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var codes = await CodesAsync(calendars, caller, cancellationToken);
            return Results.Ok((await shifts.ListAsync(caller.ClientId, cancellationToken))
                .Where(s => codes.ContainsKey(s.CalendarId)).Select(s => Row(s, codes[s.CalendarId])));  // not those of deleted calendars
        }, A360Actions.View);

    internal static Task<IResult> CreateShiftAsync(
        SaveCalendarShiftRequest request, HttpContext context, CalendarShiftRepository shifts, WorkCalendarRepository calendars, CalendarNumbers numbers,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var now = DateTime.UtcNow;
            var shift = new CalendarShift { ClientId = caller.ClientId, TenantId = caller.TenantId, CreatedAt = now, CreatedBy = caller.Actor.Name };
            var (calendar, errors) = await ApplyAsync(shift, request, calendars, caller, cancellationToken);
            if (errors.Count > 0) return Results.ValidationProblem(errors);

            shift.Code = await numbers.ShiftAsync(caller.ClientId, cancellationToken);
            shift = await shifts.CreateAsync(shift, cancellationToken);
            await eventLogger.LogAsync("CalendarShift", shift.Id, $"{shift.Code} {shift.Name}", EventAction.Created, cancellationToken);
            return Results.Created($"/api/calendar-engine/shifts/{shift.Id}", Row(shift, calendar!.Code));
        }, A360Actions.Create);

    internal static Task<IResult> UpdateShiftAsync(
        string id, SaveCalendarShiftRequest request, HttpContext context, CalendarShiftRepository shifts, WorkCalendarRepository calendars,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await shifts.GetAsync(id, caller.ClientId, cancellationToken) is not { } shift) return Results.NotFound();
            var (calendar, errors) = await ApplyAsync(shift, request, calendars, caller, cancellationToken);
            if (errors.Count > 0) return Results.ValidationProblem(errors);

            await shifts.UpdateAsync(shift.Id, shift, cancellationToken);
            await eventLogger.LogAsync("CalendarShift", shift.Id, $"{shift.Code} {shift.Name}", EventAction.Updated, cancellationToken);
            return Results.Ok(Row(shift, calendar!.Code));
        }, A360Actions.Edit);

    internal static Task<IResult> DeleteShiftAsync(
        string id, HttpContext context, CalendarShiftRepository shifts, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await shifts.GetAsync(id, caller.ClientId, cancellationToken) is not { } shift) return Results.NotFound();
            shift.IsDeleted = true;
            Touch(shift, caller);
            await shifts.UpdateAsync(shift.Id, shift, cancellationToken);
            await eventLogger.LogAsync("CalendarShift", shift.Id, $"{shift.Code} {shift.Name}", EventAction.Deleted, cancellationToken);
            return Results.NoContent();
        }, A360Actions.Delete);

    private static async Task<(WorkCalendar? Calendar, Dictionary<string, string[]> Errors)> ApplyAsync(
        CalendarShift shift, SaveCalendarShiftRequest request, WorkCalendarRepository calendars, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        var name = CalendarText.Clean(request.Name);
        if (name is null || name.Length > 150) errors["Name"] = ["Name is required (at most 150 characters)"];
        var calendar = CalendarText.Clean(request.CalendarCode) is { } code ? await calendars.GetByCodeAsync(code, caller.ClientId, cancellationToken) : null;
        if (calendar is null) errors["CalendarCode"] = ["Choose a working calendar"];
        if (!CalendarText.TryMinutes(request.Start, out var start) || start == 1440 || !CalendarText.TryMinutes(request.End, out _))
            errors["Start"] = ["Start and end are HH:mm"];
        var days = (request.Days ?? []).Select(d => CalendarText.CanonicalDay(d)).Distinct().ToList();
        if (days.Contains(null)) errors["Days"] = ["Days are Monday to Sunday"];
        if (request.Headcount is < 0 or > 100_000) errors["Headcount"] = ["Headcount is 0 to 100000"];
        if (errors.Count > 0) return (calendar, errors);

        shift.Name = name!;
        shift.CalendarId = calendar!.Id;
        shift.Start = request.Start!.Trim();
        shift.End = request.End!.Trim();
        shift.Days = CalendarText.Days.Where(d => days.Contains(d)).ToList();
        shift.Headcount = request.Headcount ?? shift.Headcount;
        Touch(shift, caller);
        return (calendar, errors);
    }

    private static CalendarShiftRow Row(CalendarShift s, string calendarCode) => new(s.Id, s.Code, s.Name, calendarCode, s.Start, s.End, s.Days, s.Headcount);

    // ----- Calendar Assignments -----

    internal static Task<IResult> AssignmentsAsync(
        HttpContext context, CalendarAssignmentRepository assignments, WorkCalendarRepository calendars, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var codes = await CodesAsync(calendars, caller, cancellationToken);
            return Results.Ok((await assignments.ListAsync(caller.ClientId, cancellationToken))
                .Where(a => codes.ContainsKey(a.CalendarId)).Select(a => Row(a, codes[a.CalendarId])));
        }, A360Actions.View);

    internal static Task<IResult> CreateAssignmentAsync(
        SaveCalendarAssignmentRequest request, HttpContext context, CalendarAssignmentRepository assignments, WorkCalendarRepository calendars,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var errors = new Dictionary<string, string[]>();
            var calendar = CalendarText.Clean(request.CalendarCode) is { } code ? await calendars.GetByCodeAsync(code, caller.ClientId, cancellationToken) : null;
            if (calendar is null) errors["CalendarCode"] = ["Choose a working calendar"];
            var assignedTo = CalendarText.Clean(request.AssignedTo);
            if (assignedTo is null || assignedTo.Length > 150) errors["AssignedTo"] = ["Assign To is required (at most 150 characters)"];
            var type = CalendarScopes.All.FirstOrDefault(t => t.Equals(request.Type?.Trim(), StringComparison.OrdinalIgnoreCase));
            if (type is null) errors["Type"] = [$"Type is one of {string.Join(", ", CalendarScopes.All)}"];
            if (!CalendarText.TryDate(request.From, out _)) errors["From"] = ["Effective From is required (yyyy-MM-dd)"];
            if (errors.Count > 0) return Results.ValidationProblem(errors);

            var from = request.From!.Trim();
            if ((await assignments.ListAsync(caller.ClientId, cancellationToken)).Any(a =>
                    a.CalendarId == calendar!.Id && a.Type == type && a.EffectiveFrom == from && a.AssignedTo.Equals(assignedTo, StringComparison.OrdinalIgnoreCase)))
            {
                return Results.Conflict(new { message = $"{calendar!.Code} is already assigned to {assignedTo} from {from}." });
            }

            var assignment = new CalendarAssignment
            {
                CalendarId = calendar!.Id, AssignedTo = assignedTo!, Type = type!, EffectiveFrom = from, ClientId = caller.ClientId, TenantId = caller.TenantId,
                CreatedAt = DateTime.UtcNow, CreatedBy = caller.Actor.Name
            };
            Touch(assignment, caller);
            assignment = await assignments.CreateAsync(assignment, cancellationToken);
            await eventLogger.LogAsync("CalendarAssignment", assignment.Id, $"{calendar.Code} → {assignedTo}", EventAction.Created, cancellationToken);
            return Results.Created($"/api/calendar-engine/assignments/{assignment.Id}", Row(assignment, calendar.Code));
        }, A360Actions.Create);

    internal static Task<IResult> DeleteAssignmentAsync(
        string id, HttpContext context, CalendarAssignmentRepository assignments, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await assignments.GetAsync(id, caller.ClientId, cancellationToken) is not { } assignment) return Results.NotFound();
            assignment.IsDeleted = true;
            Touch(assignment, caller);
            await assignments.UpdateAsync(assignment.Id, assignment, cancellationToken);
            await eventLogger.LogAsync("CalendarAssignment", assignment.Id, assignment.AssignedTo, EventAction.Deleted, cancellationToken);
            return Results.NoContent();
        }, A360Actions.Delete);

    private static CalendarAssignmentRow Row(CalendarAssignment a, string calendarCode) =>
        new(a.Id, calendarCode, a.AssignedTo, a.Type, a.EffectiveFrom,
            CalendarText.TryDate(a.EffectiveFrom, out var from) && from > DateOnly.FromDateTime(DateTime.UtcNow) ? "Pending" : "Assigned");

    // ----- Calendar Settings -----

    internal static Task<IResult> SettingsAsync(
        HttpContext context, CalendarSettingsRepository settings, WorkCalendarRepository calendars, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(await ViewAsync(await settings.GetForAsync(caller.ClientId, cancellationToken) ?? new CalendarSettings(), calendars, caller, cancellationToken)),
            A360Actions.View);

    internal static Task<IResult> SaveSettingsAsync(
        CalendarSettingsView request, HttpContext context, CalendarSettingsRepository settings, WorkCalendarRepository calendars, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var now = DateTime.UtcNow;
            var saved = await settings.GetForAsync(caller.ClientId, cancellationToken);
            var item = saved ?? new CalendarSettings { ClientId = caller.ClientId, TenantId = caller.TenantId, CreatedAt = now, CreatedBy = caller.Actor.Name };

            var errors = new Dictionary<string, string[]>();
            var weekStart = request.WeekStart is null ? item.WeekStart : CalendarText.CanonicalDay(request.WeekStart);
            if (weekStart is null) errors["WeekStart"] = ["Week Starts On is Monday to Sunday"];
            var timeZone = CalendarText.Clean(request.TimeZone) ?? item.TimeZone;
            if (timeZone is not null && !CalendarText.TryZone(timeZone, out _)) errors["TimeZone"] = [$"\"{timeZone}\" isn't a known time zone"];
            var format = request.TimeFormat is null ? item.TimeFormat : CalendarTimeFormats.All.FirstOrDefault(f => f == request.TimeFormat.Trim());
            if (format is null) errors["TimeFormat"] = [$"Time Format is {string.Join(" or ", CalendarTimeFormats.All)}"];
            var fiscal = request.FiscalStart is null ? item.FiscalStart
                : Months.FirstOrDefault(m => m.Equals(request.FiscalStart.Trim(), StringComparison.OrdinalIgnoreCase));
            if (fiscal is null) errors["FiscalStart"] = ["Fiscal Year Starts is a month"];

            WorkCalendar? newDefault = null;
            if (CalendarText.Clean(request.DefaultCalendar) is { } code)
            {
                newDefault = await calendars.GetByCodeAsync(code, caller.ClientId, cancellationToken);
                if (newDefault is null) errors["DefaultCalendar"] = [$"There is no working calendar {code}"];
                else if (newDefault.IsDefault) newDefault = null;  // nothing to change
                else if (newDefault.Status != WorkCalendarStatus.Active) errors["DefaultCalendar"] = [$"{code} is inactive and can't be the default"];
                else if (newDefault.ClientId != caller.ClientId && !caller.Actor.FullAccess) errors["DefaultCalendar"] = [$"{code} is shared and can't be changed"];
            }

            if (errors.Count > 0) return Results.ValidationProblem(errors);

            item.WeekStart = weekStart!;
            item.TimeZone = timeZone;
            item.TimeFormat = format!;
            item.FiscalStart = fiscal!;
            item.AutoHolidays = request.AutoHolidays ?? item.AutoHolidays;
            Touch(item, caller);
            if (saved is null) item = await settings.CreateAsync(item, cancellationToken);
            else await settings.UpdateAsync(item.Id, item, cancellationToken);
            if (newDefault is not null) await WorkingCalendarEndpoints.SetDefaultAsync(newDefault, calendars, caller, cancellationToken);

            await eventLogger.LogAsync("CalendarSettings", item.Id, "Calendar settings", EventAction.Updated, cancellationToken);
            return Results.Ok(await ViewAsync(item, calendars, caller, cancellationToken));
        }, A360Actions.Edit);

    private static async Task<CalendarSettingsView> ViewAsync(
        CalendarSettings s, WorkCalendarRepository calendars, PlatformCaller caller, CancellationToken cancellationToken) =>
        new(s.WeekStart, s.TimeZone, (await calendars.GetDefaultAsync(caller.ClientId, cancellationToken))?.Code, s.TimeFormat, s.FiscalStart, s.AutoHolidays);

    /// <summary>Calendar codes by id, of the calendars the caller sees.</summary>
    private static async Task<Dictionary<string, string>> CodesAsync(WorkCalendarRepository calendars, PlatformCaller caller, CancellationToken cancellationToken) =>
        (await calendars.SearchAsync(caller.ClientId, null, null, cancellationToken)).ToDictionary(c => c.Id, c => c.Code);

    private static void Touch(BaseEntity entity, PlatformCaller caller)
    {
        entity.UpdatedAt = DateTime.UtcNow;
        entity.UpdatedBy = caller.Actor.Name;
    }
}
