using A360.Domain.Notifications;
using A360.Repository.Activity;
using A360.Security;
using A360.SharedPlatform.Api.NotificationEngine.EmailSms;

namespace A360.SharedPlatform.Api.IotEngine.EventManagement;

/// <summary>What checking a rule needs.</summary>
public sealed class IotRuleLookups(IotDeviceRepository devices, IotSettingsService settings, IotPeople people)
{
    public IotSettingsService Settings => settings;

    public IotPeople People => people;

    public Task<IReadOnlyList<IotKnownMetric>> MetricsAsync(string? clientId, CancellationToken cancellationToken) => devices.MetricsAsync(clientId, cancellationToken);
}

/// <summary>Escalation &amp; SLA: events nobody took on in time go to the next level's people.</summary>
public sealed class IotEscalationService(IotClientSettingsRepository clients, IotEventRepository events, IotEventService service, TimeProvider? clock = null)
{
    private const int BatchSize = 200;

    public async Task<int> ScanAsync(CancellationToken cancellationToken)
    {
        var now = (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;
        var count = 0;
        foreach (var client in (await clients.AllAsync(cancellationToken)).Where(c => c.Events.Escalation.Count > 0))
        {
            var levels = client.Events.Escalation;
            foreach (var iotEvent in await events.ToEscalateAsync(client.ClientId, client.Events.EscalationFrom, now.AddMinutes(-levels[0].AfterMinutes), levels.Count, BatchSize, cancellationToken))
            {
                var due = levels.Count(l => iotEvent.RaisedAt.AddMinutes(l.AfterMinutes) <= now);
                if (due > iotEvent.EscalationLevel && await service.EscalateToAsync(iotEvent, due, IotEventService.Actor, "Nobody acknowledged it in time.", client, cancellationToken)) count++;
            }
        }

        return count;
    }
}

public sealed record SaveIotEscalationLevel(int? AfterMinutes, List<string>? Notify);

/// <summary>Fields left out keep their value.</summary>
public sealed record SaveIotEventSettingsRequest(
    bool? InApp = null, bool? Email = null, bool? Sms = null, List<string>? Recipients = null, List<SaveIotEscalationLevel>? Escalation = null, int? LiveSeconds = null,
    int? DedupeMinutes = null, bool? AutoAcknowledgeLow = null, bool? AutoClose = null, int? OnlineDays = null, int? ArchiveDays = null);

public sealed record IotEventTypeRequest(string? Name, string? Severity);

/// <summary>Event Management screen: the event list by page, its figures, and the configuration drawer, storage and settings.</summary>
public static class IotEventScreenEndpoints
{
    private const int MaxExport = 5000;

    public static void MapIotEventScreenEndpoints(this IEndpointRouteBuilder routes)
    {
        const string Tag = "IoT Engine · Event Management";
        var group = routes.MapGroup("/api/iot-engine/events").WithTags(Tag);
        group.MapGet("/page", PageAsync).WithName("GetIotEventPage");
        group.MapGet("/overview", OverviewAsync).WithName("GetIotEventOverview");
        group.MapGet("/trend", TrendAsync).WithName("GetIotEventTrend");
        group.MapPost("/archive-resolved", ArchiveAsync).WithName("ArchiveResolvedIotEvents");

        var settings = routes.MapGroup("/api/iot-engine/event-settings").WithTags(Tag);
        settings.MapGet("", SettingsAsync).WithName("GetIotEventSettings");
        settings.MapPut("", SaveSettingsAsync).WithName("SaveIotEventSettings");
        settings.MapPost("/types", AddTypeAsync).WithName("AddIotEventType");
        settings.MapDelete("/types/{name}", RemoveTypeAsync).WithName("RemoveIotEventType");

        routes.MapGet("/api/iot-engine/people", PeopleAsync).WithTags(Tag).WithName("GetIotPeople");
    }

