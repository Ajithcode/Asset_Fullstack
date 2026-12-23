using System.Globalization;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;
using A360.SharedPlatform.Api.Common;

namespace A360.SharedPlatform.Api.NotificationEngine.EventBased;

/// <summary>
/// The New Schedule form: Schedule Name, Module, Recipients, Frequency (Daily, Weekly, Monthly), Run At, Channels; the wording is
/// a template or a message. Weekly runs on DayOfWeek (today's when left out), Monthly on DayOfMonth (the 1st).
/// </summary>
public sealed record NotificationScheduleRequest(
    string? Name, string? Module, string? Frequency, string? Time, string? DayOfWeek, int? DayOfMonth, List<string>? Channels, List<string>? Recipients, string? Template,
    string? Message);

public sealed record NotificationScheduleResponse(
    string Id, string Number, string Name, string Module, string Frequency, string Time, string? DayOfWeek, int? DayOfMonth, IReadOnlyList<string> Channels,
    IReadOnlyList<string> Recipients, string? Template, string? Message, string Status, DateTime? NextRunAt, DateTime? LastRunAt, long RunCount, string? LastResult)
{
    public static NotificationScheduleResponse From(NotificationSchedule s) => new(
        s.Id, s.Number, s.Name, s.Module, s.Frequency, s.Time, s.DayOfWeek, s.DayOfMonth, s.Channels.Select(NotificationCatalog.ChannelLabel).ToList(), s.Recipients,
        s.TemplateCode, s.Message, s.Status ?? NotificationScheduleStatus.Active, s.NextRunAt, s.LastRunAt, s.RunCount, s.LastResult);
}

/// <summary>Schedule-Based tab: notifications that go out by the clock. View / create / edit / delete permissions as elsewhere.</summary>
public static class NotificationScheduleEndpoints
{
    private const string Route = "/api/notification-engine/schedules";
    private const string EntityName = "NotificationSchedule";

