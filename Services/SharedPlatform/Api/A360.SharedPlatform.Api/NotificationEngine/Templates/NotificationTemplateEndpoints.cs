using System.Text.RegularExpressions;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;

namespace A360.SharedPlatform.Api.NotificationEngine.Templates;

/// <summary>
/// A template. The Templates screen sends one Channel (Email, SMS or In-App) with a Subject and a Message; the wording
/// per channel (Email / Sms / InApp) may be given instead, for templates that cover several channels.
/// </summary>
public sealed record SaveNotificationTemplateRequest(
    string? Code, string? Name, string? Description, string? EventType, string? Category, string? Status, NotificationEmailContent? Email,
    NotificationSmsContent? Sms, NotificationInAppContent? InApp, Dictionary<string, string>? SampleData,
    string? Channel = null, string? Subject = null, string? Message = null, string? Note = null);

/// <summary>Preview a saved template (<see cref="TemplateId"/>) or unsaved wording, with data (or the template's sample data).</summary>
public sealed record PreviewNotificationTemplateRequest(
    string? TemplateId, NotificationEmailContent? Email, NotificationSmsContent? Sms, NotificationInAppContent? InApp, Dictionary<string, string>? Data);

public sealed record NotificationTemplatePreview(
    string? InAppTitle, string? InAppMessage, string? EmailSubject, string? EmailBody, string? SmsText, int? SmsSegments, IReadOnlyList<string> MissingPlaceholders);

/// <summary>A template; Channel, Subject and Message are the Templates screen's fields (its first channel's wording).</summary>
public sealed record NotificationTemplateResponse(
    string Id, string Code, string Name, string? Description, string? EventType, string? Category, string Status, IReadOnlyList<string> Channels,
    NotificationEmailContent? Email, NotificationSmsContent? Sms, NotificationInAppContent? InApp, Dictionary<string, string> SampleData,
    IReadOnlyList<string> Placeholders, int Revision, IReadOnlyList<string>? UsedBy, DateTime? UpdatedAt, string? UpdatedBy,
    string? Channel, string? ChannelLabel, string? Subject, string? Message, DateTime? CreatedAt, string? CreatedBy)
{
    public static NotificationTemplateResponse From(NotificationTemplate t, IReadOnlyList<string>? usedBy = null)
    {
        var (channel, subject, message) = NotificationTemplates.ScreenFields(t);
        return new NotificationTemplateResponse(
            t.Id, t.Code, t.Name, t.Description, t.EventType, t.Category, t.Status ?? NotificationTemplateStatus.Active, t.Channels(), t.Email, t.Sms, t.InApp,
            t.SampleData, NotificationTemplates.PlaceholdersOf(t.Email, t.Sms, t.InApp), t.Revision, usedBy, t.UpdatedAt, t.UpdatedBy,
            channel, channel is null ? null : NotificationCatalog.ChannelLabel(channel), subject, message, t.CreatedAt, t.CreatedBy);
    }
}

/// <summary>A row of the Templates list: code, name, channel, category, subject / message preview, status.</summary>
public sealed record NotificationTemplateRow(
    string Id, string Code, string Name, string? Channel, string? ChannelLabel, IReadOnlyList<string> Channels, string? Category, string? Subject, string? Message,
    string Preview, string Status, DateTime? UpdatedAt, string? UpdatedBy, int Version, IReadOnlyList<string> UsedBy, int SentLast30Days)
{
    public static NotificationTemplateRow From(NotificationTemplate t) => From(t, [], 0);

    public static NotificationTemplateRow From(NotificationTemplate t, IReadOnlyList<string> usedBy, int sent)
    {
        var (channel, subject, message) = NotificationTemplates.ScreenFields(t);
        var preview = channel == NotificationChannelNames.Email || string.IsNullOrWhiteSpace(message) ? subject ?? "" : message;
        preview = System.Text.RegularExpressions.Regex.Replace(preview, "<[^>]+>", " ").Trim();
        return new NotificationTemplateRow(
            t.Id, t.Code, t.Name, channel, channel is null ? null : NotificationCatalog.ChannelLabel(channel), t.Channels(), t.Category, subject, message,
            preview.Length > 200 ? preview[..197] + "..." : preview, t.Status ?? NotificationTemplateStatus.Active, t.UpdatedAt, t.UpdatedBy,
            t.Revision, usedBy, sent);
    }
}

