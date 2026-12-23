using System.Globalization;
using A360.Domain.Entities;
using A360.Domain.Notifications;
using A360.Repository.Activity;
using A360.Repository.Outbox;
using A360.Security;

namespace A360.SharedPlatform.Api.ReportingEngine.StandardCustom;

/// <summary>A recipient as typed: a user (id, user name or email), a role, or a distribution list (code or name).</summary>
public sealed record RecipientInput(string? Type, string? Key, string? Name = null);

/// <summary>A scheduled report as typed (Scheduled Reports tab, builder step 7 "Schedule &amp; Share").</summary>
public sealed record SaveScheduleCommand(
    string? Name = null,
    string? Report = null,
    Dictionary<string, string>? Parameters = null,
    string? Frequency = null,
    string? TimeOfDay = null,
    List<string>? DaysOfWeek = null,
    int? DayOfMonth = null,
    string? TimeZone = null,
    DateTime? StartsOn = null,
    DateTime? EndsOn = null,
    int? PeriodDays = null,
    string? Format = null,
    bool? IncludeCharts = null,
    bool? IncludeSummary = null,
    bool? Detailed = null,
    List<RecipientInput>? Recipients = null,
    string? Subject = null,
    string? Message = null,
    string? Status = null);

public sealed record SaveDistributionListCommand(string? Name, string? Description, List<RecipientInput>? Members);

