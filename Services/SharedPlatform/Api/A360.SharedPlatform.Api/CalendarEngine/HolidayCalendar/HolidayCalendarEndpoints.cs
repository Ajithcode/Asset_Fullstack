using System.Text.RegularExpressions;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;

namespace A360.SharedPlatform.Api.CalendarEngine.HolidayCalendar;

public sealed record SaveHolidayCalendarRequest(string? Code, string? Name, string? Description, string? Status, string? Region, List<Holiday>? Holidays);

/// <summary>A holiday on a date of a year (a yearly or multi-day holiday gives one row per day).</summary>
public sealed record HolidayOccurrence(DateOnly Date, string DayOfWeek, string Key, string Name, string Type, bool RecursAnnually, bool ClosesDay);

/// <summary>
/// Holiday Calendar: lists of holidays that working calendars take as days off (Shared Platform Services permissions).
/// A list used by working calendars can't be deleted; set it Inactive to stop it closing days.
/// </summary>
public static class HolidayCalendarEndpoints
{
    private const string Entity = "HolidayCalendar";

    public static void MapHolidayCalendarEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/calendar-engine/holiday-calendars").WithTags("Calendar Engine · Holiday Calendar");
        group.MapGet("", SearchAsync).WithName("GetHolidayCalendars");
        group.MapGet("/options", () => Results.Ok(new { Statuses = HolidayListStatus.All, Types = HolidayTypes.All, HolidayStatuses = HolidayStatus.All }))
            .WithName("GetHolidayCalendarOptions");
        group.MapGet("/{id}", GetAsync).WithName("GetHolidayCalendar");
        group.MapGet("/{id}/holidays", OccurrencesAsync).WithName("GetHolidayCalendarYear");
        group.MapPost("", CreateAsync).WithName("CreateHolidayCalendar");
        group.MapPut("/{id}", UpdateAsync).WithName("UpdateHolidayCalendar");
        group.MapDelete("/{id}", DeleteAsync).WithName("DeleteHolidayCalendar");
    }

    private static Task<IResult> SearchAsync(
        string? status, string? region, string? search, HttpContext context, HolidayListRepository lists, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(await lists.SearchAsync(caller.ClientId, status, region, search, cancellationToken)), A360Actions.View);

    private static Task<IResult> GetAsync(
        string id, HttpContext context, HolidayListRepository lists, WorkCalendarRepository calendars, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            await lists.GetVisibleAsync(id, caller.ClientId, cancellationToken) is { } list
                ? Results.Ok(new { HolidayCalendar = list, UsedByCalendars = await calendars.CodesUsingHolidaysAsync(list.Code, cancellationToken) })
                : Results.NotFound(), A360Actions.View);

    /// <summary>The holidays falling in a year (this year when not given), date by date.</summary>
    private static Task<IResult> OccurrencesAsync(
        string id, int? year, HttpContext context, HolidayListRepository lists, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await lists.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } list)
            {
                return Results.NotFound();
            }

            var y = year ?? DateTime.UtcNow.Year;
            if (y is < 1900 or > 2200)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["Year"] = ["Year is 1900 to 2200"] });
            }

            return Results.Ok(new { list.Code, list.Name, Year = y, Holidays = Occurrences(list, y) });
        }, A360Actions.View);

    public static IReadOnlyList<HolidayOccurrence> Occurrences(HolidayList list, int year)
    {
        var result = new List<HolidayOccurrence>();
        for (var date = new DateOnly(year, 1, 1); date.Year == year; date = date.AddDays(1))
        {
            foreach (var holiday in list.Holidays.Where(h => CalendarSchedule.Covers(h, date)))
            {
                result.Add(new HolidayOccurrence(date, date.DayOfWeek.ToString(), holiday.Key, holiday.Name, holiday.Type, holiday.RecursAnnually,
                    holiday.ClosesDay));
            }
        }

        return result;
    }

    private static Task<IResult> CreateAsync(
        SaveHolidayCalendarRequest request, HttpContext context, HolidayListRepository lists, CalendarNumbers numbers, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var now = DateTime.UtcNow;
            var list = new HolidayList
            {
                Status = HolidayListStatus.Active, ClientId = caller.ClientId, TenantId = caller.TenantId, CreatedAt = now, CreatedBy = caller.Actor.Name,
                UpdatedAt = now, UpdatedBy = caller.Actor.Name
            };
            if (await ApplyAsync(list, request, lists, caller, cancellationToken) is { Count: > 0 } errors)
            {
                return Results.ValidationProblem(errors);
            }

            list.Code ??= await numbers.HolidaysAsync(caller.ClientId, cancellationToken);
            list = await lists.CreateAsync(list, cancellationToken);
            await eventLogger.LogAsync(Entity, list.Id, $"{list.Code} {list.Name}", EventAction.Created, cancellationToken);
            return Results.Created($"/api/calendar-engine/holiday-calendars/{list.Id}", list);
        }, A360Actions.Create);

    private static Task<IResult> UpdateAsync(
        string id, SaveHolidayCalendarRequest request, HttpContext context, HolidayListRepository lists, WorkCalendarRepository calendars,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await lists.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } list || (list.ClientId != caller.ClientId && !caller.Actor.FullAccess))
            {
                return Results.NotFound();
            }

            var oldCode = list.Code;
            if (await ApplyAsync(list, request, lists, caller, cancellationToken) is { Count: > 0 } errors)
            {
                return Results.ValidationProblem(errors);
            }

            if (!oldCode.Equals(list.Code, StringComparison.OrdinalIgnoreCase) && (await calendars.CodesUsingHolidaysAsync(oldCode, cancellationToken)).Count > 0)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["Code"] = ["The code can't change while working calendars use it"] });
            }

            list.UpdatedAt = DateTime.UtcNow;
            list.UpdatedBy = caller.Actor.Name;
            await lists.UpdateAsync(list.Id, list, cancellationToken);
            await eventLogger.LogAsync(Entity, list.Id, $"{list.Code} {list.Name}", EventAction.Updated, cancellationToken);
            return Results.Ok(list);
        }, A360Actions.Edit);

    private static Task<IResult> DeleteAsync(
        string id, HttpContext context, HolidayListRepository lists, WorkCalendarRepository calendars, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await lists.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } list || (list.ClientId != caller.ClientId && !caller.Actor.FullAccess))
            {
                return Results.NotFound();
            }

            var usedBy = await calendars.CodesUsingHolidaysAsync(list.Code, cancellationToken);
            if (usedBy.Count > 0)
            {
                return Results.Conflict(new
                {
                    message = $"{list.Code} is used by working calendar(s) {string.Join(", ", usedBy)}. Remove it from them, or set it Inactive so it closes no days."
                });
            }

            list.IsDeleted = true;
            list.UpdatedAt = DateTime.UtcNow;
            list.UpdatedBy = caller.Actor.Name;
            await lists.UpdateAsync(list.Id, list, cancellationToken);
            await eventLogger.LogAsync(Entity, list.Id, $"{list.Code} {list.Name}", EventAction.Deleted, cancellationToken);
            return Results.NoContent();
        }, A360Actions.Delete);

    private static async Task<Dictionary<string, string[]>> ApplyAsync(
        HolidayList list, SaveHolidayCalendarRequest request, HolidayListRepository lists, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        void Add(string field, string message) => errors[field] = errors.TryGetValue(field, out var messages) ? [.. messages, message] : [message];

        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > 150) Add("Name", "Name is required (at most 150 characters)");
        if (request.Description?.Length > 2000) Add("Description", "Description is at most 2000 characters");
        if (request.Region?.Trim().Length > 100) Add("Region", "Region is at most 100 characters");
        var code = CalendarText.Clean(request.Code);
        if (code is not null && (code.Length > 30 || !Regex.IsMatch(code, "^[A-Za-z0-9][A-Za-z0-9_-]*$")))
            Add("Code", "Code is at most 30 letters, digits, '-' or '_'");
        else if (code is not null && !code.Equals(list.Code, StringComparison.OrdinalIgnoreCase) && await lists.CodeTakenAsync(code, caller.ClientId, list.Id, cancellationToken))
            Add("Code", $"Code {code} is already used");

        var status = request.Status is null ? list.Status ?? HolidayListStatus.Active
            : HolidayListStatus.All.FirstOrDefault(s => s.Equals(request.Status.Trim(), StringComparison.OrdinalIgnoreCase));
        if (status is null) Add("Status", "Status is Active or Inactive");

        var holidays = request.Holidays ?? [];
        if (holidays.Count > 500) Add("Holidays", "At most 500 holidays");
        foreach (var holiday in holidays)
        {
            holiday.Name = holiday.Name?.Trim() ?? "";
            holiday.Key = string.IsNullOrWhiteSpace(holiday.Key) ? Guid.NewGuid().ToString("N")[..10] : holiday.Key.Trim();
            var label = holiday.Name.Length > 0 ? holiday.Name : holiday.Date;
            if (holiday.Name.Length is 0 or > 150) Add("Holidays", $"{label}: a name is required (at most 150 characters)");
            if (!CalendarText.TryDate(holiday.Date, out _)) Add("Holidays", $"{label}: \"{holiday.Date}\" isn't a date (yyyy-MM-dd)");
            else holiday.Date = holiday.Date.Trim();
            if (holiday.Days is < 1 or > 31) Add("Holidays", $"{label}: lasts 1 to 31 days");
            var type = HolidayTypes.Of(holiday.Type);
            if (type is null) Add("Holidays", $"{label}: type is one of {string.Join(", ", HolidayTypes.All)}");
            else holiday.Type = type;
            var holidayStatus = HolidayStatus.All.FirstOrDefault(t => t.Equals(holiday.Status?.Trim() ?? HolidayStatus.Active, StringComparison.OrdinalIgnoreCase));
            if (holidayStatus is null) Add("Holidays", $"{label}: status is Active or Cancelled");
            else holiday.Status = holidayStatus;
            holiday.Description = CalendarText.Clean(holiday.Description);
            if (holiday.Description?.Length > 2000) Add("Holidays", $"{label}: description is at most 2000 characters");
            holiday.ApplicableTo ??= [];
            if (holiday.ApplicableTo.Count == 0) holiday.ApplicableTo.Add(new CalendarTarget { Type = CalendarTargetTypes.All });
            foreach (var error in CalendarText.CheckTargets(holiday.ApplicableTo, label)) Add("Holidays", error);
            holiday.History = list.Holidays.FirstOrDefault(h => h.Key == holiday.Key)?.History ?? [];  // kept by the engine, not the caller
        }

        foreach (var duplicate in holidays.GroupBy(h => h.Key).Where(g => g.Count() > 1))
        {
            Add("Holidays", $"Holiday key \"{duplicate.Key}\" is used more than once");
        }

        if (errors.Count > 0)
        {
            return errors;
        }

        list.Code = code ?? list.Code!;  // null for a new list until it is numbered
        list.Name = request.Name!.Trim();
        list.Description = CalendarText.Clean(request.Description);
        list.Region = CalendarText.Clean(request.Region);
        list.Status = status;
        list.Holidays = holidays.OrderBy(h => h.Date, StringComparer.Ordinal).ToList();
        return errors;
    }
}