    /// <summary>Active users and their roles, for the pickers.</summary>
    private static Task<IResult> PeopleAsync(
        HttpContext context, PlatformUsers users, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async _ =>
        {
            var people = await users.ActiveAsync(cancellationToken);
            return Results.Ok(new
            {
                Users = people.Select(p => new { p.Key, Name = p.Name ?? p.UserName ?? p.Key, p.Role }),
                Roles = people.Select(p => p.Role).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)
            });
        }, A360Actions.View);

    private static Task<IResult> PageAsync(
        string? status, string? type, string? site, string? severity, string? search, string? followUp, DateTime? from, DateTime? to, bool? archived, int? page, int? pageSize,
        HttpContext context, IotEventRepository events, IotSites sites, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var size = Math.Clamp(pageSize ?? 10, 1, MaxExport);
            var number = Math.Max(1, page ?? 1);
            var names = (await sites.ListAsync(caller.ClientId, null, 500, cancellationToken)).ToDictionary(s => s.Id, s => s.Name);
            var (items, total) = await events.PageAsync(new IotEventQuery(caller.ClientId, status, null, severity, Search: search, From: from?.ToUniversalTime(), To: to?.ToUniversalTime(),
                EventType: type, Site: site, Archived: archived == true, FollowUp: followUp), (number - 1) * size, size, cancellationToken);
            return Results.Ok(new
            {
                Items = items.Select(e => new
                {
                    e.Id, e.Number, e.EventType, e.Kind, e.Title, e.Message, e.DeviceId, e.DeviceNumber, e.DeviceKey, e.DeviceName, e.AssetId, e.AssetCode, e.Location, e.SiteId,
                    SiteName = e.SiteName ?? (e.SiteId is null ? null : names.GetValueOrDefault(e.SiteId)), e.Severity, e.Status, e.RaisedAt, e.LastOccurredAt, e.Occurrences, e.Condition,
                    e.TriggerValue, e.LastValue, e.RuleId, e.RuleName, e.Action, e.FollowUp, e.RelatedDevices, e.EscalationLevel, e.AcknowledgedBy, e.AcknowledgedAt, e.ResolvedBy, e.ResolvedAt,
                    e.Resolution, e.ArchivedAt, CanAct = IotEventService.IsRecipient(e, caller.Actor, caller.Allows(A360Actions.Edit))
                }),
                Total = total, Page = number, PageSize = size, Pages = (int)Math.Ceiling(total / (double)size)
            });
        }, A360Actions.View);

    /// <summary>
    /// The cards, events by type and by site. Without a date range: every event in the live list, with the response time of the
    /// last 7 days against the 7 days before.
    /// </summary>
    private static Task<IResult> OverviewAsync(
        DateTime? from, DateTime? to, HttpContext context, IotEventRepository events, IotSites sites, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var now = DateTime.UtcNow;
            var query = new IotEventQuery(caller.ClientId, From: from?.ToUniversalTime(), To: to?.ToUniversalTime());
            var all = await events.CountsAsync(query, cancellationToken);
            var end = query.To is { } t && t < now ? t : now;
            var start = query.From ?? end.AddDays(-7);
            var response = (await events.CountsAsync(query with { From = start, To = end }, cancellationToken)).ResponseMinutes;
            var before = (await events.CountsAsync(query with { From = start - (end - start), To = start }, cancellationToken)).ResponseMinutes;
            var names = (await sites.ListAsync(caller.ClientId, null, 500, cancellationToken)).ToDictionary(s => s.Id, s => s.Name);
            long Count(string status) => all.ByStatus.GetValueOrDefault(status);
            return Results.Ok(new
            {
                Total = all.ByStatus.Values.Sum(), Open = Count(IotEventStatus.Open), Escalated = Count(IotEventStatus.Escalated), Acknowledged = Count(IotEventStatus.Acknowledged),
                InProgress = Count(IotEventStatus.InProgress), Resolved = Count(IotEventStatus.Resolved),
                Resolved24h = await events.CountResolvedSinceAsync(caller.ClientId, now.AddHours(-24), cancellationToken),
                ResponseMinutes = Round(response), ResponseChangePercent = response is { } r && before is > 0 and var b ? Math.Round(100 * (r - b) / b, 1) : (double?)null,
                Live = await events.CountStoredAsync(caller.ClientId, false, cancellationToken), Archived = await events.CountStoredAsync(caller.ClientId, true, cancellationToken),
                ByType = (await events.GroupAsync(query, "event_type", cancellationToken)).Select(g => new { Name = g.Key ?? "No type", g.Total, g.Open, g.Critical }).OrderByDescending(g => g.Total),
                BySite = (await events.GroupAsync(query, "site_id", cancellationToken)).Select(g => new
                    { g.Key, Name = g.Key is null ? "No site" : names.GetValueOrDefault(g.Key, g.Key), g.Total, g.Open, g.Critical }).OrderByDescending(g => g.Total)
            });
        }, A360Actions.View);

    private static double? Round(double? minutes) => minutes is { } m ? Math.Round(m, 1) : null;

    /// <summary>Events raised per day and severity, oldest day first, today last.</summary>
    private static Task<IResult> TrendAsync(
        int? days, string? timeZone, HttpContext context, IotEventRepository events, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var id = IotText.Clean(timeZone) ?? "UTC";
            if (!TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone)) return Results.ValidationProblem(new Dictionary<string, string[]> { ["TimeZone"] = [$"\"{id}\" isn't a known time zone"] });
            if (!zone.HasIanaId) id = TimeZoneInfo.TryConvertWindowsIdToIanaId(zone.Id, out var iana) ? iana : "UTC";
            var count = Math.Clamp(days ?? 7, 1, 90);
            var today = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, zone).Date;
            var first = today.AddDays(1 - count);
            var rows = await events.PerDayAsync(caller.ClientId, TimeZoneInfo.ConvertTimeToUtc(first.AddHours(zone.IsInvalidTime(first) ? 1 : 0), zone), id, cancellationToken);
            var byDay = rows.ToLookup(r => r.Day);
            return Results.Ok(Enumerable.Range(0, count).Select(i =>
            {
                var day = first.AddDays(i).ToString("yyyy-MM-dd");
                long Of(params string[] severities) => byDay[day].Where(r => severities.Contains(r.Severity)).Sum(r => r.Count);
                return new
                {
                    Day = day, Critical = Of(NotificationSeverities.Critical), High = Of(NotificationSeverities.High), Medium = Of(NotificationSeverities.Medium),
                    Low = Of(NotificationSeverities.Low, NotificationSeverities.Info)
                };
            }));
        }, A360Actions.View);

    private static Task<IResult> ArchiveAsync(
        HttpContext context, IotEventRepository events, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var archived = await events.ArchiveResolvedAsync(IotEventRepository.Visible(caller.ClientId), null, DateTime.UtcNow, cancellationToken);
            if (archived > 0) await eventLogger.LogAsync("IotEvent", caller.ClientId ?? "default", $"{archived} resolved event(s)", "Archived", cancellationToken);
            return Results.Ok(new { Archived = archived });
        }, A360Actions.Edit);

    private static async Task<object> ViewAsync(IotClientSettings client, IEnumerable<INotificationChannelSender> senders, PlatformUsers users, CancellationToken cancellationToken)
    {
        var s = client.Events;
        bool Ready(string channel) => senders.Any(x => x.Channel == channel && x.Configured);
        var names = await users.NamesAsync(s.Recipients.Users.Concat(s.Escalation.SelectMany(l => l.Notify.Users)), cancellationToken);
        IEnumerable<object> People(IotAudience a) =>
            a.Roles.Select(r => new { Key = r, Name = r }).Concat(a.Users.Select(u => new { Key = u, Name = names.GetValueOrDefault(u, u) })).Concat(a.Addresses.Select(x => new { Key = x, Name = x }));
        return new
        {
            Types = s.AllTypes(), Severities = NotificationSeverities.All,
            Channels = new object[]
            {
                new { Key = "email", Name = "Email", Enabled = s.Email, Available = true, Note = Ready(NotificationChannelNames.Email) ? null : "No mail server is set up: messages are recorded as skipped" },
                new { Key = "sms", Name = "SMS", Enabled = s.Sms, Available = true, Note = Ready(NotificationChannelNames.Sms) ? null : "No SMS provider is set up: messages are recorded as skipped" },
                new { Key = "inApp", Name = "In-app alert", Enabled = s.InApp, Available = true, Note = (string?)null },
                new { Key = "push", Name = "Push notification", Enabled = false, Available = false, Note = (string?)"Not offered by the platform yet" },
                new { Key = "teams", Name = "Microsoft Teams", Enabled = false, Available = false, Note = (string?)"Not offered by the platform yet" }
            },
            Recipients = People(s.Recipients), Escalation = s.Escalation.Select((l, i) => new { Level = i + 1, l.AfterMinutes, Notify = People(l.Notify) }),
            s.LiveSeconds, s.DedupeMinutes, s.AutoAcknowledgeLow, s.AutoClose, s.OnlineDays, s.ArchiveDays, client.UpdatedAt, client.UpdatedBy
        };
    }

    private static Task<IResult> SettingsAsync(
        HttpContext context, IotSettingsService settings, IEnumerable<INotificationChannelSender> senders, PlatformUsers users, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(await ViewAsync(await settings.GetAsync(caller.ClientId, cancellationToken), senders, users, cancellationToken)), A360Actions.View);

    private static Task<IResult> SaveSettingsAsync(
        SaveIotEventSettingsRequest request, HttpContext context, IotSettingsService settings, IotPeople people, IEnumerable<INotificationChannelSender> senders, PlatformUsers users,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var errors = new IotErrors();
            if (request.LiveSeconds is < 2 or > 3600) errors.Add("LiveSeconds", "2 seconds to 1 hour");
            if (request.DedupeMinutes is < 0 or > 10080) errors.Add("DedupeMinutes", "0 (off) to 10080 minutes");
            if (request.OnlineDays is < 1 or > 3650) errors.Add("OnlineDays", "1 to 3650 days");
            if (request.ArchiveDays is < 1 or > 3650) errors.Add("ArchiveDays", "1 to 3650 days");
            IotAudience? recipients = null;
            if (request.Recipients is not null)
            {
                var (found, unknown) = await people.ClassifyAsync(request.Recipients, cancellationToken);
                if (unknown.Count > 0) errors.Add("Recipients", $"Not an active user, role or email address: {string.Join(", ", unknown)}");
                recipients = found;
            }

            List<IotEscalationLevel>? levels = null;
            if (request.Escalation is not null)
            {
                levels = [];
                if (request.Escalation.Count > 5) errors.Add("Escalation", "At most 5 levels");
                foreach (var (level, index) in request.Escalation.Select((l, i) => (l, i)))
                {
                    var (found, unknown) = await people.ClassifyAsync(level.Notify, cancellationToken);
                    var name = $"Level {index + 1}";
                    if (level.AfterMinutes is not (>= 1 and <= 10080)) errors.Add("Escalation", $"{name}: 1 to 10080 minutes");
                    else if (levels.Count > 0 && level.AfterMinutes <= levels[^1].AfterMinutes) errors.Add("Escalation", $"{name} comes after the level before it");
                    if (unknown.Count > 0) errors.Add("Escalation", $"{name}: not an active user, role or email address: {string.Join(", ", unknown)}");
                    else if (found.Users.Count + found.Roles.Count + found.Addresses.Count == 0) errors.Add("Escalation", $"{name}: say who is told");
                    levels.Add(new IotEscalationLevel { AfterMinutes = level.AfterMinutes ?? 0, Notify = found });
                }
            }

            if (errors.Count > 0) return Results.ValidationProblem(errors);
            var current = await settings.GetAsync(caller.ClientId, cancellationToken);
            var s = current.Events;
            s.InApp = request.InApp ?? s.InApp;
            s.Email = request.Email ?? s.Email;
            s.Sms = request.Sms ?? s.Sms;
            s.Recipients = recipients ?? s.Recipients;
            if (levels is not null)
            {
                if (s.Escalation.Count == 0 && levels.Count > 0) s.EscalationFrom = DateTime.UtcNow;
                s.Escalation = levels;
            }

            s.LiveSeconds = request.LiveSeconds ?? s.LiveSeconds;
            s.DedupeMinutes = request.DedupeMinutes ?? s.DedupeMinutes;
            s.AutoAcknowledgeLow = request.AutoAcknowledgeLow ?? s.AutoAcknowledgeLow;
            s.AutoClose = request.AutoClose ?? s.AutoClose;
            s.OnlineDays = request.OnlineDays ?? s.OnlineDays;
            s.ArchiveDays = request.ArchiveDays ?? s.ArchiveDays;
            await settings.SaveForAsync(current, caller, cancellationToken);
            await eventLogger.LogAsync("IotSettings", current.Id, "IoT event settings", "Updated", cancellationToken);
            return Results.Ok(await ViewAsync(current, senders, users, cancellationToken));
        }, A360Actions.Edit);

    private static Task<IResult> AddTypeAsync(
        IotEventTypeRequest request, HttpContext context, IotSettingsService settings, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var errors = new IotErrors();
            var name = IotText.Clean(request.Name);
            if (name is null or { Length: > 100 }) errors.Add("Name", "Name is required (at most 100 characters)");
            var severity = IotText.Pick(request.Severity, NotificationSeverities.All, NotificationSeverities.Medium);
            if (severity.Length == 0) errors.Add("Severity", $"Severity is one of {string.Join(", ", NotificationSeverities.All)}");
            var current = await settings.GetAsync(caller.ClientId, cancellationToken);
            var types = current.Events.AllTypes().ToList();
            if (types.Any(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) errors.Add("Name", "That event type already exists");
            else if (types.Count >= 100) errors.Add("Name", "At most 100 event types");
            if (errors.Count > 0) return Results.ValidationProblem(errors);
            types.Add(new IotEventType { Name = name!, Severity = severity });
            current.Events.Types = types;
            await settings.SaveForAsync(current, caller, cancellationToken);
            await eventLogger.LogAsync("IotSettings", current.Id, $"IoT event type {name}", "Added", cancellationToken);
            return Results.Ok(types);
        }, A360Actions.Edit);

    private static Task<IResult> RemoveTypeAsync(
        string name, HttpContext context, IotSettingsService settings, IotEventRuleRepository rules, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var current = await settings.GetAsync(caller.ClientId, cancellationToken);
            var types = current.Events.AllTypes().ToList();
            if (types.FirstOrDefault(t => t.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase)) is not { } type) return Results.NotFound();
            var used = (await rules.SearchAsync(caller.ClientId, null, null, null, null, cancellationToken)).Where(r => r.EventType == type.Name).Select(r => r.Name).ToList();
            if (used.Count > 0) return Results.Conflict(new { message = $"{type.Name} is used by {used.Count} rule(s): {string.Join(", ", used.Take(3))}." });
            types.Remove(type);
            current.Events.Types = types;
            await settings.SaveForAsync(current, caller, cancellationToken);
            await eventLogger.LogAsync("IotSettings", current.Id, $"IoT event type {type.Name}", "Removed", cancellationToken);
            return Results.Ok(types);
        }, A360Actions.Edit);
}