/// <summary>
/// Scheduled reports and Report Distribution. Anyone may schedule a report they can export, to Asset360 users, roles
/// and distribution lists; the run uses the owner's permissions as they were when the schedule was saved. Changing or
/// deleting someone else's schedule needs Shared Platform Services "edit" / "delete". People may subscribe themselves
/// to a schedule of a shared report they can read.
/// </summary>
public sealed class ReportScheduleService(
    ReportScheduleRepository schedules,
    ReportDistributionListRepository lists,
    ReportDeliveryRepository deliveries,
    ReportService reports,
    ReportRunner runner,
    ExportService exports,
    ReportingNumbers numbers,
    PlatformUsers users,
    ReportingEngineSettings settings,
    IOutbox outbox)
{
    public const string SourceModule = "Shared Platform Services";

    private static readonly string[] Days = Enum.GetNames<DayOfWeek>();

    // ── Schedules ───────────────────────────────────────────────────────────

    public async Task<(IReadOnlyList<ReportSchedule> Items, long Total)> SearchAsync(
        string? status, string? frequency, string? report, string? module, string? search, bool mine, int skip, int take, PlatformCaller caller,
        CancellationToken cancellationToken)
    {
        var everyone = !mine && (caller.Actor.FullAccess || caller.Allows(A360Actions.View));
        var keys = everyone ? null : caller.Actor.Keys.Concat(caller.Actor.Roles.Select(r => r.ToLowerInvariant())).ToList();
        var query = new ScheduleQuery(caller.ClientId, keys, ReportText.Pick(status, ReportScheduleStatus.All) ?? status, frequency, report, module, search, skip, take);
        return (await schedules.SearchAsync(query, cancellationToken), await schedules.CountAsync(query, cancellationToken));
    }

    public async Task<ReportSchedule> GetAsync(string idOrCode, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var schedule = await schedules.GetAsync(idOrCode, caller.ClientId, cancellationToken) ?? throw PlatformException.NotFound($"Schedule {idOrCode} not found");
        var involved = Owns(schedule, caller) || schedule.Recipients.Any(r => IsMe(r, caller));
        return involved || caller.Actor.FullAccess || caller.Allows(A360Actions.View) ? schedule : throw PlatformException.NotFound($"Schedule {idOrCode} not found");
    }

    public async Task<ReportSchedule> CreateAsync(SaveScheduleCommand command, PlatformCaller caller, CancellationToken cancellationToken)
    {
        if (caller.Actor.IsService) throw PlatformException.Forbidden("Schedules run as a person; sign in as one to schedule a report");
        var now = DateTime.UtcNow;
        var schedule = new ReportSchedule
        {
            ClientId = caller.ClientId, TenantId = caller.TenantId, Status = ReportScheduleStatus.Active, Owner = caller.Actor.Name, OwnerKeys = caller.Actor.Keys.ToList(),
            CreatedAt = now, CreatedBy = caller.Actor.Name, TimeZone = settings.TimeZone
        };
        await ApplyAsync(schedule, command, caller, isNew: true, cancellationToken);
        schedule.Code = await numbers.ScheduleAsync(caller.ClientId, cancellationToken);
        schedule.UpdatedAt = now;
        await schedules.CreateAsync(schedule, cancellationToken);
        return schedule;
    }

    public async Task<ReportSchedule> UpdateAsync(string id, SaveScheduleCommand command, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var schedule = await EditableAsync(id, caller, A360Actions.Edit, cancellationToken);
        await ApplyAsync(schedule, command, caller, isNew: false, cancellationToken);
        return await SaveAsync(schedule, caller, cancellationToken);
    }

    public async Task<ReportSchedule> DeleteAsync(string id, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var schedule = await EditableAsync(id, caller, A360Actions.Delete, cancellationToken);
        schedule.IsDeleted = true;
        return await SaveAsync(schedule, caller, cancellationToken);
    }

    public async Task<ReportSchedule> SetStatusAsync(string id, string status, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var schedule = await EditableAsync(id, caller, A360Actions.Edit, cancellationToken);
        if (status == ReportScheduleStatus.Active)
        {
            schedule.NextRunAt = Next(schedule, DateTime.UtcNow);
            if (schedule.NextRunAt is null) throw PlatformException.Conflict($"{schedule.Code} has no run left (it ended {schedule.EndsOn:dd MMM yyyy}); change its dates first");
        }

        schedule.Status = status;
        return await SaveAsync(schedule, caller, cancellationToken);
    }

    /// <summary>Adds the caller as a recipient (shared reports only; they must be able to read the data themselves).</summary>
    public async Task<ReportSchedule> SubscribeAsync(string id, bool subscribe, PlatformCaller caller, CancellationToken cancellationToken)
    {
        if (caller.Actor.IsService || caller.Actor.Keys.Count == 0) throw PlatformException.Forbidden("Only people can subscribe");
        var schedule = await schedules.GetAsync(id, caller.ClientId, cancellationToken) ?? throw PlatformException.NotFound($"Schedule {id} not found");
        var me = caller.Actor.Keys[0];
        if (subscribe)
        {
            var report = await reports.GetAsync(schedule.ReportCode, caller, cancellationToken);
            if (report.Kind == ReportKinds.Custom && report.Visibility == ReportVisibility.Private && !ReportHttp.Owns(report, caller))
            {
                throw PlatformException.Forbidden($"{report.Code} is private; ask its owner to share it or add you");
            }

            runner.RequireAccess(runner.Plan(report).Source, caller, export: false);
            if (schedule.Status != ReportScheduleStatus.Active) throw PlatformException.Conflict($"{schedule.Code} is paused");
            if (schedule.Recipients.Any(r => IsMe(r, caller) && r.Type == ReportRecipientTypes.User)) return schedule;
            schedule.Recipients.Add(new ReportRecipient
            {
                Type = ReportRecipientTypes.User, Key = me, Name = caller.Actor.Name, SelfSubscribed = true, AddedAt = DateTime.UtcNow
            });
        }
        else
        {
            var removed = schedule.Recipients.RemoveAll(r => r.Type == ReportRecipientTypes.User && IsMe(r, caller));
            if (removed == 0) throw PlatformException.Conflict($"You aren't a recipient of {schedule.Code} by name (roles and lists are changed by its owner)");
        }

        schedule.UpdatedAt = DateTime.UtcNow;
        schedule.UpdatedBy = caller.Actor.Name;
        await schedules.UpdateAsync(schedule.Id, schedule, cancellationToken);
        return schedule;
    }

    /// <summary>"Send now": runs the schedule at once (its timetable is unchanged).</summary>
    public async Task<ReportDelivery> RunNowAsync(string id, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var schedule = await EditableAsync(id, caller, A360Actions.Edit, cancellationToken);
        return await RunAsync(schedule, "Manual", cancellationToken);
    }

    /// <summary>Runs a schedule with its owner's kept permissions, keeps the file and notifies the recipients.</summary>
    public async Task<ReportDelivery> RunAsync(ReportSchedule schedule, string trigger, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var delivery = new ReportDelivery
        {
            ClientId = schedule.ClientId, TenantId = schedule.TenantId, ScheduleId = schedule.Id, ScheduleCode = schedule.Code, ScheduleName = schedule.Name,
            ReportCode = schedule.ReportCode, ReportName = schedule.ReportName, Format = schedule.Format, Trigger = trigger, DeliveredAt = now, CreatedAt = now,
            CreatedBy = "Reporting Engine", Number = await numbers.DeliveryAsync(schedule.ClientId, cancellationToken)
        };
        try
        {
            var (userIds, roles) = await ResolveAsync(schedule, cancellationToken);
            delivery.Recipients = [.. userIds, .. roles.Select(r => "role:" + r.ToLowerInvariant())];
            delivery.RecipientCount = userIds.Count + roles.Count;
            if (delivery.RecipientCount == 0)
            {
                delivery.Outcome = "Skipped";
                delivery.Error = "No recipient is left (users inactive, lists empty)";
            }
            else
            {
                var caller = ReportAccess.Caller(schedule.Access, schedule.Owner ?? "Scheduled report", schedule.OwnerKeys, schedule.ClientId, schedule.TenantId);
                var shared = userIds.Select(u => "user:" + u.ToLowerInvariant()).Concat(roles.Select(r => "role:" + r.ToLowerInvariant())).ToList();
                var request = new ExportRequest(schedule.ReportCode, schedule.Format,
                    schedule.PeriodDays > 0 ? now.Date.AddDays(1 - schedule.PeriodDays) : null, schedule.PeriodDays > 0 ? now.Date : null,
                    IncludeCharts: schedule.Options.IncludeCharts, IncludeSummary: schedule.Options.IncludeSummary, Detailed: schedule.Options.Detailed,
                    Parameters: schedule.Parameters.ToDictionary(p => p.Key, p => (string?)p.Value));
                var (export, file) = await exports.ExportAsync(request, caller, new ExportContext(ExportChannels.Download, schedule.Code, shared), cancellationToken);
                delivery.ExportId = export.Id;
                delivery.ExportNumber = export.Number;
                delivery.Rows = file.Rows;
                var title = ReportText.Clean(schedule.Subject, 200) ?? $"{schedule.ReportName ?? schedule.ReportCode} ({now:dd MMM yyyy})";
                var message = (ReportText.Clean(schedule.Message, 1000) is { } text ? text + "\n" : "")
                              + $"{schedule.ReportName} · {file.Rows:#,0} row(s) · {export.Format.ToUpperInvariant()} · {export.Number}"
                              + (export.FileStored ? $" · available until {export.FileExpiresAt:dd MMM yyyy}" : "");
                await outbox.EnqueueAsync(PlatformNotifications.MessageType, $"report-delivery:{delivery.Number}", new NotificationEvent(
                    $"report-delivery:{schedule.ClientId}:{delivery.Number}", NotificationEventTypes.ReportDelivered, SourceModule, title, message, NotificationSeverities.Info,
                    null, export.Number, settings.DownloadLink.Replace("{id}", export.Id), userIds, roles, schedule.ClientId, now), cancellationToken);
                delivery.Outcome = "Sent";
                var sentTo = schedule.Recipients.Where(r => r.Type == ReportRecipientTypes.List).Select(r => r.Key).ToList();
                if (sentTo.Count > 0) await lists.MarkSentAsync(sentTo, schedule.ClientId, now, cancellationToken);
            }
        }
        catch (PlatformException refusal)
        {
            delivery.Outcome = "Failed";
            delivery.Error = refusal.Message;
            await NotifyOwnerAsync(schedule, delivery, cancellationToken);
        }

        await deliveries.CreateAsync(delivery, cancellationToken);
        return delivery;
    }

    private async Task NotifyOwnerAsync(ReportSchedule schedule, ReportDelivery delivery, CancellationToken cancellationToken)
    {
        var owner = schedule.Access.Keys.FirstOrDefault() ?? schedule.OwnerKeys.FirstOrDefault();
        if (owner is null) return;
        await outbox.EnqueueAsync(PlatformNotifications.MessageType, $"report-delivery:{delivery.Number}", new NotificationEvent(
            $"report-delivery:{schedule.ClientId}:{delivery.Number}", NotificationEventTypes.ReportDeliveryFailed, SourceModule,
            $"Scheduled report not sent: {schedule.Name}", delivery.Error, NotificationSeverities.Medium, null, schedule.Code, null, [owner], [], schedule.ClientId,
            DateTime.UtcNow), cancellationToken);
    }

    /// <summary>Users (ids) and roles to notify: active users only, lists expanded.</summary>
    private async Task<(List<string> Users, List<string> Roles)> ResolveAsync(ReportSchedule schedule, CancellationToken cancellationToken)
    {
        var userIds = new List<string>();
        var roles = new List<string>();
        var members = new List<ReportRecipient>();
        foreach (var recipient in schedule.Recipients)
        {
            if (recipient.Type == ReportRecipientTypes.List)
            {
                if (await lists.GetAsync(recipient.Key, schedule.ClientId, cancellationToken) is { } list) members.AddRange(list.Members);
            }
            else members.Add(recipient);
        }

        foreach (var member in members)
        {
            if (member.Type == ReportRecipientTypes.Role) roles.Add(member.Key);
            else if (await users.FindAsync(member.Key, cancellationToken) is { } user) userIds.Add(user.UserId ?? user.Key);
        }

        return (userIds.Distinct(StringComparer.OrdinalIgnoreCase).ToList(), roles.Distinct(StringComparer.OrdinalIgnoreCase).ToList());
    }

    public static object View(ReportSchedule s) => new
    {
        s.Id, s.Code, s.Name, s.ReportId, s.ReportCode, s.ReportName, s.Module, s.Parameters, s.Frequency, s.TimeOfDay, s.DaysOfWeek, s.DayOfMonth, s.TimeZone,
        s.StartsOn, s.EndsOn, s.PeriodDays, s.Format, s.Options, s.Recipients, RecipientCount = s.Recipients.Count, s.Subject, s.Message, s.Status, s.NextRunAt,
        s.LastRunAt, s.LastStatus, s.LastError, s.RunCount, s.Owner, Schedule = Describe(s), PermissionsFrom = s.Access.TakenAt, s.CreatedAt, s.UpdatedAt
    };

    /// <summary>"Every Monday, Wednesday at 08:00 (UTC)".</summary>
    public static string Describe(ReportSchedule s) => s.Frequency switch
    {
        ScheduleFrequencies.Once => $"Once on {s.StartsOn:dd MMM yyyy} at {s.TimeOfDay} ({s.TimeZone})",
        ScheduleFrequencies.Daily => $"Every day at {s.TimeOfDay} ({s.TimeZone})",
        ScheduleFrequencies.Weekdays => $"Monday to Friday at {s.TimeOfDay} ({s.TimeZone})",
        ScheduleFrequencies.Weekly => $"Every {string.Join(", ", s.DaysOfWeek)} at {s.TimeOfDay} ({s.TimeZone})",
        ScheduleFrequencies.Monthly => $"Monthly on day {(s.DayOfMonth == 31 ? "last" : s.DayOfMonth.ToString())} at {s.TimeOfDay} ({s.TimeZone})",
        _ => $"Quarterly (Jan, Apr, Jul, Oct) on day {(s.DayOfMonth == 31 ? "last" : s.DayOfMonth.ToString())} at {s.TimeOfDay} ({s.TimeZone})"
    };

    private async Task ApplyAsync(ReportSchedule schedule, SaveScheduleCommand command, PlatformCaller caller, bool isNew, CancellationToken cancellationToken)
    {
        if (isNew || command.Report is not null)
        {
            var report = await reports.GetAsync(command.Report?.Trim() ?? throw PlatformException.Invalid("Choose the report to schedule"), caller, cancellationToken);
            runner.RequireAccess(runner.Plan(report).Source, caller, export: true);
            (schedule.ReportId, schedule.ReportCode, schedule.ReportName) = (report.Id, report.Code, report.Name);
            schedule.Module = ReportService.ModuleOf(report.Module, ReportSources.Find(report.Source));
        }

        schedule.Name = ReportText.Clean(command.Name, 120) ?? (isNew ? schedule.ReportName ?? "Scheduled report" : schedule.Name);
        if (command.Parameters is not null)
        {
            if (command.Parameters.Count > 30 || command.Parameters.Any(p => !ReportText.IsKey(p.Key) || p.Value?.Length > 500))
            {
                throw PlatformException.Invalid("Parameters: at most 30, valid names, values up to 500 characters");
            }

            schedule.Parameters = command.Parameters.Where(p => !string.IsNullOrWhiteSpace(p.Value)).ToDictionary(p => p.Key, p => p.Value.Trim());
        }

        if (command.Frequency is not null)
        {
            schedule.Frequency = ReportText.Pick(command.Frequency, ScheduleFrequencies.All) ?? throw PlatformException.Invalid($"Frequency is one of {string.Join(", ", ScheduleFrequencies.All)}");
        }

        if (command.TimeOfDay is not null)
        {
            schedule.TimeOfDay = TimeOnly.TryParseExact(command.TimeOfDay.Trim(), ["HH:mm", "H:mm", "hh:mm tt", "h:mm tt"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)
                ? time.ToString("HH:mm", CultureInfo.InvariantCulture)
                : throw PlatformException.Invalid("Time of day is HH:mm, e.g. 08:00");
        }

        if (command.DaysOfWeek is not null)
        {
            schedule.DaysOfWeek = command.DaysOfWeek.Select(d => Days.FirstOrDefault(x => x.StartsWith(d.Trim(), StringComparison.OrdinalIgnoreCase) && d.Trim().Length >= 3)
                                                                 ?? throw PlatformException.Invalid($"'{d}' is not a day of the week")).Distinct()
                .OrderBy(d => ((int)Enum.Parse<DayOfWeek>(d) + 6) % 7).ToList();
        }

        if (command.DayOfMonth is not null)
        {
            schedule.DayOfMonth = command.DayOfMonth is (>= 1 and <= 28) or 31 ? command.DayOfMonth : throw PlatformException.Invalid("Day of month is 1 to 28, or 31 for the last day");
        }

        if (command.TimeZone is not null)
        {
            var (_, iana) = ReportText.Zone(command.TimeZone);
            if (iana == "UTC" && !command.TimeZone.Trim().Equals("UTC", StringComparison.OrdinalIgnoreCase) && !command.TimeZone.Trim().Equals("Etc/UTC", StringComparison.OrdinalIgnoreCase))
            {
                throw PlatformException.Invalid($"Unknown time zone '{command.TimeZone}' (use an IANA id such as Asia/Kolkata)");
            }

            schedule.TimeZone = iana;
        }

        if (command.StartsOn is not null) schedule.StartsOn = command.StartsOn;
        if (command.EndsOn is not null) schedule.EndsOn = command.EndsOn;
        if (schedule.EndsOn is { } ends && schedule.StartsOn is { } starts && ends < starts) throw PlatformException.Invalid("The schedule ends before it starts");
        if (command.PeriodDays is not null) schedule.PeriodDays = command.PeriodDays is >= 0 and <= 3660 ? command.PeriodDays.Value : throw PlatformException.Invalid("Period is 0 to 3660 days");
        if (command.Format is not null)
        {
            schedule.Format = ExportFormats.Parse(command.Format) is { } format && format != ExportFormats.Json
                ? format : throw PlatformException.Invalid($"Format is one of {string.Join(", ", ExportFormats.Cards.Select(c => c.Label))}");
        }

        if (command.IncludeCharts is not null) schedule.Options.IncludeCharts = command.IncludeCharts.Value;
        if (command.IncludeSummary is not null) schedule.Options.IncludeSummary = command.IncludeSummary.Value;
        if (command.Detailed is not null) schedule.Options.Detailed = command.Detailed.Value;
        if (command.Subject is not null) schedule.Subject = ReportText.Clean(command.Subject, 200);
        if (command.Message is not null) schedule.Message = ReportText.Clean(command.Message, 1000);
        if (command.Recipients is not null) schedule.Recipients = await RecipientsAsync(command.Recipients, schedule.Recipients, caller, allowLists: true, cancellationToken);
        if (schedule.Recipients.Count == 0) throw PlatformException.Invalid("Add at least one recipient (user, role or distribution list)");

        switch (schedule.Frequency)
        {
            case ScheduleFrequencies.Weekly when schedule.DaysOfWeek.Count == 0:
                schedule.DaysOfWeek = [DateTime.UtcNow.DayOfWeek.ToString()];
                break;
            case ScheduleFrequencies.Monthly or ScheduleFrequencies.Quarterly when schedule.DayOfMonth is null:
                schedule.DayOfMonth = 1;
                break;
            case ScheduleFrequencies.Once when schedule.StartsOn is null:
                throw PlatformException.Invalid("A one-off schedule needs its date (StartsOn)");
        }

        if (command.Status is not null)
        {
            schedule.Status = ReportText.Pick(command.Status, ReportScheduleStatus.All) ?? throw PlatformException.Invalid($"Status is one of {string.Join(", ", ReportScheduleStatus.All)}");
        }

        // The schedule runs with the permissions of whoever saves it: the owner, or the administrator changing it.
        schedule.Access = ReportAccess.Snapshot(caller);
        if (!Owns(schedule, caller))
        {
            schedule.Owner = caller.Actor.Name;
            schedule.OwnerKeys = caller.Actor.Keys.ToList();
        }

        schedule.NextRunAt = schedule.Status == ReportScheduleStatus.Active ? Next(schedule, DateTime.UtcNow) : null;
        if (schedule.Status == ReportScheduleStatus.Active && schedule.NextRunAt is null) throw PlatformException.Invalid("The schedule has no run left (check its dates)");
    }

    private async Task<List<ReportRecipient>> RecipientsAsync(
        List<RecipientInput> inputs, List<ReportRecipient> existing, PlatformCaller caller, bool allowLists, CancellationToken cancellationToken)
    {
        if (inputs.Count > 100) throw PlatformException.Invalid("At most 100 recipients");
        var result = new List<ReportRecipient>();
        foreach (var input in inputs)
        {
            var key = ReportText.Clean(input.Key, 200) ?? throw PlatformException.Invalid("Each recipient needs a user, role or list");
            var type = input.Type is null ? (key.Contains('@') ? ReportRecipientTypes.User : null) : ReportText.Pick(input.Type, ReportRecipientTypes.All);
            type ??= ReportRecipientTypes.User;
            ReportRecipient recipient;
            switch (type)
            {
                case ReportRecipientTypes.Role:
                    recipient = new ReportRecipient { Type = type, Key = key.ToLowerInvariant(), Name = input.Name ?? key };
                    break;
                case ReportRecipientTypes.List:
                    if (!allowLists) throw PlatformException.Invalid("A distribution list can't contain another list");
                    var list = await lists.GetAsync(key, caller.ClientId, cancellationToken)
                               ?? (await lists.SearchAsync(caller.ClientId, key, cancellationToken)).FirstOrDefault(l => l.Name.Equals(key, StringComparison.OrdinalIgnoreCase))
                               ?? throw PlatformException.Invalid($"There is no distribution list {key}");
                    recipient = new ReportRecipient { Type = type, Key = list.Code, Name = list.Name };
                    break;
                default:
                    var user = await users.FindAsync(key, cancellationToken)
                               ?? throw PlatformException.Invalid($"No active Asset360 user {key}: reports are sent to people of Asset360 (users, roles or lists)");
                    recipient = new ReportRecipient { Type = ReportRecipientTypes.User, Key = (user.UserId ?? user.Key).ToLowerInvariant(), Name = user.Name ?? input.Name, Email = user.Email };
                    break;
            }

            var before = existing.FirstOrDefault(e => e.Type == recipient.Type && e.Key.Equals(recipient.Key, StringComparison.OrdinalIgnoreCase));
            recipient.SelfSubscribed = before?.SelfSubscribed == true;
            recipient.AddedAt = before?.AddedAt ?? DateTime.UtcNow;
            if (!result.Any(r => r.Type == recipient.Type && r.Key.Equals(recipient.Key, StringComparison.OrdinalIgnoreCase))) result.Add(recipient);
        }

        return result;
    }

    /// <summary>The next run after <paramref name="after"/> (UTC), in the schedule's time zone; null when it has ended.</summary>
    public static DateTime? Next(ReportSchedule schedule, DateTime after)
    {
        var (zone, _) = ReportText.Zone(schedule.TimeZone);
        var time = TimeOnly.ParseExact(schedule.TimeOfDay, "HH:mm", CultureInfo.InvariantCulture);
        var local = TimeZoneInfo.ConvertTimeFromUtc(after, zone);
        var day = DateOnly.FromDateTime(local);
        if (schedule.StartsOn is { } starts && DateOnly.FromDateTime(starts) > day) day = DateOnly.FromDateTime(starts);
        var last = schedule.EndsOn is { } ends ? DateOnly.FromDateTime(ends) : DateOnly.MaxValue;

        for (var i = 0; i < 800 && day <= last; i++, day = day.AddDays(1))
        {
            if (!Runs(schedule, day)) continue;
            var at = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(day.ToDateTime(time), DateTimeKind.Unspecified), zone);
            if (at > after) return at;
            if (schedule.Frequency == ScheduleFrequencies.Once) return null;
        }

        return null;
    }

    private static bool Runs(ReportSchedule schedule, DateOnly day)
    {
        bool MonthDay() => schedule.DayOfMonth == 31 ? day.Day == DateTime.DaysInMonth(day.Year, day.Month) : day.Day == (schedule.DayOfMonth ?? 1);
        return schedule.Frequency switch
        {
            ScheduleFrequencies.Once => schedule.StartsOn is { } s && DateOnly.FromDateTime(s) == day,
            ScheduleFrequencies.Daily => true,
            ScheduleFrequencies.Weekdays => day.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday),
            ScheduleFrequencies.Weekly => schedule.DaysOfWeek.Contains(day.DayOfWeek.ToString()),
            ScheduleFrequencies.Monthly => MonthDay(),
            ScheduleFrequencies.Quarterly => day.Month % 3 == 1 && MonthDay(),
            _ => false
        };
    }

    private static bool Owns(ReportSchedule schedule, PlatformCaller caller) =>
        !caller.Actor.IsService && schedule.OwnerKeys.Intersect(caller.Actor.Keys, StringComparer.OrdinalIgnoreCase).Any();

    private static bool IsMe(ReportRecipient recipient, PlatformCaller caller) =>
        recipient.Type == ReportRecipientTypes.User ? caller.Actor.Keys.Contains(recipient.Key, StringComparer.OrdinalIgnoreCase)
        : recipient.Type == ReportRecipientTypes.Role && caller.Actor.Roles.Contains(recipient.Key, StringComparer.OrdinalIgnoreCase);

    private async Task<ReportSchedule> EditableAsync(string id, PlatformCaller caller, string action, CancellationToken cancellationToken)
    {
        var schedule = await schedules.GetAsync(id, caller.ClientId, cancellationToken) ?? throw PlatformException.NotFound($"Schedule {id} not found");
        return Owns(schedule, caller) || caller.Actor.FullAccess || caller.Allows(action)
            ? schedule
            : throw PlatformException.Forbidden($"Only the owner of {schedule.Code}, or someone allowed to {action} in {PlatformAccess.PermissionModule}, can do that");
    }

    private async Task<ReportSchedule> SaveAsync(ReportSchedule schedule, PlatformCaller caller, CancellationToken cancellationToken)
    {
        schedule.UpdatedAt = DateTime.UtcNow;
        schedule.UpdatedBy = caller.Actor.Name;
        await schedules.UpdateAsync(schedule.Id, schedule, cancellationToken);
        return schedule;
    }

    // ── Distribution lists and deliveries ────────────────────────────────────

    public Task<IReadOnlyList<ReportDistributionList>> ListsAsync(string? search, PlatformCaller caller, CancellationToken cancellationToken) =>
        lists.SearchAsync(caller.ClientId, search, cancellationToken);

    public async Task<ReportDistributionList> ListAsync(string idOrCode, PlatformCaller caller, CancellationToken cancellationToken) =>
        await lists.GetAsync(idOrCode, caller.ClientId, cancellationToken) ?? throw PlatformException.NotFound($"Distribution list {idOrCode} not found");

    public async Task<ReportDistributionList> SaveListAsync(string? id, SaveDistributionListCommand command, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        ReportDistributionList list;
        if (id is null)
        {
            if (!caller.Allows(A360Actions.Create)) throw PlatformException.Forbidden($"Creating a distribution list needs the create permission of {PlatformAccess.PermissionModule}");
            list = new ReportDistributionList
            {
                ClientId = caller.ClientId, TenantId = caller.TenantId, Status = "Active", Owner = caller.Actor.Name, OwnerKeys = caller.Actor.Keys.ToList(),
                CreatedAt = now, CreatedBy = caller.Actor.Name
            };
        }
        else
        {
            list = await ListAsync(id, caller, cancellationToken);
            if (!(caller.Actor.FullAccess || caller.Allows(A360Actions.Edit) || list.OwnerKeys.Intersect(caller.Actor.Keys, StringComparer.OrdinalIgnoreCase).Any()))
            {
                throw PlatformException.Forbidden($"Only the owner of {list.Code}, or someone allowed to edit in {PlatformAccess.PermissionModule}, can change it");
            }
        }

        list.Name = ReportText.Clean(command.Name, 120) ?? (id is null ? throw PlatformException.Invalid("Name is required") : list.Name);
        if (await lists.NameTakenAsync(list.Name, caller.ClientId, id is null ? null : list.Id, cancellationToken)) throw PlatformException.Conflict($"A list called {list.Name} exists");
        if (command.Description is not null) list.Description = ReportText.Clean(command.Description, 500);
        if (command.Members is not null) list.Members = await RecipientsAsync(command.Members, list.Members, caller, allowLists: false, cancellationToken);
        if (list.Members.Count == 0) throw PlatformException.Invalid("Add at least one member (user or role)");
        list.UpdatedAt = now;
        list.UpdatedBy = caller.Actor.Name;
        if (id is null)
        {
            list.Code = await numbers.ListAsync(caller.ClientId, cancellationToken);
            await lists.CreateAsync(list, cancellationToken);
        }
        else await lists.UpdateAsync(list.Id, list, cancellationToken);

        return list;
    }

    public async Task<ReportDistributionList> DeleteListAsync(string id, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var list = await ListAsync(id, caller, cancellationToken);
        if (!(caller.Actor.FullAccess || caller.Allows(A360Actions.Delete) || list.OwnerKeys.Intersect(caller.Actor.Keys, StringComparer.OrdinalIgnoreCase).Any()))
        {
            throw PlatformException.Forbidden($"Only the owner of {list.Code}, or someone allowed to delete in {PlatformAccess.PermissionModule}, can delete it");
        }

        var using_ = await schedules.UsingListAsync(list.Code, caller.ClientId, cancellationToken);
        if (using_.Count > 0) throw PlatformException.Conflict($"{list.Code} receives {string.Join(", ", using_.Select(s => s.Code))}; remove it there first");
        list.IsDeleted = true;
        list.UpdatedAt = DateTime.UtcNow;
        await lists.UpdateAsync(list.Id, list, cancellationToken);
        return list;
    }

    /// <summary>How many active schedules send to each list (by code).</summary>
    public async Task<IReadOnlyDictionary<string, int>> ReportsOfListsAsync(PlatformCaller caller, CancellationToken cancellationToken) =>
        (await schedules.SearchAsync(new ScheduleQuery(caller.ClientId, null, ReportScheduleStatus.Active, null, null, null, null, 0, 1000), cancellationToken))
        .SelectMany(s => s.Recipients.Where(r => r.Type == ReportRecipientTypes.List).Select(r => r.Key).Distinct(StringComparer.OrdinalIgnoreCase))
        .GroupBy(k => k, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

    public static bool CanChange(ReportDistributionList list, PlatformCaller caller, string action) =>
        caller.Actor.FullAccess || caller.Allows(action) || list.OwnerKeys.Intersect(caller.Actor.Keys, StringComparer.OrdinalIgnoreCase).Any();

    /// <summary>"Send Now" on a list: every active schedule that sends to it runs at once, for this list only.</summary>
    public async Task<(ReportDistributionList List, IReadOnlyList<ReportDelivery> Deliveries)> SendToListAsync(string id, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var list = await ListAsync(id, caller, cancellationToken);
        if (!CanChange(list, caller, A360Actions.Edit)) throw PlatformException.Forbidden($"Only the owner of {list.Code}, or someone allowed to edit in {PlatformAccess.PermissionModule}, can send to it");
        var using_ = (await schedules.UsingListAsync(list.Code, caller.ClientId, cancellationToken)).Where(s => s.Status == ReportScheduleStatus.Active).ToList();
        if (using_.Count == 0) throw PlatformException.Conflict($"No active schedule sends a report to {list.Name}; add it to one under Scheduled Reports first");
        var sent = new List<ReportDelivery>();
        foreach (var schedule in using_)
        {
            schedule.Recipients = [new ReportRecipient { Type = ReportRecipientTypes.List, Key = list.Code, Name = list.Name }];   // not saved
            sent.Add(await RunAsync(schedule, "Manual", cancellationToken));
        }

        return (await ListAsync(list.Id, caller, cancellationToken), sent);
    }

    /// <summary>Distribution history: every delivery with the view permission, else those sent to the caller.</summary>
    public async Task<(IReadOnlyList<ReportDelivery> Items, long Total)> DeliveriesAsync(
        string? schedule, string? outcome, int skip, int take, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var keys = caller.Actor.FullAccess || caller.Allows(A360Actions.View)
            ? null
            : caller.Actor.Keys.Concat(caller.Actor.Roles.Select(r => "role:" + r.ToLowerInvariant())).ToList();
        return (await deliveries.SearchAsync(caller.ClientId, schedule, outcome, keys, skip, take, cancellationToken),
            await deliveries.CountAsync(caller.ClientId, schedule, outcome, keys, cancellationToken));
    }
}

