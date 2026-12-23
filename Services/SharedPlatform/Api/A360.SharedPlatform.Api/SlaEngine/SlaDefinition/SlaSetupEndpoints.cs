using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;
using A360.SharedPlatform.Api.CalendarEngine.Shared;
using A360.SharedPlatform.Repository.CalendarEngine.WorkingCalendar;

namespace A360.SharedPlatform.Api.SlaEngine.SlaDefinition;

public sealed record SaveSlaTargetsRequest(List<SlaPriorityTarget>? Targets);

public sealed record AddSlaEscalationLevelRequest(int? Trigger, string? Notify, string? Channel, string? Action);

/// <param name="TimeZone">The time zone the hours are in; left out: unchanged.</param>
public sealed record SaveSlaCalendarRequest(List<SlaWorkDay>? Week, bool? PauseOutsideHours, string? TimeZone);

public sealed record AddSlaHolidayRequest(string? Date, string? Name);

/// <param name="Targets">One row per priority; the engine's defaults until <paramref name="TargetsSaved"/>.</param>
/// <param name="TimeZone">None: not chosen yet.</param>
public sealed record SlaSetupView(
    IReadOnlyList<SlaPriorityTarget> Targets, bool TargetsSaved, IReadOnlyList<SlaEscalationLevel> Escalation, IReadOnlyList<SlaWorkDay> Week,
    IReadOnlyList<SlaHoliday> Holidays, bool PauseOutsideHours, string? TimeZone);

/// <summary>
/// The configuration tabs shared by the SLA screens: SLA Rules &amp; Targets, Escalation Matrix and SLA Calendar. Clocks
/// already running keep the due times they have. Shared Platform Services permissions.
/// </summary>
public static class SlaSetupEndpoints
{
    public const int MaxLevels = 10;
    public const int MaxHolidays = 500;

