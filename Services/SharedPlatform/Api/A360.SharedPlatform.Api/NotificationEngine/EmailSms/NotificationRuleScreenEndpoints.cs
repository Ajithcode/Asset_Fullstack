using A360.Repository.Activity;
using A360.Security;
using A360.SharedPlatform.Api.Common;

namespace A360.SharedPlatform.Api.NotificationEngine.EmailSms;

/// <summary>
/// The Create Notification Rule form (Email / SMS / In-App screen): Rule Name, Event / Trigger, Template, Channels (Email,
/// SMS, In-App), Recipients (Requestor, Assignee, Supervisor, Head of Maintenance, Asset Operations Team, Inventory Team,
/// Inspection Team, Operations Leadership; users, roles or addresses also work), Execution, Retry Policy (a preset's value or
/// label, or RetryDelaysMinutes), Status and Description.
/// </summary>
public sealed record NotificationRuleFormRequest(
    string? Name, string? Event, string? Template, List<string>? Channels, List<string>? Recipients, string? Execution, string? RetryPolicy,
    List<int>? RetryDelaysMinutes, string? Status, string? Description);

/// <summary>A notification rule: the list row (Rule Name, Event / Trigger, Channels, Template, Status, Last Executed) and the form's fields.</summary>
public sealed record NotificationRuleScreenResponse(
    string Id, string Name, string? Event, string? EventLabel, string? Module, IReadOnlyList<string> Channels, IReadOnlyList<string> ChannelLabels, string? Template,
    IReadOnlyList<string> Recipients, string Execution, string ExecutionLabel, string RetryPolicy, IReadOnlyList<int>? RetryDelaysMinutes, string Status,
    DateTime? LastExecutedAt, long ExecutionCount, string? Description, DateTime? CreatedAt, string? CreatedBy, DateTime? UpdatedAt, string? UpdatedBy, string? Number)
{
    public static NotificationRuleScreenResponse From(NotificationRule r)
    {
        var eventType = r.EventTypes.FirstOrDefault();
        var recipients = r.Recipients.Groups.Concat(r.Recipients.Users).Concat(r.Recipients.Roles).Concat(r.Recipients.Addresses)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return new NotificationRuleScreenResponse(
            r.Id, r.Name, eventType, eventType is null ? null : NotificationCatalog.EventLabel(eventType),
            r.Module ?? NotificationCatalog.Events.FirstOrDefault(e => e.Code.Equals(eventType, StringComparison.OrdinalIgnoreCase))?.Module,
            r.Channels, r.Channels.Select(NotificationCatalog.ChannelLabel).ToList(), r.TemplateCode, recipients, r.Execution.Mode,
            NotificationExecutionLabels.Label(r.Execution.Mode), NotificationRetryPresets.Label(r.RetryPolicy), r.RetryPolicy?.DelaysMinutes,
            r.Status ?? NotificationRuleStatus.Active, r.LastExecutedAt, r.ExecutionCount, r.Description, r.CreatedAt, r.CreatedBy, r.UpdatedAt, r.UpdatedBy,
            r.Number);
    }
}

/// <summary>
/// Notification Engine › Email / SMS / In-App screen: notification rules (an event, a template, channels and recipient
/// groups), their list and delivery tiles, form options, get / create / update / delete. Reading needs the Shared
/// Platform Services view permission; changes need create / edit / delete.
/// </summary>
public static class NotificationRuleScreenEndpoints
{
    private const string Route = "/api/notification-engine/notification-rules";

    public static void MapNotificationRuleScreenEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup(Route).WithTags("Notification Engine · Email / SMS / In-App");
        group.MapGet("", ListAsync).WithName("GetNotificationRuleList");
        group.MapGet("/summary", SummaryAsync).WithName("GetNotificationRuleSummary");
        group.MapGet("/form-options", FormOptionsAsync).WithName("GetNotificationRuleFormOptions");
        group.MapGet("/{id}", GetAsync).WithName("GetNotificationRuleForm");
        group.MapPost("", CreateAsync).WithName("CreateNotificationRuleForm");
        group.MapPut("/{id}", UpdateAsync).WithName("UpdateNotificationRuleForm");
        group.MapDelete("/{id}", DeleteAsync).WithName("DeleteNotificationRuleForm");
        group.MapPost("/{id}/status", StatusAsync).WithName("SetNotificationRuleStatus");
        group.MapPost("/{id}/test", TestAsync).WithName("TestNotificationRuleForm");
    }

    /// <summary>The list: search (name, event, template), channel (Email, SMS, In-App) and status; paged.</summary>
    private static Task<IResult> ListAsync(
        string? search, string? channel, string? status, int? page, int? pageSize, HttpContext context, NotificationRuleRepository rules,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var wantedChannel = NotificationRuleScreen.All(channel) ? null : NotificationCatalog.Channel(channel);
            var rows = (await NotificationRuleScreen.OfKindAsync(NotificationRuleKinds.Notification, rules, caller, cancellationToken))
                .Select(NotificationRuleScreenResponse.From)
                .Where(r => NotificationRuleScreen.Has(r.Status, status)
                            && (NotificationRuleScreen.All(channel) || (wantedChannel is not null && r.Channels.Contains(wantedChannel)))
                            && (string.IsNullOrWhiteSpace(search) || new[] { r.Name, r.Event, r.EventLabel, r.Template }
                                .Any(v => v?.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase) == true)))
                .OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToList();
            return Results.Ok(NotificationPage<NotificationRuleScreenResponse>.Slice(rows, page, pageSize));
        }, A360Actions.View);

    /// <summary>
    /// Tiles over the last <c>days</c> (30 by default): Total Notifications (emails, SMS and in-app), Delivered and Failed with their
    /// share, Pending (queued, held or waiting for a retry), Skipped; Scheduled (held messages and schedules that
    /// are on), templates; and the rules by status.
    /// </summary>
    private static Task<IResult> SummaryAsync(
        int? days, HttpContext context, NotificationDeliveryRepository deliveries, NotificationRuleRepository rules, NotificationScheduleRepository schedules,
        NotificationTemplateRepository templates, NotificationSender sender, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            await sender.SyncInAppAsync(cancellationToken);
            var since = DateTime.UtcNow.AddDays(-Math.Clamp(days ?? 30, 1, 365));
            var counts = await deliveries.CountsAsync(caller.ClientId, since, cancellationToken);
            int Count(params string[] statuses) => counts.Where(c => statuses.Contains(c.Status)).Sum(c => c.Count);
            var total = counts.Sum(c => c.Count);
            double? Share(int part) => total == 0 ? null : Math.Round(100.0 * part / total, 1);
            var delivered = Count(NotificationDeliveryStatus.Sent);
            var failed = Count(NotificationDeliveryStatus.Failed);
            var all = await NotificationRuleScreen.OfKindAsync(NotificationRuleKinds.Notification, rules, caller, cancellationToken);
            return Results.Ok(new
            {
                Since = since, TotalNotifications = total, Delivered = delivered, DeliveredPercent = Share(delivered), Failed = failed, FailedPercent = Share(failed),
                Pending = Count(NotificationDeliveryStatus.Held, NotificationDeliveryStatus.Queued, NotificationDeliveryStatus.Retrying), Skipped = Count(NotificationDeliveryStatus.Skipped),
                Scheduled = Count(NotificationDeliveryStatus.Held)
                            + (await schedules.SearchAsync(caller.ClientId, cancellationToken)).Count(s => s.Status == NotificationScheduleStatus.Active),
                Templates = (await templates.SearchAsync(caller.ClientId, null, null, null, null, cancellationToken)).Count,
                ByChannel = NotificationChannelNames.All.ToDictionary(
                    NotificationCatalog.ChannelLabel, ch => counts.Where(c => c.Channel == ch).Sum(c => c.Count)),
                TotalRules = all.Count, ActiveRules = all.Count(r => r.Status == NotificationRuleStatus.Active)
            });
        }, A360Actions.View);

    /// <summary>Everything the form lists: events, templates (with their channel and status), channels, recipient groups, executions, retry policies, statuses.</summary>
    private static Task<IResult> FormOptionsAsync(
        HttpContext context, NotificationTemplateRepository templates, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller => Results.Ok(new
        {
            Events = NotificationCatalog.Events,
            Templates = (await templates.SearchAsync(caller.ClientId, null, null, null, null, cancellationToken))
                .Where(t => t.Status is not (NotificationTemplateStatus.Inactive or NotificationTemplateStatus.Archived))
                .Select(t => new { t.Code, t.Name, Channels = t.Channels(), t.Category, Status = t.Status ?? NotificationTemplateStatus.Active }),
            Channels = NotificationChannelNames.All.Select(c => new { Value = c, Label = NotificationCatalog.ChannelLabel(c) }),
            RecipientGroups = NotificationRecipientGroups.All,
            Executions = NotificationExecutionLabels.Options,
            RetryPolicies = NotificationRetryPresets.All,
            DefaultRetryPolicy = NotificationRetryPresets.Default.Value,
            Statuses = NotificationRuleStatus.All
        }), A360Actions.View);

    private static Task<IResult> GetAsync(
        string id, HttpContext context, NotificationRuleRepository rules, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            await NotificationRuleScreen.OwnAsync(id, NotificationRuleKinds.Notification, rules, caller, false, cancellationToken) is { } rule
                ? Results.Ok(NotificationRuleScreenResponse.From(rule))
                : Results.NotFound(), A360Actions.View);

    private static Task<IResult> StatusAsync(
        string id, NotificationRuleStatusRequest request, HttpContext context, NotificationRuleRepository rules, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, caller => NotificationRuleScreen.StatusAsync(
            id, NotificationRuleKinds.Notification, request, NotificationRuleScreenResponse.From, rules, caller, eventLogger, cancellationToken), A360Actions.Edit);

    private static Task<IResult> TestAsync(
        string id, HttpContext context, NotificationRuleRepository rules, NotificationTemplateRepository templates, NotificationTester tester,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, caller =>
            NotificationRuleScreen.TestAsync(id, NotificationRuleKinds.Notification, rules, templates, tester, caller, cancellationToken), A360Actions.Edit);

    private static Task<IResult> CreateAsync(
        NotificationRuleFormRequest request, HttpContext context, NotificationRuleRepository rules, NotificationTemplateRepository templates,
        EscalationPolicyRepository policies, PlatformUsers users, NotificationNumbers numbers, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var (save, errors) = await FormAsync(request, new NotificationRule(), users, cancellationToken);
            return await NotificationRuleScreen.CreateAsync(NotificationRuleKinds.Notification, save, errors, NotificationRuleScreenResponse.From, Route, rules, templates,
                policies, users, caller, numbers, eventLogger, cancellationToken);
        }, A360Actions.Create);

    private static Task<IResult> UpdateAsync(
        string id, NotificationRuleFormRequest request, HttpContext context, NotificationRuleRepository rules, NotificationTemplateRepository templates,
        EscalationPolicyRepository policies, PlatformUsers users, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await NotificationRuleScreen.OwnAsync(id, NotificationRuleKinds.Notification, rules, caller, true, cancellationToken) is not { } existing)
            {
                return Results.NotFound();
            }

            var form = await FormAsync(request, existing, users, cancellationToken);
            return await NotificationRuleScreen.UpdateAsync(id, NotificationRuleKinds.Notification, _ => form, NotificationRuleScreenResponse.From, rules, templates,
                policies, users, caller, eventLogger, cancellationToken);
        }, A360Actions.Edit);

    private static Task<IResult> DeleteAsync(
        string id, HttpContext context, NotificationRuleRepository rules, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, caller =>
            NotificationRuleScreen.DeleteAsync(id, NotificationRuleKinds.Notification, rules, caller, eventLogger, cancellationToken), A360Actions.Delete);

    /// <summary>The form as a rule: one event, the template, the channels, and recipients sorted into groups, users, roles and addresses.</summary>
    private static async Task<(SaveNotificationRuleRequest Request, Dictionary<string, string[]> Errors)> FormAsync(
        NotificationRuleFormRequest form, NotificationRule rule, PlatformUsers users, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(form.Event)) errors["Event"] = ["Event / trigger is required"];
        if (string.IsNullOrWhiteSpace(form.Template)) errors["Template"] = ["Template is required"];
        var typed = NotificationRecipientParser.Split(form.Recipients);
        if (typed.Count == 0) errors["Recipients"] = ["Choose at least one recipient"];
        var (retry, retryError) = NotificationRuleScreen.Retry(form.RetryPolicy, form.RetryDelaysMinutes, rule);
        if (retryError is not null) errors["RetryPolicy"] = [retryError];
        var sorted = await NotificationRecipientParser.ClassifyAsync(typed, users, cancellationToken);
        var recipients = new NotificationRecipients
        {
            Groups = sorted.Groups, Users = sorted.Users, Roles = sorted.Roles, Addresses = sorted.Addresses, IncludeEventRecipients = false
        };
        var module = string.IsNullOrWhiteSpace(form.Event) ? null
            : NotificationCatalog.Events.FirstOrDefault(e => e.Code.Equals(NotificationCatalog.EventCode(form.Event), StringComparison.OrdinalIgnoreCase))?.Module;
        return (new SaveNotificationRuleRequest(
            form.Name, form.Description, form.Status, string.IsNullOrWhiteSpace(form.Event) ? [] : [form.Event], null, null, rule.Conditions, form.Channels,
            form.Template, recipients, rule.EscalationPolicyCode, module ?? rule.Module ?? "", rule.Priority, form.Execution, retry), errors);
    }
}