/// <summary>Runs due scheduled reports (every SchedulePollSeconds); a claimed schedule is locked so instances don't send it twice.</summary>
public sealed class ReportScheduleWorker(IServiceScopeFactory scopes, ReportingEngineSettings settings, ILogger<ReportScheduleWorker> logger) : BackgroundService
{
    private static readonly TimeSpan Lease = TimeSpan.FromMinutes(15);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var delay = TimeSpan.FromSeconds(Math.Clamp(settings.SchedulePollSeconds, 10, 3600));
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunDueAsync(stoppingToken);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(exception, "Scheduled reports could not be run; trying again later.");
            }

            await Task.Delay(delay, stoppingToken);
        }
    }

    /// <summary>Runs every schedule and data feed due now (at most 50 of each per pass).</summary>
    public async Task<int> RunDueAsync(CancellationToken cancellationToken)
    {
        using var scope = scopes.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<ReportScheduleRepository>();
        var service = scope.ServiceProvider.GetRequiredService<ReportScheduleService>();
        var ran = 0;
        for (; ran < 50; ran++)
        {
            var now = DateTime.UtcNow;
            if (await repository.ClaimDueAsync(now, Lease, cancellationToken) is not { } schedule) break;
            string outcome;
            string? error;
            try
            {
                var delivery = await service.RunAsync(schedule, "Scheduled", cancellationToken);
                (outcome, error) = (delivery.Outcome, delivery.Error);
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                logger.LogWarning(exception, "Scheduled report {Code} failed", schedule.Code);
                (outcome, error) = ("Failed", "The report could not be produced; it will be tried at its next time");
            }

            var next = ReportScheduleService.Next(schedule, now);
            await repository.FinishRunAsync(schedule.Id, now, outcome, error, next, next is null ? ReportScheduleStatus.Paused : ReportScheduleStatus.Active, cancellationToken);
        }

        return ran + await scope.ServiceProvider.GetRequiredService<ReportDataFeedService>().RunDueAsync(cancellationToken);
    }
}