    public static void MapNotificationScheduleEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup(Route).WithTags("Notification Engine · Schedule-Based");
        group.MapGet("", ListAsync).WithName("GetNotificationSchedules");
        group.MapPost("", CreateAsync).WithName("CreateNotificationSchedule");
        group.MapPut("/{id}", UpdateAsync).WithName("UpdateNotificationSchedule");
        group.MapPost("/{id}/status", StatusAsync).WithName("SetNotificationScheduleStatus");
        group.MapDelete("/{id}", DeleteAsync).WithName("DeleteNotificationSchedule");
    }

    private static Task<IResult> ListAsync(
        HttpContext context, NotificationScheduleRepository schedules, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok((await schedules.SearchAsync(caller.ClientId, cancellationToken)).Select(NotificationScheduleResponse.From)), A360Actions.View);

    private static Task<IResult> CreateAsync(
        NotificationScheduleRequest request, HttpContext context, NotificationScheduleRepository schedules, NotificationTemplateRepository templates,
        NotificationChannelRules rules, NotificationNumbers numbers, PlatformUsers users, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var now = DateTime.UtcNow;
            var schedule = new NotificationSchedule
            {
                Status = NotificationScheduleStatus.Active, ClientId = caller.ClientId, TenantId = caller.TenantId, CreatedAt = now, CreatedBy = caller.Actor.Name
            };
            var zone = await rules.ZoneAsync(caller.ClientId, cancellationToken);
            if (await ApplyAsync(schedule, request, schedules, templates, users, caller, zone, now, cancellationToken) is { Count: > 0 } errors)
            {
                return Results.ValidationProblem(errors);
            }

            schedule.Number = await numbers.ScheduleAsync(caller.ClientId, cancellationToken);
            schedule = await schedules.CreateAsync(schedule, cancellationToken);
            await eventLogger.LogAsync(EntityName, schedule.Id, $"{schedule.Number} {schedule.Name}", EventAction.Created, cancellationToken);
            return Results.Created($"{Route}/{schedule.Id}", NotificationScheduleResponse.From(schedule));
        }, A360Actions.Create);

    private static Task<IResult> UpdateAsync(
        string id, NotificationScheduleRequest request, HttpContext context, NotificationScheduleRepository schedules, NotificationTemplateRepository templates,
        NotificationChannelRules rules, PlatformUsers users, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await schedules.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } schedule) return Results.NotFound();
            var zone = await rules.ZoneAsync(schedule.ClientId, cancellationToken);
            if (await ApplyAsync(schedule, request, schedules, templates, users, caller, zone, DateTime.UtcNow, cancellationToken) is { Count: > 0 } errors)
            {
                return Results.ValidationProblem(errors);
            }

            return await SaveAsync(schedule, schedules, caller, eventLogger, cancellationToken);
        }, A360Actions.Edit);

    /// <summary>Pauses or resumes; a resumed schedule goes on with its next time from now, without making up for runs in between.</summary>
    private static Task<IResult> StatusAsync(
        string id, NotificationRuleStatusRequest request, HttpContext context, NotificationScheduleRepository schedules, NotificationChannelRules rules,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await schedules.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } schedule) return Results.NotFound();
            var status = NotificationScheduleStatus.All.FirstOrDefault(s => s.Equals(request.Status?.Trim(), StringComparison.OrdinalIgnoreCase));
            if (status is null) return Results.ValidationProblem(new Dictionary<string, string[]> { ["Status"] = ["Status is Active or Paused"] });
            if (status == schedule.Status) return Results.Ok(NotificationScheduleResponse.From(schedule));
            schedule.Status = status;
            schedule.NextRunAt = status == NotificationScheduleStatus.Paused ? null
                : NotificationScheduleService.NextRun(schedule, await rules.ZoneAsync(schedule.ClientId, cancellationToken), DateTime.UtcNow);
            return await SaveAsync(schedule, schedules, caller, eventLogger, cancellationToken);
        }, A360Actions.Edit);

    private static Task<IResult> DeleteAsync(
        string id, HttpContext context, NotificationScheduleRepository schedules, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await schedules.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } schedule) return Results.NotFound();
            schedule.IsDeleted = true;
            schedule.Status = NotificationScheduleStatus.Paused;
            schedule.NextRunAt = null;
            schedule.UpdatedAt = DateTime.UtcNow;
            schedule.UpdatedBy = caller.Actor.Name;
            await schedules.UpdateAsync(schedule.Id, schedule, cancellationToken);
            await eventLogger.LogAsync(EntityName, schedule.Id, $"{schedule.Number} {schedule.Name}", EventAction.Deleted, cancellationToken);
            return Results.NoContent();
        }, A360Actions.Delete);

    private static async Task<IResult> SaveAsync(
        NotificationSchedule schedule, NotificationScheduleRepository schedules, PlatformCaller caller, IEventLogger eventLogger, CancellationToken cancellationToken)
    {
        schedule.UpdatedAt = DateTime.UtcNow;
        schedule.UpdatedBy = caller.Actor.Name;
        await schedules.UpdateAsync(schedule.Id, schedule, cancellationToken);
        await eventLogger.LogAsync(EntityName, schedule.Id, $"{schedule.Number} {schedule.Name}", EventAction.Updated, cancellationToken);
        return Results.Ok(NotificationScheduleResponse.From(schedule));
    }

    /// <summary>Checks the form, copies it onto <paramref name="schedule"/> and works out its next run; the errors by field (none: applied).</summary>
    public static async Task<Dictionary<string, string[]>> ApplyAsync(
        NotificationSchedule schedule, NotificationScheduleRequest request, NotificationScheduleRepository schedules, NotificationTemplateRepository templates,
        PlatformUsers users, PlatformCaller caller, TimeZoneInfo zone, DateTime now, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        var name = request.Name?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > 150) errors["Name"] = ["Schedule name is required (at most 150 characters)"];
        else if (await schedules.NameTakenAsync(name, caller.ClientId, schedule.Id, cancellationToken)) errors["Name"] = [$"A schedule named \"{name}\" already exists"];
        if (string.IsNullOrWhiteSpace(request.Module) || request.Module.Trim().Length > 100) errors["Module"] = ["Module is required"];
        var frequency = NotificationScheduleFrequencies.All.FirstOrDefault(f => f.Equals(request.Frequency?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (frequency is null) errors["Frequency"] = ["Frequency is Daily, Weekly or Monthly"];
        if (!TimeOnly.TryParseExact(request.Time, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)) errors["Time"] = ["Run At is a time (HH:mm)"];
        var day = string.IsNullOrWhiteSpace(request.DayOfWeek) ? schedule.DayOfWeek ?? NotificationChannelRules.Local(now, zone).DayOfWeek.ToString()
            : Enum.GetNames<DayOfWeek>().FirstOrDefault(d => d.Equals(request.DayOfWeek.Trim(), StringComparison.OrdinalIgnoreCase));
        if (day is null) errors["DayOfWeek"] = ["Day is Monday to Sunday"];
        if (request.DayOfMonth is < 1 or > 28) errors["DayOfMonth"] = ["The day of the month is 1 to 28"];
        var channels = (request.Channels ?? []).Select(NotificationCatalog.Channel).ToList();
        if (channels.Count == 0 || channels.Any(c => c is null)) errors["Channels"] = ["Pick at least one channel: Email, SMS, In-App"];
        var recipients = NotificationRecipientParser.Split(request.Recipients);
        if (recipients.Count is 0 or > 200) errors["Recipients"] = ["Name 1 to 200 recipients"];
        else if ((await NotificationRecipientParser.ClassifyAsync(recipients, users, cancellationToken)).Groups.FirstOrDefault(g => !NotificationRecipientGroups.Teams.Contains(g)) is { } relative)
            errors["Recipients"] = [$"{relative} is only known for an event; name a person, role or address"];
        if (request.Message?.Length > 2000) errors["Message"] = ["The message is at most 2000 characters"];
        NotificationTemplate? template = null;
        if (!string.IsNullOrWhiteSpace(request.Template) && (template = await templates.GetByCodeAsync(request.Template, caller.ClientId, cancellationToken)) is null)
            errors["Template"] = [$"There is no template {request.Template.Trim()}"];
        if (errors.Count > 0) return errors;

        schedule.Name = name!;
        schedule.Module = request.Module!.Trim();
        schedule.Frequency = frequency!;
        schedule.Time = request.Time!;
        schedule.DayOfWeek = frequency == NotificationScheduleFrequencies.Weekly ? day : null;
        schedule.DayOfMonth = frequency == NotificationScheduleFrequencies.Monthly ? request.DayOfMonth ?? schedule.DayOfMonth ?? 1 : null;
        schedule.Channels = NotificationChannelNames.All.Where(channels.Contains).ToList();
        schedule.Recipients = recipients;
        schedule.TemplateCode = template?.Code;
        schedule.Message = string.IsNullOrWhiteSpace(request.Message) ? null : request.Message.Trim();
        schedule.NextRunAt = schedule.Status == NotificationScheduleStatus.Paused ? null : NotificationScheduleService.NextRun(schedule, zone, now);
        return errors;
    }
}