/// <summary>
/// Templates: the wording of notifications for each channel (in-app, email, SMS) with {{placeholders}} filled from the
/// event. Rules, escalation levels and direct messages use them by code. Reading needs the Shared Platform Services
/// view permission; changes need create / edit / delete.
/// </summary>
public static class NotificationTemplates
{
    private const string EntityName = "NotificationTemplate";

    /// <summary>Placeholders every event fills.</summary>
    public static readonly string[] BuiltInPlaceholders =
        ["title", "message", "severity", "eventType", "sourceModule", "reference", "assetId", "link", "occurredAt", "eventId", "recipient.name",
         "alert.number", "escalation.level"];

    public static void MapNotificationTemplateEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/notification-engine/templates").WithTags("Notification Engine · Templates");
        group.MapGet("", SearchAsync).WithName("GetNotificationTemplates");
        group.MapGet("/board", BoardAsync).WithName("GetNotificationTemplateBoard");
        group.MapGet("/summary", SummaryAsync).WithName("GetNotificationTemplateSummary");
        group.MapGet("/form-options", () => Results.Ok(new
        {
            Channels = NotificationChannelNames.All.Select(c => new { Value = c, Label = NotificationCatalog.ChannelLabel(c) }),
            Categories = NotificationCatalog.TemplateCategories,
            Statuses = NotificationTemplateStatus.All,
            DefaultStatus = NotificationTemplateStatus.Draft,
            Placeholders = BuiltInPlaceholders.Concat(NotificationPlaceholders.All.Select(p => p.Token)).Distinct(StringComparer.OrdinalIgnoreCase),
            Events = NotificationCatalog.Events,
            SmsSegmentLength = NotificationText.SmsSegmentLength
        })).WithName("GetNotificationTemplateFormOptions");
        group.MapGet("/options", () => Results.Ok(new
        {
            Channels = NotificationChannelNames.All,
            Statuses = NotificationTemplateStatus.All,
            Placeholders = BuiltInPlaceholders,
            EventTypes = A360.Domain.Notifications.NotificationEventTypes.All,
            SmsSegmentLength = NotificationText.SmsSegmentLength
        })).WithName("GetNotificationTemplateOptions");
        group.MapPost("/preview", PreviewAsync).WithName("PreviewNotificationTemplate");
        group.MapGet("/{id}", GetAsync).WithName("GetNotificationTemplate");
        group.MapPost("", CreateAsync).WithName("CreateNotificationTemplate");
        group.MapPut("/{id}", UpdateAsync).WithName("UpdateNotificationTemplate");
        group.MapDelete("/{id}", DeleteAsync).WithName("DeleteNotificationTemplate");
        group.MapPost("/{id}/clone", CloneAsync).WithName("CloneNotificationTemplate");
    }

    /// <summary>The Templates screen's Channel, Subject and Message of a template: its first channel (Email, SMS, In-App) and that wording.</summary>
    public static (string? Channel, string? Subject, string? Message) ScreenFields(NotificationTemplate t) =>
        t.Email is { } email ? (NotificationChannelNames.Email, email.Subject, email.Body)
        : t.Sms is { } sms ? (NotificationChannelNames.Sms, sms.Subject, sms.Text)
        : t.InApp is { } inApp ? (NotificationChannelNames.InApp, inApp.Title, inApp.Message)
        : (null, null, null);

    /// <summary>
    /// Templates list: search (name, code, subject, message), channel (Email, SMS, In-App), category and status, paged.
    /// </summary>
    private static Task<IResult> BoardAsync(
        string? search, string? channel, string? category, string? status, int? page, int? pageSize, HttpContext context, NotificationTemplateRepository templates,
        NotificationRuleRepository rules, EscalationPolicyRepository policies, NotificationScheduleRepository schedules, NotificationDeliveryRepository deliveries,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var wanted = string.IsNullOrWhiteSpace(channel) || channel.Trim().Equals("all", StringComparison.OrdinalIgnoreCase) ? null : NotificationCatalog.Channel(channel);
            if (wanted is null && !string.IsNullOrWhiteSpace(channel) && !channel.Trim().Equals("all", StringComparison.OrdinalIgnoreCase))
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["Channel"] = ["Channel is Email, SMS or In-App"] });
            }

            // Who uses each template, and how many messages it made in 30 days.
            var uses = (await rules.SearchAsync(caller.ClientId, null, null, null, null, cancellationToken)).Select(r => (Code: r.TemplateCode, r.Name))
                .Concat((await policies.SearchAsync(caller.ClientId, null, null, cancellationToken)).SelectMany(p => p.Levels.Select(l => (Code: l.TemplateCode, p.Name))))
                .Concat((await schedules.SearchAsync(caller.ClientId, cancellationToken)).Select(s => (Code: s.TemplateCode, s.Name)))
                .Where(u => u.Code is not null).Distinct().ToLookup(u => u.Code!, u => u.Name, StringComparer.OrdinalIgnoreCase);
            var sent = await deliveries.SentByTemplateAsync(caller.ClientId, DateTime.UtcNow.AddDays(-30), cancellationToken);

            static bool All(string? value) => string.IsNullOrWhiteSpace(value) || value.Trim().Equals("all", StringComparison.OrdinalIgnoreCase);
            var rows = (await templates.SearchAsync(caller.ClientId, null, wanted, All(status) ? null : status, null, cancellationToken))
                .Where(t => All(category) || string.Equals(t.Category, category!.Trim(), StringComparison.OrdinalIgnoreCase))
                .Select(t => NotificationTemplateRow.From(t, uses[t.Code].ToList(), sent.GetValueOrDefault(t.Code)))
                .Where(r => string.IsNullOrWhiteSpace(search) || new[] { r.Name, r.Code, r.Subject, r.Message, r.Category }
                    .Any(v => v?.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase) == true))
                .ToList();
            return Results.Ok(NotificationPage<NotificationTemplateRow>.Slice(rows, page, pageSize));
        }, A360Actions.View);

    /// <summary>Tiles: Total, Active, Draft and Inactive templates, and templates per channel.</summary>
    private static Task<IResult> SummaryAsync(
        HttpContext context, NotificationTemplateRepository templates, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var all = await templates.SearchAsync(caller.ClientId, null, null, null, null, cancellationToken);
            int Count(string status) => all.Count(t => (t.Status ?? NotificationTemplateStatus.Active) == status);
            return Results.Ok(new
            {
                TotalTemplates = all.Count, ActiveTemplates = Count(NotificationTemplateStatus.Active), DraftTemplates = Count(NotificationTemplateStatus.Draft),
                InactiveTemplates = Count(NotificationTemplateStatus.Inactive), EmailTemplates = all.Count(t => t.Email is not null),
                SmsTemplates = all.Count(t => t.Sms is not null), InAppTemplates = all.Count(t => t.InApp is not null)
            });
        }, A360Actions.View);

    public static IReadOnlyList<string> PlaceholdersOf(NotificationEmailContent? email, NotificationSmsContent? sms, NotificationInAppContent? inApp) =>
        new[] { email?.Subject, email?.Body, sms?.Text, inApp?.Title, inApp?.Message }.SelectMany(NotificationText.Placeholders)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>Fills wording with data; data first, then the built-in values a preview can't know ("{{name}}" shown as-is when missing).</summary>
    public static NotificationTemplatePreview Preview(
        NotificationEmailContent? email, NotificationSmsContent? sms, NotificationInAppContent? inApp, IReadOnlyDictionary<string, string> data)
    {
        var values = new Dictionary<string, string>(data, StringComparer.OrdinalIgnoreCase);
        var missing = new List<string>();
        string? Fill(string? text, bool html)
        {
            if (text is null) return null;
            var (filled, absent) = NotificationText.Fill(text, values, html);
            missing.AddRange(absent);
            return filled;
        }

        var smsText = Fill(sms?.Text, false);
        return new NotificationTemplatePreview(
            Fill(inApp?.Title, false), Fill(inApp?.Message, false), Fill(email?.Subject, false), Fill(email?.Body, true), smsText,
            smsText is null ? null : NotificationText.SmsSegments(smsText), missing.Distinct(StringComparer.OrdinalIgnoreCase).ToList());
    }

    private static Task<IResult> SearchAsync(
        string? eventType, string? channel, string? status, string? search, HttpContext context, NotificationTemplateRepository templates,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok((await templates.SearchAsync(caller.ClientId, eventType, channel, status, search, cancellationToken)).Select(t => NotificationTemplateResponse.From(t))),
            A360Actions.View);

    private static Task<IResult> GetAsync(
        string id, HttpContext context, NotificationTemplateRepository templates, NotificationRuleRepository rules, EscalationPolicyRepository policies,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            await templates.GetVisibleAsync(id, caller.ClientId, cancellationToken) is { } template
                ? Results.Ok(NotificationTemplateResponse.From(template, await UsedByAsync(template.Code, rules, policies, cancellationToken)))
                : Results.NotFound(), A360Actions.View);

    private static Task<IResult> PreviewAsync(
        PreviewNotificationTemplateRequest request, HttpContext context, NotificationTemplateRepository templates, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (!string.IsNullOrWhiteSpace(request.TemplateId))
            {
                return await templates.GetVisibleAsync(request.TemplateId, caller.ClientId, cancellationToken) is { } template
                    ? Results.Ok(Preview(template.Email, template.Sms, template.InApp, request.Data ?? template.SampleData))
                    : Results.NotFound();
            }

            return Results.Ok(Preview(request.Email, request.Sms, request.InApp, request.Data ?? []));
        }, A360Actions.View);

    private static Task<IResult> CreateAsync(
        SaveNotificationTemplateRequest request, HttpContext context, NotificationTemplateRepository templates, NotificationRuleRepository rules,
        EscalationPolicyRepository policies, NotificationNumbers numbers, NotificationTemplateVersionRepository versions, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var now = DateTime.UtcNow;
            var template = new NotificationTemplate
            {
                ClientId = caller.ClientId, TenantId = caller.TenantId, CreatedAt = now, CreatedBy = caller.Actor.Name, UpdatedAt = now, UpdatedBy = caller.Actor.Name
            };
            if (await ApplyAsync(template, request, templates, rules, policies, caller, cancellationToken) is { Count: > 0 } errors)
            {
                return Results.ValidationProblem(errors);
            }

            template.Code ??= await numbers.TemplateAsync(caller.ClientId, ScreenFields(template).Channel, cancellationToken);
            template = await templates.CreateAsync(template, cancellationToken);
            await versions.AddAsync(NotificationTemplateVersions.Of(template, Note(request) ?? "Initial version", caller.Actor.Name, now), cancellationToken);
            await eventLogger.LogAsync(EntityName, template.Id, $"{template.Code} {template.Name}", EventAction.Created, cancellationToken);
            return Results.Created($"/api/notification-engine/templates/{template.Id}", NotificationTemplateResponse.From(template));
        }, A360Actions.Create);

    private static Task<IResult> UpdateAsync(
        string id, SaveNotificationTemplateRequest request, HttpContext context, NotificationTemplateRepository templates, NotificationRuleRepository rules,
        EscalationPolicyRepository policies, NotificationTemplateVersionRepository versions, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await OwnAsync(id, templates, caller, cancellationToken) is not { } template)
            {
                return Results.NotFound();
            }

            var before = NotificationTemplateVersions.Of(template, "Earlier version", template.UpdatedBy ?? template.CreatedBy, template.UpdatedAt ?? template.CreatedAt);
            if (await ApplyAsync(template, request, templates, rules, policies, caller, cancellationToken) is { Count: > 0 } errors)
            {
                return Results.ValidationProblem(errors);
            }

            var change = NotificationTemplateVersions.Difference(before, template);
            if (change is not null) template.Revision++;
            template.UpdatedAt = DateTime.UtcNow;
            template.UpdatedBy = caller.Actor.Name;
            await templates.UpdateAsync(template.Id, template, cancellationToken);
            if (change is not null)
            {
                await versions.AddAsync(before, cancellationToken);  // templates from before versions were kept
                await versions.AddAsync(NotificationTemplateVersions.Of(template, Note(request) ?? change, template.UpdatedBy, template.UpdatedAt), cancellationToken);
            }

            await eventLogger.LogAsync(EntityName, template.Id, $"{template.Code} {template.Name}", EventAction.Updated, cancellationToken);
            return Results.Ok(NotificationTemplateResponse.From(template, await UsedByAsync(template.Code, rules, policies, cancellationToken)));
        }, A360Actions.Edit);

    private static Task<IResult> DeleteAsync(
        string id, HttpContext context, NotificationTemplateRepository templates, NotificationRuleRepository rules, EscalationPolicyRepository policies,
        NotificationScheduleRepository schedules, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await OwnAsync(id, templates, caller, cancellationToken) is not { } template)
            {
                return Results.NotFound();
            }

            var usedBy = (await UsedByAsync(template.Code, rules, policies, cancellationToken))
                .Concat((await schedules.NamesUsingTemplateAsync(template.Code, cancellationToken)).Select(n => $"schedule \"{n}\"")).ToList();
            if (usedBy.Count > 0)
            {
                return Results.Conflict(new { message = $"{template.Code} is used by {string.Join(", ", usedBy)}. Archive it, or change those first." });
            }

            template.IsDeleted = true;
            template.UpdatedAt = DateTime.UtcNow;
            template.UpdatedBy = caller.Actor.Name;
            await templates.UpdateAsync(template.Id, template, cancellationToken);
            await eventLogger.LogAsync(EntityName, template.Id, $"{template.Code} {template.Name}", EventAction.Deleted, cancellationToken);
            return Results.NoContent();
        }, A360Actions.Delete);

    private static Task<IResult> CloneAsync(
        string id, HttpContext context, NotificationTemplateRepository templates, NotificationNumbers numbers, NotificationTemplateVersionRepository versions, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await templates.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } source)
            {
                return Results.NotFound();
            }

            var now = DateTime.UtcNow;
            var copy = new NotificationTemplate
            {
                Code = await numbers.TemplateAsync(caller.ClientId, ScreenFields(source).Channel, cancellationToken), Name = $"{source.Name} (copy)",
                Description = source.Description, EventType = source.EventType, Category = source.Category, Email = source.Email, Sms = source.Sms, InApp = source.InApp,
                SampleData = new Dictionary<string, string>(source.SampleData), Status = NotificationTemplateStatus.Draft,
                ClientId = caller.ClientId, TenantId = caller.TenantId, CreatedAt = now, CreatedBy = caller.Actor.Name, UpdatedAt = now, UpdatedBy = caller.Actor.Name
            };
            copy = await templates.CreateAsync(copy, cancellationToken);
            await versions.AddAsync(NotificationTemplateVersions.Of(copy, $"Copied from {source.Code}", caller.Actor.Name, now), cancellationToken);
            await eventLogger.LogAsync(EntityName, copy.Id, $"{copy.Code} {copy.Name} (from {source.Code})", EventAction.Created, cancellationToken);
            return Results.Created($"/api/notification-engine/templates/{copy.Id}", NotificationTemplateResponse.From(copy));
        }, A360Actions.Create);

    private static async Task<IReadOnlyList<string>> UsedByAsync(
        string code, NotificationRuleRepository rules, EscalationPolicyRepository policies, CancellationToken cancellationToken) =>
        (await rules.NamesUsingTemplateAsync(code, cancellationToken)).Select(n => $"rule \"{n}\"")
        .Concat((await policies.CodesUsingTemplateAsync(code, cancellationToken)).Select(c => $"escalation policy {c}")).ToList();

    private static string? Note(SaveNotificationTemplateRequest request) =>
        string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim() is { Length: > 200 } note ? note[..200] : request.Note.Trim();

    internal static async Task<NotificationTemplate?> OwnAsync(string id, NotificationTemplateRepository templates, PlatformCaller caller, CancellationToken cancellationToken) =>
        await templates.GetVisibleAsync(id, caller.ClientId, cancellationToken) is { } template && (template.ClientId == caller.ClientId || caller.Actor.FullAccess)
            ? template
            : null;

    /// <summary>Checks a template as saved through any screen and copies it onto <paramref name="template"/>; the errors by field (none: applied).</summary>
    public static async Task<Dictionary<string, string[]>> ApplyAsync(
        NotificationTemplate template, SaveNotificationTemplateRequest request, NotificationTemplateRepository templates, NotificationRuleRepository rules,
        EscalationPolicyRepository policies, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        void Add(string field, string message) => errors[field] = errors.TryGetValue(field, out var list) ? [.. list, message] : [message];

        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > 150) Add("Name", "Name is required (at most 150 characters)");
        var code = string.IsNullOrWhiteSpace(request.Code) ? null : request.Code.Trim();
        if (code is not null && (code.Length > 30 || !Regex.IsMatch(code, "^[A-Za-z0-9][A-Za-z0-9_-]*$")))
            Add("Code", "Code is at most 30 letters, digits, '-' or '_'");
        else if (code is not null && template.Code is not null && !code.Equals(template.Code, StringComparison.OrdinalIgnoreCase)
                 && (await UsedByAsync(template.Code, rules, policies, cancellationToken)).Count > 0)
            Add("Code", "The code can't change while rules or escalation policies use it");
        else if (code is not null && !code.Equals(template.Code, StringComparison.OrdinalIgnoreCase)
                 && await templates.CodeTakenAsync(code, caller.ClientId, template.Id, cancellationToken))
            Add("Code", $"Code {code} is already used");
        var status = request.Status is null ? template.Status ?? NotificationTemplateStatus.Active
            : NotificationTemplateStatus.All.FirstOrDefault(s => s.Equals(request.Status.Trim(), StringComparison.OrdinalIgnoreCase));
        if (status is null) Add("Status", $"Status is one of {string.Join(", ", NotificationTemplateStatus.All)}");

        var email = request.Email is { } e && (!string.IsNullOrWhiteSpace(e.Subject) || !string.IsNullOrWhiteSpace(e.Body)) ? e : null;
        var sms = request.Sms is { } s && !string.IsNullOrWhiteSpace(s.Text) ? s : null;
        var inApp = request.InApp is { } i && (!string.IsNullOrWhiteSpace(i.Title) || !string.IsNullOrWhiteSpace(i.Message)) ? i : null;
        if (request.Channel is not null)
        {
            // The Templates screen: one channel, category, subject (an SMS has none) and message.
            var channel = NotificationCatalog.Channel(request.Channel);
            if (channel is null) Add("Channel", "Channel is Email, SMS or In-App");
            if (string.IsNullOrWhiteSpace(request.Category)) Add("Category", "Category is required");
            if ((string.IsNullOrWhiteSpace(request.Subject) && channel != NotificationChannelNames.Sms) || request.Subject?.Trim().Length > 300) Add("Subject", "Subject is required (at most 300 characters)");
            if (string.IsNullOrWhiteSpace(request.Message)) Add("Message", "Message is required");
            var subject = request.Subject?.Trim() ?? "";
            var message = request.Message ?? "";
            // A template with wording for more channels keeps the others: the screen shows and changes only this one.
            var keep = channel is not null && template.Channels().Contains(channel);
            email = channel == NotificationChannelNames.Email ? new NotificationEmailContent { Subject = subject, Body = message } : keep ? template.Email : null;
            sms = channel == NotificationChannelNames.Sms ? new NotificationSmsContent { Subject = subject, Text = message } : keep ? template.Sms : null;
            inApp = channel == NotificationChannelNames.InApp ? new NotificationInAppContent { Title = subject, Message = message } : keep ? template.InApp : null;
        }
        else if (email is null && sms is null && inApp is null) Add("Channels", "Write the wording for at least one channel (in-app, email or SMS)");
        if (request.Category?.Trim().Length > 100) Add("Category", "Category is at most 100 characters");
        if (email is not null)
        {
            if (string.IsNullOrWhiteSpace(email.Subject) || email.Subject.Length > 300) Add("Email", "The email needs a subject (at most 300 characters)");
            if (string.IsNullOrWhiteSpace(email.Body) || email.Body.Length > 50000) Add("Email", "The email needs a body (at most 50000 characters)");
        }

        if (sms?.Text.Length > 1000) Add("Sms", "SMS text is at most 1000 characters");
        if (inApp is not null && (string.IsNullOrWhiteSpace(inApp.Title) || inApp.Title.Length > 300)) Add("InApp", "The in-app notification needs a title (at most 300 characters)");
        if (inApp?.Message?.Length > 2000) Add("InApp", "The in-app message is at most 2000 characters");
        foreach (var (field, text) in new[] { ("Email", email?.Subject), ("Email", email?.Body), ("Sms", sms?.Text), ("InApp", inApp?.Title), ("InApp", inApp?.Message) })
        {
            if (NotificationText.HasBrokenPlaceholder(text)) Add(field, "A placeholder is written wrong: use {{name}} (letters, digits, '.', '_' or '-')");
        }

        if (NotificationText.CheckData(request.SampleData) is { Count: > 0 } dataErrors) errors["SampleData"] = [.. dataErrors];
        if (errors.Count > 0)
        {
            return errors;
        }

        template.Code = code ?? template.Code!;  // null for a new template until it is numbered
        template.Name = request.Name!.Trim();
        if (request.Channel is null || request.Description is not null) template.Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();
        if (request.Channel is null || request.EventType is not null) template.EventType = string.IsNullOrWhiteSpace(request.EventType) ? null : request.EventType.Trim();
        template.Category = string.IsNullOrWhiteSpace(request.Category) ? null : request.Category.Trim();
        template.Status = status;
        template.Email = email is null ? null : new NotificationEmailContent { Subject = email.Subject.Trim(), Body = email.Body };
        template.Sms = sms is null ? null : new NotificationSmsContent { Subject = string.IsNullOrWhiteSpace(sms.Subject) ? null : sms.Subject.Trim(), Text = sms.Text.Trim() };
        template.InApp = inApp is null ? null : new NotificationInAppContent { Title = inApp.Title.Trim(), Message = string.IsNullOrWhiteSpace(inApp.Message) ? null : inApp.Message.Trim() };
        template.SampleData = request.SampleData ?? template.SampleData;
        return errors;
    }
}
