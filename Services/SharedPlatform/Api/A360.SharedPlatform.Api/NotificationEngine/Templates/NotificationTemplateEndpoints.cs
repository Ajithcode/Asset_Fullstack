using System.Text.RegularExpressions;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;

namespace A360.SharedPlatform.Api.NotificationEngine.Templates;

public sealed record SaveNotificationTemplateRequest(
    string? Code, string? Name, string? Description, string? EventType, string? Category, string? Status, NotificationEmailContent? Email,
    NotificationSmsContent? Sms, NotificationInAppContent? InApp, Dictionary<string, string>? SampleData);

/// <summary>Preview a saved template (<see cref="TemplateId"/>) or unsaved wording, with data (or the template's sample data).</summary>
public sealed record PreviewNotificationTemplateRequest(
    string? TemplateId, NotificationEmailContent? Email, NotificationSmsContent? Sms, NotificationInAppContent? InApp, Dictionary<string, string>? Data);

public sealed record NotificationTemplatePreview(
    string? InAppTitle, string? InAppMessage, string? EmailSubject, string? EmailBody, string? SmsText, int? SmsSegments, IReadOnlyList<string> MissingPlaceholders);

public sealed record NotificationTemplateResponse(
    string Id, string Code, string Name, string? Description, string? EventType, string? Category, string Status, IReadOnlyList<string> Channels,
    NotificationEmailContent? Email, NotificationSmsContent? Sms, NotificationInAppContent? InApp, Dictionary<string, string> SampleData,
    IReadOnlyList<string> Placeholders, int Revision, IReadOnlyList<string>? UsedBy, DateTime? UpdatedAt, string? UpdatedBy)
{
    public static NotificationTemplateResponse From(NotificationTemplate t, IReadOnlyList<string>? usedBy = null) => new(
        t.Id, t.Code, t.Name, t.Description, t.EventType, t.Category, t.Status ?? NotificationTemplateStatus.Active, t.Channels(), t.Email, t.Sms, t.InApp,
        t.SampleData, NotificationTemplates.PlaceholdersOf(t.Email, t.Sms, t.InApp), t.Revision, usedBy, t.UpdatedAt, t.UpdatedBy);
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
        EscalationPolicyRepository policies, NotificationNumbers numbers, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger,
        CancellationToken cancellationToken) =>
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

            template.Code ??= await numbers.TemplateAsync(caller.ClientId, cancellationToken);
            template = await templates.CreateAsync(template, cancellationToken);
            await eventLogger.LogAsync(EntityName, template.Id, $"{template.Code} {template.Name}", EventAction.Created, cancellationToken);
            return Results.Created($"/api/notification-engine/templates/{template.Id}", NotificationTemplateResponse.From(template));
        }, A360Actions.Create);

    private static Task<IResult> UpdateAsync(
        string id, SaveNotificationTemplateRequest request, HttpContext context, NotificationTemplateRepository templates, NotificationRuleRepository rules,
        EscalationPolicyRepository policies, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await OwnAsync(id, templates, caller, cancellationToken) is not { } template)
            {
                return Results.NotFound();
            }

            if (await ApplyAsync(template, request, templates, rules, policies, caller, cancellationToken) is { Count: > 0 } errors)
            {
                return Results.ValidationProblem(errors);
            }

            template.Revision++;
            template.UpdatedAt = DateTime.UtcNow;
            template.UpdatedBy = caller.Actor.Name;
            await templates.UpdateAsync(template.Id, template, cancellationToken);
            await eventLogger.LogAsync(EntityName, template.Id, $"{template.Code} {template.Name}", EventAction.Updated, cancellationToken);
            return Results.Ok(NotificationTemplateResponse.From(template, await UsedByAsync(template.Code, rules, policies, cancellationToken)));
        }, A360Actions.Edit);

    private static Task<IResult> DeleteAsync(
        string id, HttpContext context, NotificationTemplateRepository templates, NotificationRuleRepository rules, EscalationPolicyRepository policies,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await OwnAsync(id, templates, caller, cancellationToken) is not { } template)
            {
                return Results.NotFound();
            }

            if (await UsedByAsync(template.Code, rules, policies, cancellationToken) is { Count: > 0 } usedBy)
            {
                return Results.Conflict(new { message = $"{template.Code} is used by {string.Join(", ", usedBy)}. Set it Inactive, or change those first." });
            }

            template.IsDeleted = true;
            template.UpdatedAt = DateTime.UtcNow;
            template.UpdatedBy = caller.Actor.Name;
            await templates.UpdateAsync(template.Id, template, cancellationToken);
            await eventLogger.LogAsync(EntityName, template.Id, $"{template.Code} {template.Name}", EventAction.Deleted, cancellationToken);
            return Results.NoContent();
        }, A360Actions.Delete);

    private static Task<IResult> CloneAsync(
        string id, HttpContext context, NotificationTemplateRepository templates, NotificationNumbers numbers, ICurrentUserAccessor currentUser,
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
                Code = await numbers.TemplateAsync(caller.ClientId, cancellationToken), Name = $"{source.Name} (copy)", Description = source.Description,
                EventType = source.EventType, Category = source.Category, Email = source.Email, Sms = source.Sms, InApp = source.InApp,
                SampleData = new Dictionary<string, string>(source.SampleData), Status = NotificationTemplateStatus.Active,
                ClientId = caller.ClientId, TenantId = caller.TenantId, CreatedAt = now, CreatedBy = caller.Actor.Name, UpdatedAt = now, UpdatedBy = caller.Actor.Name
            };
            copy = await templates.CreateAsync(copy, cancellationToken);
            await eventLogger.LogAsync(EntityName, copy.Id, $"{copy.Code} {copy.Name} (from {source.Code})", EventAction.Created, cancellationToken);
            return Results.Created($"/api/notification-engine/templates/{copy.Id}", NotificationTemplateResponse.From(copy));
        }, A360Actions.Create);

    private static async Task<IReadOnlyList<string>> UsedByAsync(
        string code, NotificationRuleRepository rules, EscalationPolicyRepository policies, CancellationToken cancellationToken) =>
        (await rules.NamesUsingTemplateAsync(code, cancellationToken)).Select(n => $"rule \"{n}\"")
        .Concat((await policies.CodesUsingTemplateAsync(code, cancellationToken)).Select(c => $"escalation policy {c}")).ToList();

    private static async Task<NotificationTemplate?> OwnAsync(string id, NotificationTemplateRepository templates, PlatformCaller caller, CancellationToken cancellationToken) =>
        await templates.GetVisibleAsync(id, caller.ClientId, cancellationToken) is { } template && (template.ClientId == caller.ClientId || caller.Actor.FullAccess)
            ? template
            : null;

    private static async Task<Dictionary<string, string[]>> ApplyAsync(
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
        if (status is null) Add("Status", "Status is Active or Inactive");

        var email = request.Email is { } e && (!string.IsNullOrWhiteSpace(e.Subject) || !string.IsNullOrWhiteSpace(e.Body)) ? e : null;
        var sms = request.Sms is { } s && !string.IsNullOrWhiteSpace(s.Text) ? s : null;
        var inApp = request.InApp is { } i && (!string.IsNullOrWhiteSpace(i.Title) || !string.IsNullOrWhiteSpace(i.Message)) ? i : null;
        if (email is null && sms is null && inApp is null) Add("Channels", "Write the wording for at least one channel (in-app, email or SMS)");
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
        template.Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();
        template.EventType = string.IsNullOrWhiteSpace(request.EventType) ? null : request.EventType.Trim();
        template.Category = string.IsNullOrWhiteSpace(request.Category) ? null : request.Category.Trim();
        template.Status = status;
        template.Email = email is null ? null : new NotificationEmailContent { Subject = email.Subject.Trim(), Body = email.Body };
        template.Sms = sms is null ? null : new NotificationSmsContent { Text = sms.Text.Trim() };
        template.InApp = inApp is null ? null : new NotificationInAppContent { Title = inApp.Title.Trim(), Message = string.IsNullOrWhiteSpace(inApp.Message) ? null : inApp.Message.Trim() };
        template.SampleData = request.SampleData ?? template.SampleData;
        return errors;
    }
}
