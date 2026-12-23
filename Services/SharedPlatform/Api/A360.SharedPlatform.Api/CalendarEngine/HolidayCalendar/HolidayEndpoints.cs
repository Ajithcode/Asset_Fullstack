using System.Globalization;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;

namespace A360.SharedPlatform.Api.CalendarEngine.HolidayCalendar;

/// <summary>
/// A holiday from the Holiday Calendar screen. It goes into <paramref name="HolidayCalendarId"/>, or else the client's
/// holiday calendar for <paramref name="Region"/> (created when there is none). On update, a field left out stays as it is.
/// </summary>
/// <param name="Date">Holiday Date, yyyy-MM-dd.</param>
/// <param name="Type">Public Holiday, Organization Holiday or Optional Holiday ("Public", "Organization", "Optional").</param>
/// <param name="ApplicableTo">All (the region), Organization, Site, Department, Team (with ids / names); default All.</param>
/// <param name="Status">Active or Cancelled (cancelled: listed, closes no day).</param>
/// <param name="Days">Days it lasts (default 1).</param>
public sealed record SaveHolidayRequest(
    string? HolidayCalendarId, string? Region, string? Name, string? Date, string? Type, List<CalendarTarget>? ApplicableTo, string? Description,
    string? Status = null, int? Days = null, bool? RecursAnnually = null);

/// <summary>A row of the Holiday List for a year.</summary>
public sealed record HolidayRow(
    string HolidayCalendarId, string HolidayCalendarCode, string HolidayCalendarName, string? Region, string Key, DateOnly Date, string DayOfWeek, string Name,
    string Type, IReadOnlyList<CalendarTarget> ApplicableTo, string ApplicableToLabel, string Status, string? Description, int Days, bool RecursAnnually,
    bool ClosesDay);

/// <summary>Linked Calendars: whether a working calendar takes the holiday as a day off.</summary>
public sealed record LinkHolidayRequest(bool Linked);

public sealed record HolidayCards(int Total, int Public, int Organization, int Optional, int Cancelled);

/// <summary>
/// Holiday Calendar screen: the holidays of a year for a country / region, one by one (the lists behind them are the
/// holiday calendars at /api/calendar-engine/holiday-calendars). Needs the Shared Platform Services permissions.
/// </summary>
public static class HolidayEndpoints
{
    private const string Entity = "Holiday";