    public static void MapSlaSetupEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/sla-engine/setup").WithTags("SLA Engine · Setup");
        group.MapGet("", GetAsync).WithName("GetSlaSetup");
        group.MapGet("/options", OptionsAsync).WithName("GetSlaSetupOptions");
        group.MapPut("/targets", SaveTargetsAsync).WithName("SaveSlaPriorityTargets");
        group.MapPost("/escalation", AddLevelAsync).WithName("AddSlaEscalationLevel");
        group.MapDelete("/escalation/{level:int}", RemoveLevelAsync).WithName("RemoveSlaEscalationLevel");
        group.MapPut("/calendar", SaveCalendarAsync).WithName("SaveSlaCalendar");
        group.MapPost("/holidays", AddHolidayAsync).WithName("AddSlaHoliday");
        group.MapDelete("/holidays/{date}", RemoveHolidayAsync).WithName("RemoveSlaHoliday");
    }

    internal static Task<IResult> GetAsync(
        HttpContext context, SlaSetupRepository setups, CalendarSettingsRepository calendarSettings, SlaEngineSettings settings, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var setup = await setups.InForceAsync(caller.ClientId, cancellationToken) ?? new SlaSetup();
            var zone = setup.TimeZone ?? (await calendarSettings.GetForAsync(caller.ClientId, cancellationToken))?.TimeZone;
            return Results.Ok(View(setup, settings) with { TimeZone = zone });
        }, A360Actions.View);

    /// <summary>What the tabs and the Reassign Owner list offer: roles, channels, active users, and the compliance the business aims for.</summary>
    internal static Task<IResult> OptionsAsync(
        HttpContext context, PlatformUsers users, SlaEngineSettings settings, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async _ =>
        {
            var people = await users.SearchAsync(null, 200, cancellationToken);
            return Results.Ok(new
            {
                // Roles people really have come first: a role nobody has reaches nobody.
                Roles = SlaText.List(new[] { SlaEscalationLevel.Assignees }.Concat(people.Select(p => p.Role).OfType<string>().Order()).Concat(settings.EscalationRoles)),
                Channels = SlaEscalationChannels.All,
                People = people.Select(p => new { p.Key, Name = p.Name ?? p.UserName ?? p.Key }),
                settings.ComplianceTargetPercent
            });
        }, A360Actions.View);

    internal static Task<IResult> SaveTargetsAsync(
        SaveSlaTargetsRequest request, HttpContext context, SlaSetupRepository setups, SlaEngineSettings settings, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        ChangeAsync(context, setups, settings, currentUser, access, eventLogger, "Priority targets", setup =>
        {
            var errors = new List<string>();
            var rows = new List<SlaPriorityTarget>();
            foreach (var row in request.Targets ?? [])
            {
                var priority = SlaPriorityLevels.All.FirstOrDefault(p => p.Equals(row.Priority?.Trim(), StringComparison.OrdinalIgnoreCase));
                if (priority is null) errors.Add($"Priority is one of {string.Join(", ", SlaPriorityLevels.All)}");
                else if (rows.Any(r => r.Priority == priority)) errors.Add($"{priority} is given twice");
                else if (row.ResponseMinutes < 1 || row.ResolutionMinutes < 1) errors.Add($"{priority}: targets must be greater than zero");
                else if (row.ResolutionMinutes > 525600) errors.Add($"{priority}: a target is at most 365 days");
                else if (row.ResolutionMinutes < row.ResponseMinutes) errors.Add($"{priority}: resolution target must not be shorter than the response target");
                else if (row.AtRiskPercent is < 10 or > 100) errors.Add($"{priority}: at-risk threshold must be between 10% and 100%");
                else
                {
                    row.Priority = priority;
                    rows.Add(row);
                }
            }

            if (rows.Count == 0 && errors.Count == 0) errors.Add("Give the targets of at least one priority");
            if (errors.Count == 0) setup.Targets = [.. rows.OrderBy(r => Array.IndexOf(SlaPriorityLevels.All, r.Priority))];
            return ("Targets", errors);
        }, cancellationToken);

    internal static Task<IResult> AddLevelAsync(
        AddSlaEscalationLevelRequest request, HttpContext context, SlaSetupRepository setups, SlaEngineSettings settings, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        ChangeAsync(context, setups, settings, currentUser, access, eventLogger, "Escalation matrix", setup =>
        {
            var errors = new List<string>();
            var last = setup.Escalation.LastOrDefault()?.Trigger ?? 0;
            var channel = SlaEscalationChannels.All.FirstOrDefault(c => c.Equals(request.Channel?.Trim() ?? SlaEscalationChannels.Email, StringComparison.OrdinalIgnoreCase));
            var notify = SlaText.Clean(request.Notify);
            var action = SlaText.Clean(request.Action);
            if (setup.Escalation.Count >= MaxLevels) errors.Add($"At most {MaxLevels} levels");
            if (request.Trigger is not { } trigger || trigger <= last || trigger > 1000) errors.Add($"The trigger must be above the previous level ({last}%) and at most 1000%");
            if (notify is null || notify.Length > 100) errors.Add("Select who to notify");
            if (channel is null) errors.Add($"Channel is one of {string.Join(", ", SlaEscalationChannels.All)}");
            if (action is null || action.Length > 300) errors.Add("Describe the action (at most 300 characters)");
            if (errors.Count == 0)
            {
                setup.Escalation.Add(new SlaEscalationLevel
                {
                    Level = setup.Escalation.Count + 1, Trigger = request.Trigger!.Value, Notify = notify!, Channel = channel!, Action = action!
                });
            }

            return ("Escalation", errors);
        }, cancellationToken);

    internal static Task<IResult> RemoveLevelAsync(
        int level, HttpContext context, SlaSetupRepository setups, SlaEngineSettings settings, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        ChangeAsync(context, setups, settings, currentUser, access, eventLogger, "Escalation matrix", setup =>
        {
            if (setup.Escalation.RemoveAll(l => l.Level == level) == 0) throw PlatformException.NotFound($"There is no escalation level {level}.");
            for (var i = 0; i < setup.Escalation.Count; i++) setup.Escalation[i].Level = i + 1;
            return ("Escalation", []);
        }, cancellationToken);

    internal static Task<IResult> SaveCalendarAsync(
        SaveSlaCalendarRequest request, HttpContext context, SlaSetupRepository setups, SlaEngineSettings settings, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        ChangeAsync(context, setups, settings, currentUser, access, eventLogger, "SLA calendar", setup =>
        {
            var errors = new List<string>();
            var week = new List<SlaWorkDay>();
            foreach (var name in CalendarText.Days)
            {
                var day = request.Week?.FirstOrDefault(d => CalendarText.CanonicalDay(d.Day) == name)
                          ?? new SlaWorkDay { Day = name, Start = "08:00", End = "18:00" };  // a day left out is closed
                day.Day = name;
                if (!CalendarText.TryMinutes(day.Start, out var start) || !CalendarText.TryMinutes(day.End, out var end)) errors.Add($"{name}: times are HH:mm");
                else if (day.Working && end <= start) errors.Add($"{name}: end time must be after start time");
                week.Add(day);
            }

            var pause = request.PauseOutsideHours ?? setup.PauseOutsideHours;
            var zone = SlaText.Clean(request.TimeZone) ?? setup.TimeZone;
            if (zone is not null && !CalendarText.TryZone(zone, out _)) errors.Add($"\"{zone}\" isn't a known time zone");
            if (pause && !week.Any(d => d.Working)) errors.Add("Open at least one day, or clocks would never run");
            if (errors.Count == 0)
            {
                setup.Week = week;
                setup.PauseOutsideHours = pause;
                setup.TimeZone = zone ?? "UTC";
            }

            return ("Week", errors);
        }, cancellationToken);

    internal static Task<IResult> AddHolidayAsync(
        AddSlaHolidayRequest request, HttpContext context, SlaSetupRepository setups, SlaEngineSettings settings, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        ChangeAsync(context, setups, settings, currentUser, access, eventLogger, "SLA holidays", setup =>
        {
            var errors = new List<string>();
            var name = SlaText.Clean(request.Name);
            if (!CalendarText.TryDate(request.Date, out var date)) errors.Add("Date is required (yyyy-MM-dd)");
            if (name is null || name.Length > 150) errors.Add("Name is required (at most 150 characters)");
            if (setup.Holidays.Count >= MaxHolidays) errors.Add($"At most {MaxHolidays} holidays");
            var iso = date.ToString("yyyy-MM-dd");
            if (setup.Holidays.FirstOrDefault(h => h.Date == iso) is { } same) errors.Add($"{same.Name} is already on that date");
            if (errors.Count == 0) setup.Holidays = [.. setup.Holidays.Append(new SlaHoliday { Date = iso, Name = name! }).OrderBy(h => h.Date, StringComparer.Ordinal)];
            return ("Holidays", errors);
        }, cancellationToken);

    internal static Task<IResult> RemoveHolidayAsync(
        string date, HttpContext context, SlaSetupRepository setups, SlaEngineSettings settings, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        ChangeAsync(context, setups, settings, currentUser, access, eventLogger, "SLA holidays", setup =>
        {
            if (setup.Holidays.RemoveAll(h => h.Date == date.Trim()) == 0) throw PlatformException.NotFound($"There is no holiday on {date}.");
            return ("Holidays", []);
        }, cancellationToken);

    /// <summary>Changes the client's setup (starting from the shared one when it has none of its own) unless <paramref name="change"/> finds errors.</summary>
    private static Task<IResult> ChangeAsync(
        HttpContext context, SlaSetupRepository setups, SlaEngineSettings settings, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, string what, Func<SlaSetup, (string Field, List<string> Errors)> change, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var now = DateTime.UtcNow;
            var own = await setups.GetForAsync(caller.ClientId, cancellationToken);
            var shared = own is null ? await setups.InForceAsync(caller.ClientId, cancellationToken) : null;
            var setup = own ?? new SlaSetup
            {
                ClientId = caller.ClientId, TenantId = caller.TenantId, CreatedAt = now, CreatedBy = caller.Actor.Name,
                Targets = shared?.Targets ?? [], Escalation = shared?.Escalation ?? [], Week = shared?.Week ?? [], Holidays = shared?.Holidays ?? [],
                PauseOutsideHours = shared?.PauseOutsideHours ?? false, TimeZone = shared?.TimeZone
            };
            var (field, errors) = change(setup);
            if (errors.Count > 0) return Results.ValidationProblem(new Dictionary<string, string[]> { [field] = [.. errors] });

            setup.UpdatedAt = now;
            setup.UpdatedBy = caller.Actor.Name;
            if (own is null) setup = await setups.CreateAsync(setup, cancellationToken);
            else await setups.UpdateAsync(setup.Id, setup, cancellationToken);
            await eventLogger.LogAsync("SlaSetup", setup.Id, what, EventAction.Updated, cancellationToken);
            return Results.Ok(View(setup, settings));
        }, A360Actions.Edit);

    private static SlaSetupView View(SlaSetup setup, SlaEngineSettings settings) => new(
        // What applies to a priority without saved targets is what the engine does without them.
        SlaPriorityLevels.All.Select(p => setup.TargetFor(p) ?? Default(p, settings)).ToList(), setup.Targets.Count > 0, setup.Escalation,
        setup.Week.Count > 0 ? setup.Week : CalendarText.Days.Select(d => new SlaWorkDay
        {
            Day = d, Working = d != "Sunday", Start = "08:00", End = d is "Saturday" or "Sunday" ? "13:00" : "18:00"
        }).ToList(),
        setup.Holidays, setup.PauseOutsideHours, setup.TimeZone);

    private static SlaPriorityTarget Default(string priority, SlaEngineSettings settings)
    {
        var (response, resolution) = priority switch
        {
            SlaPriorityLevels.Critical => (15, 120), SlaPriorityLevels.High => (15, 240), SlaPriorityLevels.Medium => (30, 480),
            SlaPriorityLevels.Normal => (60, 1440), _ => (240, 4320)
        };
        return new SlaPriorityTarget { Priority = priority, ResponseMinutes = response, ResolutionMinutes = resolution, AtRiskPercent = settings.DefaultAtRiskPercent };
    }
}
