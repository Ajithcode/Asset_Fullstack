using System.Globalization;
using A360.Domain.Entities;
using A360.Email;
using A360.Repository.Activity;
using A360.Security;

namespace A360.SharedPlatform.Api.NotificationEngine.EmailSms;

/// <summary>The Channels & Settings form. Blank sender fields: the server's; no limit / retention / quiet hours when left out.</summary>
public sealed record SaveNotificationChannelSetupRequest(
    bool? EmailEnabled, string? SenderName, string? SenderAddress, bool? SmsEnabled, string? SmsSenderId, int? SmsDailyLimit, bool? InAppEnabled, int? RetentionDays,
    string? QuietStart, string? QuietEnd);

/// <summary>What the server's configuration says; shown, not changed, on the screen (it goes with stored credentials).</summary>
public sealed record NotificationServerChannels(
    bool EmailConfigured, string? SmtpHost, int? SmtpPort, string? SenderName, string? SenderAddress, bool SmsConfigured, string SmsProvider, string? SmsSenderId);

/// <param name="Saved">False: nobody saved settings yet, these are the defaults.</param>
public sealed record NotificationChannelSetupResponse(
    bool Saved, bool EmailEnabled, string? SenderName, string? SenderAddress, bool SmsEnabled, string? SmsSenderId, int? SmsDailyLimit, bool InAppEnabled, int? RetentionDays,
    string? QuietStart, string? QuietEnd, string TimeZone, NotificationServerChannels Server, DateTime? UpdatedAt, string? UpdatedBy);

/// <summary>Email / SMS / In-App › Channels & Settings, and what every notification screen picks from.</summary>
public static class NotificationChannelSetupEndpoints
{
    public static void MapNotificationChannelSetupEndpoints(this IEndpointRouteBuilder routes)
    {
        var setup = routes.MapGroup("/api/notification-engine/channels/setup").WithTags("Notification Engine · Channels & Settings");
        setup.MapGet("", GetAsync).WithName("GetNotificationChannelSetup");
        setup.MapPut("", SaveAsync).WithName("SaveNotificationChannelSetup");
        routes.MapGet("/api/notification-engine/options", OptionsAsync).WithTags("Notification Engine · Channels & Settings").WithName("GetNotificationEngineOptions");
    }

    private static async Task<NotificationChannelSetupResponse> ResponseAsync(
        NotificationChannelSetup s, string? clientId, NotificationChannelRules rules, IServiceProvider services, CancellationToken cancellationToken)
    {
        var smtp = services.GetService<SmtpSettings>();
        var settings = services.GetRequiredService<NotificationEngineSettings>();
        var sms = services.GetServices<INotificationChannelSender>().First(x => x.Channel == NotificationChannelNames.Sms);
        return new NotificationChannelSetupResponse(
            s.UpdatedAt is not null, s.EmailEnabled, s.SenderName, s.SenderAddress, s.SmsEnabled, s.SmsSenderId, s.SmsDailyLimit, s.InAppEnabled, s.RetentionDays, s.QuietStart,
            s.QuietEnd, (await rules.ZoneAsync(clientId, cancellationToken)).Id,
            new NotificationServerChannels(smtp is not null, smtp?.Host, smtp?.Port, smtp?.FromName, smtp?.FromAddress, sms.Configured, sms.Provider, settings.Sms.From),
            s.UpdatedAt, s.UpdatedBy);
    }

    private static Task<IResult> GetAsync(
        HttpContext context, NotificationChannelRules rules, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller => Results.Ok(await ResponseAsync(
            await rules.InForceAsync(caller.ClientId, cancellationToken), caller.ClientId, rules, context.RequestServices, cancellationToken)), A360Actions.View);