    public static void MapHolidayEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/calendar-engine/holidays").WithTags("Calendar Engine · Holiday Calendar");
        group.MapGet("", SearchAsync).WithName("GetHolidays");
        group.MapGet("/summary", SummaryAsync).WithName("GetHolidaySummary");
        group.MapGet("/options", OptionsAsync).WithName("GetHolidayOptions");
        group.MapGet("/{holidayCalendarId}/{key}", GetAsync).WithName("GetHoliday");
        group.MapPost("", CreateAsync).WithName("CreateHoliday");
        group.MapPut("/{holidayCalendarId}/{key}", UpdateAsync).WithName("UpdateHoliday");
        group.MapDelete("/{holidayCalendarId}/{key}", DeleteAsync).WithName("DeleteHoliday");
        group.MapPut("/{holidayCalendarId}/{key}/calendars/{calendarId}", LinkAsync).WithName("LinkHolidayToWorkingCalendar");
    }

    /// <summary>
    /// Applies one holiday to a working calendar, or takes it off. A calendar takes whole holiday calendars, so linking the
    /// first holiday adds its holiday calendar with the others left out, and taking off the last one removes it. Holidays
    /// added to the holiday calendar later apply to every working calendar that has it.
    /// </summary>
    internal static Task<IResult> LinkAsync(
        string holidayCalendarId, string key, string calendarId, LinkHolidayRequest request, HttpContext context, HolidayListRepository lists,
        WorkCalendarRepository calendars, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await lists.GetVisibleAsync(holidayCalendarId, caller.ClientId, cancellationToken) is not { } list
                || list.Holidays.FirstOrDefault(h => h.Key == key) is not { } holiday
                || await calendars.GetVisibleAsync(calendarId, caller.ClientId, cancellationToken) is not { } calendar
                || (calendar.ClientId != caller.ClientId && !caller.Actor.FullAccess))
            {
                return Results.NotFound();
            }

            var reference = WorkCalendar.HolidayRef(list.Id, key);
            var hasList = calendar.HolidayCalendarCodes.Contains(list.Code, StringComparer.OrdinalIgnoreCase);
            if (request.Linked == (hasList && !calendar.ExcludedHolidays.Contains(reference)))
            {
                return Results.Ok(calendar);
            }

            var all = list.Holidays.Select(h => WorkCalendar.HolidayRef(list.Id, h.Key)).ToList();
            if (request.Linked)
            {
                if (!hasList)
                {
                    calendar.HolidayCalendarCodes.Add(list.Code);
                    calendar.ExcludedHolidays = [.. calendar.ExcludedHolidays.Union(all)];
                }

                calendar.ExcludedHolidays.Remove(reference);
            }
            else
            {
                calendar.ExcludedHolidays.Add(reference);
                if (all.All(calendar.ExcludedHolidays.Contains))
                {
                    calendar.HolidayCalendarCodes.RemoveAll(c => c.Equals(list.Code, StringComparison.OrdinalIgnoreCase));
                    calendar.ExcludedHolidays.RemoveAll(all.Contains);
                }
            }

            if (list.ClientId == caller.ClientId || caller.Actor.FullAccess)  // a shared list's history isn't the client's to write
            {
                holiday.History.Add(new CalendarAuditEntry
                {
                    At = DateTime.UtcNow, Action = request.Linked ? "Linked" : "Unlinked", By = caller.Actor.Name,
                    Remarks = $"{(request.Linked ? "Linked to" : "Unlinked from")} {calendar.Name}"
                });
                if (await SaveAsync(list, caller, lists, cancellationToken) is { } conflict) return conflict;
            }

            calendar.History.Add(new CalendarAuditEntry
            {
                At = DateTime.UtcNow, Action = "Updated", By = caller.Actor.Name, Remarks = $"Holiday {holiday.Name} {(request.Linked ? "applied" : "removed")}"
            });
            calendar.UpdatedAt = DateTime.UtcNow;
            calendar.UpdatedBy = caller.Actor.Name;
            await calendars.UpdateAsync(calendar.Id, calendar, cancellationToken);
            await eventLogger.LogAsync("WorkingCalendar", calendar.Id, $"{calendar.Code} {calendar.Name}", EventAction.Updated, cancellationToken);
            return Results.Ok(calendar);
        }, A360Actions.Edit);

    /// <summary>The Holiday List: the holidays falling in a year (this year by default) for a region; filter by type, status; search.</summary>
    internal static Task<IResult> SearchAsync(
        int? year, string? region, string? holidayCalendarId, string? type, string? status, string? search, HttpContext context, HolidayListRepository lists,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var y = year ?? DateTime.UtcNow.Year;
            if (y is < 1900 or > 2200)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["Year"] = ["Year is 1900 to 2200"] });
            }

            var wantedType = type is null ? null : HolidayTypes.Of(type);
            var rows = (await RowsAsync(lists, caller.ClientId, y, region, holidayCalendarId, cancellationToken))
                .Where(r => type is null || r.Type == wantedType)
                .Where(r => status is null || r.Status.Equals(status.Trim(), StringComparison.OrdinalIgnoreCase))
                .Where(r => string.IsNullOrWhiteSpace(search) || r.Name.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase)
                            || (r.Description?.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase) ?? false))
                .ToList();
            return Results.Ok(new { Year = y, Region = CalendarText.Clean(region), Items = rows, Total = rows.Count });
        }, A360Actions.View);

    /// <summary>The cards: Total Holidays, Public, Organization, Optional, Cancelled / Excluded.</summary>
    internal static Task<IResult> SummaryAsync(
        int? year, string? region, string? holidayCalendarId, HttpContext context, HolidayListRepository lists, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var rows = await RowsAsync(lists, caller.ClientId, year ?? DateTime.UtcNow.Year, region, holidayCalendarId, cancellationToken);
            var active = rows.Where(r => r.Status != HolidayStatus.Cancelled).ToList();
            return Results.Ok(new HolidayCards(rows.Count, active.Count(r => r.Type == HolidayTypes.Public), active.Count(r => r.Type == HolidayTypes.Organization),
                active.Count(r => r.Type == HolidayTypes.Optional), rows.Count(r => r.Status == HolidayStatus.Cancelled)));
        }, A360Actions.View);

    internal static Task<IResult> OptionsAsync(
        HttpContext context, HolidayListRepository lists, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var year = DateTime.UtcNow.Year;
            return Results.Ok(new
            {
                Types = new[]
                {
                    new { Value = HolidayTypes.Public, Label = "Public Holiday" },
                    new { Value = HolidayTypes.Organization, Label = "Organization Holiday" },
                    new { Value = HolidayTypes.Optional, Label = "Optional Holiday" }
                },
                Statuses = HolidayStatus.All,
                ApplicableTo = CalendarTargetTypes.Kinds,
                Regions = await lists.RegionsAsync(caller.ClientId, cancellationToken),
                Years = Enumerable.Range(year - 1, 4)
            });
        }, A360Actions.View);

    /// <summary>A holiday with its Applicability, Linked Calendars (working calendars that take its days off) and Audit History.</summary>
    internal static Task<IResult> GetAsync(
        string holidayCalendarId, string key, int? year, HttpContext context, HolidayListRepository lists, WorkCalendarRepository calendars,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await lists.GetVisibleAsync(holidayCalendarId, caller.ClientId, cancellationToken) is not { } list
                || list.Holidays.FirstOrDefault(h => h.Key == key) is not { } holiday)
            {
                return Results.NotFound();
            }

            return Results.Ok(await DetailAsync(list, holiday, year, calendars, cancellationToken));
        }, A360Actions.View);

    internal static Task<IResult> CreateAsync(
        SaveHolidayRequest request, HttpContext context, HolidayListRepository lists, WorkCalendarRepository calendars, CalendarNumbers numbers,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var region = CalendarText.Clean(request.Region);
            HolidayList? list = null;
            if (CalendarText.Clean(request.HolidayCalendarId) is { } listId)
            {
                list = await lists.GetVisibleAsync(listId, caller.ClientId, cancellationToken);
                if (list is null || (list.ClientId != caller.ClientId && !caller.Actor.FullAccess))
                {
                    return Results.ValidationProblem(new Dictionary<string, string[]> { ["HolidayCalendarId"] = ["There is no such holiday calendar of yours"] });
                }
            }
            else if (region is null)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["Region"] = ["Choose the country / region (or a holiday calendar)"] });
            }
            else if (region.Length > 100)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["Region"] = ["Region is at most 100 characters"] });
            }
            else
            {
                list = (await lists.SearchAsync(caller.ClientId, null, region, null, cancellationToken))
                    .Where(l => l.ClientId == caller.ClientId).OrderByDescending(l => l.Status == HolidayListStatus.Active).FirstOrDefault();
            }

            var now = DateTime.UtcNow;
            var holiday = new Holiday { Key = Guid.NewGuid().ToString("N")[..10] };
            if (Apply(holiday, request, true) is { Count: > 0 } errors)
            {
                return Results.ValidationProblem(errors);
            }

            holiday.History.Add(new CalendarAuditEntry { At = now, Action = "Created", By = caller.Actor.Name, Remarks = $"{holiday.Name} on {holiday.Date}" });
            if (list is null)
            {
                // The region's first holiday: its holiday calendar is created with it.
                list = await lists.CreateAsync(new HolidayList
                {
                    Code = await numbers.HolidaysAsync(caller.ClientId, cancellationToken), Name = $"Holidays – {region}", Region = region, Holidays = [holiday],
                    Status = HolidayListStatus.Active, ClientId = caller.ClientId, TenantId = caller.TenantId, CreatedAt = now, CreatedBy = caller.Actor.Name,
                    UpdatedAt = now, UpdatedBy = caller.Actor.Name
                }, cancellationToken);
            }
            else
            {
                if (Duplicate(list, holiday) is { } same)
                {
                    return Results.Conflict(new { message = $"{list.Code} already has {same.Name} on {same.Date}." });
                }

                list.Holidays = [.. list.Holidays.Append(holiday).OrderBy(h => h.Date, StringComparer.Ordinal)];
                if (await SaveAsync(list, caller, lists, cancellationToken) is { } conflict) return conflict;
            }

            await eventLogger.LogAsync(Entity, $"{list.Id}:{holiday.Key}", $"{list.Code} {holiday.Name}", EventAction.Created, cancellationToken);
            return Results.Created($"/api/calendar-engine/holidays/{list.Id}/{holiday.Key}",
                await DetailAsync(list, holiday, null, calendars, cancellationToken));
        }, A360Actions.Create);

    internal static Task<IResult> UpdateAsync(
        string holidayCalendarId, string key, SaveHolidayRequest request, HttpContext context, HolidayListRepository lists, WorkCalendarRepository calendars,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await lists.GetVisibleAsync(holidayCalendarId, caller.ClientId, cancellationToken) is not { } list
                || (list.ClientId != caller.ClientId && !caller.Actor.FullAccess)
                || list.Holidays.FirstOrDefault(h => h.Key == key) is not { } holiday)
            {
                return Results.NotFound();
            }

            var before = (holiday.Name, holiday.Date, holiday.Type, holiday.Status, holiday.Description, holiday.Days, holiday.RecursAnnually,
                Applicable: CalendarText.TargetsLabel(holiday.ApplicableTo, null));
            if (Apply(holiday, request, false) is { Count: > 0 } errors)
            {
                return Results.ValidationProblem(errors);
            }

            if (Duplicate(list, holiday) is { } same)
            {
                return Results.Conflict(new { message = $"{list.Code} already has {same.Name} on {same.Date}." });
            }

            var changes = new List<string>();
            if (before.Name != holiday.Name) changes.Add($"name {before.Name} → {holiday.Name}");
            if (before.Date != holiday.Date) changes.Add($"date {before.Date} → {holiday.Date}");
            if (before.Type != holiday.Type) changes.Add($"type {before.Type} → {holiday.Type}");
            if (before.Days != holiday.Days || before.RecursAnnually != holiday.RecursAnnually) changes.Add("duration / yearly");
            if (before.Description != holiday.Description) changes.Add("description");
            if (before.Applicable != CalendarText.TargetsLabel(holiday.ApplicableTo, null)) changes.Add($"applicable to {CalendarText.TargetsLabel(holiday.ApplicableTo, null)}");
            var now = DateTime.UtcNow;
            if (changes.Count > 0) holiday.History.Add(new CalendarAuditEntry { At = now, Action = "Updated", By = caller.Actor.Name, Remarks = string.Join("; ", changes) });
            if (before.Status != holiday.Status)
                holiday.History.Add(new CalendarAuditEntry { At = now, Action = holiday.Status == HolidayStatus.Cancelled ? "Cancelled" : "Restored", By = caller.Actor.Name });

            list.Holidays = [.. list.Holidays.OrderBy(h => h.Date, StringComparer.Ordinal)];
            if (await SaveAsync(list, caller, lists, cancellationToken) is { } conflict) return conflict;
            await eventLogger.LogAsync(Entity, $"{list.Id}:{holiday.Key}", $"{list.Code} {holiday.Name}", EventAction.Updated, cancellationToken);
            return Results.Ok(await DetailAsync(list, holiday, null, calendars, cancellationToken));
        }, A360Actions.Edit);

    /// <summary>Removes the holiday (to keep it listed but working, cancel it instead).</summary>
    internal static Task<IResult> DeleteAsync(
        string holidayCalendarId, string key, HttpContext context, HolidayListRepository lists, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await lists.GetVisibleAsync(holidayCalendarId, caller.ClientId, cancellationToken) is not { } list
                || (list.ClientId != caller.ClientId && !caller.Actor.FullAccess)
                || list.Holidays.FirstOrDefault(h => h.Key == key) is not { } holiday)
            {
                return Results.NotFound();
            }

            list.Holidays = [.. list.Holidays.Where(h => h.Key != key)];
            if (await SaveAsync(list, caller, lists, cancellationToken) is { } conflict) return conflict;
            await eventLogger.LogAsync(Entity, $"{list.Id}:{holiday.Key}", $"{list.Code} {holiday.Name}", EventAction.Deleted, cancellationToken);
            return Results.NoContent();
        }, A360Actions.Delete);

    /// <summary>Each holiday falling in the year, once (its first day in the year), from the visible lists of the region.</summary>
    internal static async Task<List<HolidayRow>> RowsAsync(
        HolidayListRepository lists, string? clientId, int year, string? region, string? holidayCalendarId, CancellationToken cancellationToken)
    {
        var found = await lists.SearchAsync(clientId, null, CalendarText.Clean(region), null, cancellationToken);
        if (CalendarText.Clean(holidayCalendarId) is { } id) found = found.Where(l => l.Id == id).ToList();
        var rows = new List<HolidayRow>();
        foreach (var list in found)
        {
            foreach (var holiday in list.Holidays)
            {
                if (FirstDayIn(holiday, year) is { } date) rows.Add(Row(list, holiday, date));
            }
        }

        return rows.OrderBy(r => r.Date).ThenBy(r => r.Name).ToList();
    }

    private static DateOnly? FirstDayIn(Holiday holiday, int year)
    {
        for (var date = new DateOnly(year, 1, 1); date.Year == year; date = date.AddDays(1))
        {
            if (CalendarSchedule.Covers(holiday, date)) return date;
        }

        return null;
    }

    private static HolidayRow Row(HolidayList list, Holiday h, DateOnly date) => new(
        list.Id, list.Code, list.Name, list.Region, h.Key, date, date.DayOfWeek.ToString(), h.Name, h.Type == HolidayTypes.Company ? HolidayTypes.Organization : h.Type,
        h.ApplicableTo, CalendarText.TargetsLabel(h.ApplicableTo, list.Region), h.Status, h.Description, h.Days, h.RecursAnnually, h.ClosesDay);

    private static async Task<object> DetailAsync(HolidayList list, Holiday holiday, int? year, WorkCalendarRepository calendars, CancellationToken cancellationToken)
    {
        var date = (year is { } y ? FirstDayIn(holiday, y) : null) ?? DateOnly.ParseExact(holiday.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        return new
        {
            Holiday = Row(list, holiday, date),
            Applicability = holiday.ApplicableTo,
            LinkedCalendars = await calendars.CodesTakingHolidayAsync(list.Code, WorkCalendar.HolidayRef(list.Id, holiday.Key), cancellationToken),
            AuditHistory = holiday.History.OrderByDescending(h => h.At)
        };
    }

    /// <summary>Validates and applies the request; on update, fields left out keep their values.</summary>
    private static Dictionary<string, string[]> Apply(Holiday holiday, SaveHolidayRequest request, bool creating)
    {
        var errors = new Dictionary<string, string[]>();
        void Add(string field, string message) => errors[field] = errors.TryGetValue(field, out var list) ? [.. list, message] : [message];

        var name = request.Name is null && !creating ? holiday.Name : CalendarText.Clean(request.Name);
        if (name is null || name.Length > 150) Add("Name", "Holiday Name is required (at most 150 characters)");
        var dateText = request.Date is null && !creating ? holiday.Date : request.Date?.Trim();
        if (dateText?.Length > 10) dateText = dateText[..10];  // "2026-02-19T00:00:00" from a date picker
        if (!CalendarText.TryDate(dateText, out _)) Add("Date", "Holiday Date is required (yyyy-MM-dd)");
        var type = request.Type is null && !creating ? holiday.Type : HolidayTypes.Of(request.Type);
        if (type is null) Add("Type", "Type is Public, Organization or Optional");
        var status = request.Status is null ? (creating ? HolidayStatus.Active : holiday.Status)
            : HolidayStatus.All.FirstOrDefault(x => x.Equals(request.Status.Trim(), StringComparison.OrdinalIgnoreCase));
        if (status is null) Add("Status", "Status is Active or Cancelled");
        var description = request.Description is null && !creating ? holiday.Description : CalendarText.Clean(request.Description);
        if (description?.Length > 2000) Add("Description", "Description is at most 2000 characters");
        var days = request.Days ?? (creating ? 1 : holiday.Days);
        if (days is < 1 or > 31) Add("Days", "A holiday lasts 1 to 31 days");
        var applicable = request.ApplicableTo ?? (creating ? [new CalendarTarget { Type = CalendarTargetTypes.All }] : holiday.ApplicableTo);
        if (applicable.Count == 0) Add("ApplicableTo", "Choose what the holiday applies to");
        foreach (var error in CalendarText.CheckTargets(applicable, "Applicable To")) Add("ApplicableTo", error);
        if (errors.Count > 0)
        {
            return errors;
        }

        holiday.Name = name!;
        holiday.Date = dateText!;
        holiday.Type = type!;
        holiday.Status = status!;
        holiday.Description = description;
        holiday.Days = days;
        holiday.RecursAnnually = request.RecursAnnually ?? holiday.RecursAnnually;
        holiday.ApplicableTo = applicable;
        return errors;
    }

    private static Holiday? Duplicate(HolidayList list, Holiday holiday) =>
        list.Holidays.FirstOrDefault(h => h.Key != holiday.Key && h.Date == holiday.Date && h.Name.Equals(holiday.Name, StringComparison.OrdinalIgnoreCase));

    /// <returns>A 409 when the list was changed meanwhile, else null.</returns>
    private static async Task<IResult?> SaveAsync(HolidayList list, PlatformCaller caller, HolidayListRepository lists, CancellationToken cancellationToken)
    {
        var expected = list.UpdatedAt;
        list.UpdatedAt = DateTime.UtcNow;
        list.UpdatedBy = caller.Actor.Name;
        return await lists.ReplaceIfUnchangedAsync(list, expected, cancellationToken)
            ? null
            : Results.Conflict(new { message = $"{list.Code} was changed at the same time; reload it and try again." });
    }
}