    private static Task<IResult> SaveAsync(
        SaveNotificationChannelSetupRequest request, HttpContext context, NotificationChannelSetupRepository setups, NotificationChannelRules rules,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var own = await setups.GetForAsync(caller.ClientId, cancellationToken);
            var setup = own ?? new NotificationChannelSetup { ClientId = caller.ClientId, TenantId = caller.TenantId, CreatedAt = DateTime.UtcNow, CreatedBy = caller.Actor.Name };
            if (Apply(setup, request) is { Count: > 0 } errors)
            {
                return Results.ValidationProblem(errors);
            }

            setup.UpdatedAt = DateTime.UtcNow;
            setup.UpdatedBy = caller.Actor.Name;
            if (own is null) setup = await setups.CreateAsync(setup, cancellationToken);
            else await setups.UpdateAsync(setup.Id, setup, cancellationToken);
            await eventLogger.LogAsync("NotificationChannelSetup", setup.Id, "Notification channels & settings", EventAction.Updated, cancellationToken);
            return Results.Ok(await ResponseAsync(setup, caller.ClientId, rules, context.RequestServices, cancellationToken));
        }, A360Actions.Edit);

    /// <summary>Checks the form and copies it onto <paramref name="setup"/>; the errors by field (none: applied).</summary>
    public static Dictionary<string, string[]> Apply(NotificationChannelSetup setup, SaveNotificationChannelSetupRequest request)
    {
        static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        static bool Time(string? value) => value is null || TimeOnly.TryParseExact(value, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
        var errors = new Dictionary<string, string[]>();
        var name = Clean(request.SenderName);
        var address = Clean(request.SenderAddress);
        var senderId = Clean(request.SmsSenderId);
        var start = Clean(request.QuietStart);
        var end = Clean(request.QuietEnd);
        if (name is not null && (name.Length > 100 || name.Any(char.IsControl))) errors["SenderName"] = ["Sender name is at most 100 characters"];
        if (address is not null && (address.Length > 200 || !System.Net.Mail.MailAddress.TryCreate(address, out var parsed) || parsed.Address != address))
            errors["SenderAddress"] = ["Sender email is an email address"];
        if (senderId is not null && !System.Text.RegularExpressions.Regex.IsMatch(senderId, @"^(\+?[0-9]{3,15}|[A-Za-z0-9 ]{1,11})$"))
            errors["SmsSenderId"] = ["Sender ID is at most 11 letters and digits, or a phone number"];
        if (request.SmsDailyLimit is < 1 or > 1000000) errors["SmsDailyLimit"] = ["The daily limit is at least 1 SMS; leave it out for no limit"];
        if (request.RetentionDays is < 1 or > 3650) errors["RetentionDays"] = ["Keep notifications for 1 to 3650 days"];
        if (!Time(start) || !Time(end) || (start is null) != (end is null)) errors["QuietStart"] = ["Quiet hours need a start and an end time (HH:mm)"];
        if (errors.Count > 0) return errors;

        setup.EmailEnabled = request.EmailEnabled ?? setup.EmailEnabled;
        setup.SmsEnabled = request.SmsEnabled ?? setup.SmsEnabled;
        setup.InAppEnabled = request.InAppEnabled ?? setup.InAppEnabled;
        setup.SenderName = name;
        setup.SenderAddress = address;
        setup.SmsSenderId = senderId;
        setup.SmsDailyLimit = request.SmsDailyLimit;
        setup.RetentionDays = request.RetentionDays;
        setup.QuietStart = start;
        setup.QuietEnd = end;
        return errors;
    }

    /// <summary>Everything the four screens list in one call.</summary>
    private static Task<IResult> OptionsAsync(
        HttpContext context, NotificationTemplateRepository templates, NotificationTemplateCategoryRepository categories, PlatformUsers users, WorkCalendarRepository calendars,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var people = await users.SearchAsync(null, 200, cancellationToken);
            var calendar = await calendars.GetDefaultAsync(caller.ClientId, cancellationToken);
            return Results.Ok(new
            {
                NotificationCatalog.Modules,
                NotificationCatalog.Events,
                EventCategories = NotificationEventCategories.All,
                NotificationCatalog.ConditionFields,
                Groups = NotificationRecipientGroups.All,
                NotificationRecipientGroups.Teams,
                People = people.Select(p => new { p.Key, Name = p.Name ?? p.Key, p.Email, p.Role }),
                Roles = people.Select(p => p.Role).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Order(),
                Templates = (await templates.SearchAsync(caller.ClientId, null, null, null, null, cancellationToken))
                    .Where(t => t.Status is not (NotificationTemplateStatus.Inactive or NotificationTemplateStatus.Archived))
                    .Select(t => new { t.Code, t.Name, Channels = t.Channels().Select(NotificationCatalog.ChannelLabel), Status = t.Status ?? NotificationTemplateStatus.Active }),
                Categories = (await NotificationTemplateCategories.ListAsync(categories, caller.ClientId, cancellationToken)).Select(c => new { c.Name, c.Description }),
                Placeholders = NotificationPlaceholders.All.Select(p => new { p.Token, p.Label, p.Description, p.Sample, p.Module }),
                Executions = NotificationExecutionLabels.Options,
                RetryPolicies = NotificationRetryPresets.All.Select(p => p.Label),
                EscalationTypes = EscalationTypes.All,
                ResetOn = EscalationResets.All,
                WorkHours = EscalationWorkHours.All.Select(w => new
                {
                    Value = w,
                    Label = w switch
                    {
                        EscalationWorkHours.Business => calendar is null ? "Business Hours (no default calendar: every hour counts)" : $"Business Hours ({calendar.Name})",
                        EscalationWorkHours.Shifts => "Shift-Based (3 x 8 hours)",
                        _ => w
                    }
                })
            });
        }, A360Actions.View);
}
