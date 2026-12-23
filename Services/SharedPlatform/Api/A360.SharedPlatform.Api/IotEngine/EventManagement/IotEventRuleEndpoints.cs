using A360.Domain.Entities;
using A360.Domain.Notifications;
using A360.Repository.Activity;
using A360.Security;

namespace A360.SharedPlatform.Api.IotEngine.EventManagement;

public sealed record SaveIotEventRuleRequest(
    string? Code, string? Name, string? Description, string? Status, string? Kind, List<string>? DeviceIds, List<string>? DeviceTypes,
    List<string>? ConnectionIds, string? MetricKey, string? Operator, double? Value, double? Value2, string? TextValue, int? ConsecutiveReadings,
    string? Severity, bool? AutoResolve, List<string>? NotifyUsers, List<string>? NotifyRoles, string? Condition = null, string? EventType = null, string? Action = null,
    string? AssignTo = null, string? CorrelateBy = null, int? CorrelateMinutes = null, List<string>? Notify = null);

public sealed record IotRuleConditionRequest(string? Condition);

public sealed record IotRuleStatusRequest(string? Status);

/// <summary>Try a rule's threshold on a value without saving anything.</summary>
public sealed record IotRuleTestRequest(string? Operator, double? Value, double? Value2, string? TextValue, double? Number, bool? Flag, string? Text);

/// <summary>
/// Event Management › Rules: when device data becomes an event (threshold held for N readings, or the device going
/// offline), for which devices, how severe and who is told. Needs the Shared Platform Services permissions.
/// </summary>
public static class IotEventRuleEndpoints
{
    private const string Entity = "IotEventRule";

    public static void MapIotEventRuleEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/iot-engine/rules").WithTags("IoT Engine · Event Management");
        group.MapGet("", SearchAsync).WithName("GetIotEventRules");
        group.MapGet("/options", () => Results.Ok(new
        {
            Kinds = IotRuleKinds.All,
            Operators = IotRuleOperators.All,
            RangedOperators = IotRuleOperators.Ranged,
            Statuses = IotEventRuleStatus.All,
            Severities = NotificationSeverities.All,
            Actions = IotRuleActions.All,
            Correlations = IotCorrelations.All,
            ConditionHelp = IotConditionParser.Help
        })).WithName("GetIotEventRuleOptions");
        group.MapGet("/screen", ScreenAsync).WithName("GetIotRuleScreen");
        group.MapPost("/condition", ConditionAsync).WithName("CheckIotRuleCondition");
        group.MapPost("/{id}/status", StatusAsync).WithName("SetIotEventRuleStatus");
        group.MapPost("/test", Test).WithName("TestIotEventRule");
        group.MapGet("/{id}", GetAsync).WithName("GetIotEventRule");
        group.MapPost("", CreateAsync).WithName("CreateIotEventRule");
        group.MapPut("/{id}", UpdateAsync).WithName("UpdateIotEventRule");
        group.MapDelete("/{id}", DeleteAsync).WithName("DeleteIotEventRule");
    }

    private static Task<IResult> SearchAsync(
        string? kind, string? status, string? metric, string? search, HttpContext context, IotEventRuleRepository rules, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(await rules.SearchAsync(caller.ClientId, kind, status, metric, search, cancellationToken)), A360Actions.View);

    /// <summary>The rules as Data Processing and Event Management list them: condition in words, action, type, correlation and events in 24 hours.</summary>
    private static Task<IResult> ScreenAsync(
        HttpContext context, IotEventRuleRepository rules, IotEventRepository events, IotDeviceRepository devices, PlatformUsers users, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var found = await rules.SearchAsync(caller.ClientId, null, null, null, null, cancellationToken);
            var units = (await devices.MetricsAsync(caller.ClientId, cancellationToken)).ToDictionary(m => m.Key, m => m.Unit, StringComparer.OrdinalIgnoreCase);
            var hits = await events.CountByRuleSinceAsync(caller.ClientId, DateTime.UtcNow.AddHours(-24), cancellationToken);
            var names = await users.NamesAsync(found.SelectMany(r => r.NotifyUsers.Append(r.AssignTo!)), cancellationToken);
            return Results.Ok(found.Select(r => new
            {
                r.Id, r.Code, r.Name, r.Kind, Condition = IotRuleEvaluator.Describe(r, r.MetricKey is null ? null : units.GetValueOrDefault(r.MetricKey)), r.Action, r.EventType, r.Severity,
                Correlation = r is { CorrelateBy: { } by, CorrelateMinutes: { } minutes } ? $"{by}, {minutes} min" : null, r.CorrelateBy, r.CorrelateMinutes,
                Enabled = r.Status == IotEventRuleStatus.Active, Hits24h = hits.GetValueOrDefault(r.Id), AssignTo = r.AssignTo is null ? null : names.GetValueOrDefault(r.AssignTo, r.AssignTo),
                Notify = r.NotifyRoles.Concat(r.NotifyUsers.Select(u => names.GetValueOrDefault(u, u))), CanChange = r.ClientId == caller.ClientId || caller.Actor.FullAccess
            }));
        }, A360Actions.View);

    /// <summary>What a condition as typed means, or what is wrong with it.</summary>
    private static Task<IResult> ConditionAsync(
        IotRuleConditionRequest request, HttpContext context, IotDeviceRepository devices, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(IotConditionParser.Parse(request.Condition, await devices.MetricsAsync(caller.ClientId, cancellationToken))), A360Actions.View);

    private static Task<IResult> StatusAsync(
        string id, IotRuleStatusRequest request, HttpContext context, IotEventRuleRepository rules, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var status = IotText.Pick(request.Status, IotEventRuleStatus.All, "");
            if (status.Length == 0) return Results.ValidationProblem(new Dictionary<string, string[]> { ["Status"] = ["Status is Active or Inactive"] });
            if (await rules.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } rule || (rule.ClientId != caller.ClientId && !caller.Actor.FullAccess)) return Results.NotFound();
            rule.Status = status;
            rule.UpdatedAt = DateTime.UtcNow;
            rule.UpdatedBy = caller.Actor.Name;
            await rules.UpdateAsync(rule.Id, rule, cancellationToken);
            await eventLogger.LogAsync(Entity, rule.Id, $"{rule.Code} {rule.Name}", status == IotEventRuleStatus.Active ? "Enabled" : "Disabled", cancellationToken);
            return Results.Ok(rule);
        }, A360Actions.Edit);

    private static Task<IResult> GetAsync(
        string id, HttpContext context, IotEventRuleRepository rules, IotEventRepository events, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            await rules.GetVisibleAsync(id, caller.ClientId, cancellationToken) is { } rule
                ? Results.Ok(new { Rule = rule, Condition = IotRuleEvaluator.Describe(rule, null), OpenEvents = await events.CountOpenForRuleAsync(rule.Id, cancellationToken) })
                : Results.NotFound(), A360Actions.View);

    private static IResult Test(IotRuleTestRequest request)
    {
        var rule = new IotEventRule { Kind = IotRuleKinds.Threshold, MetricKey = "value", Operator = request.Operator, Value = request.Value, Value2 = request.Value2, TextValue = request.TextValue };
        var value = new IotReadingValue { Key = "value", Number = request.Number, Flag = request.Flag, Text = request.Text };
        return Results.Ok(new { Breaks = IotRuleEvaluator.Breaks(rule, value), Condition = IotRuleEvaluator.Describe(rule, null) });
    }

    private static Task<IResult> CreateAsync(
        SaveIotEventRuleRequest request, HttpContext context, IotEventRuleRepository rules, IotNumbers numbers, IotRuleLookups lookups, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var now = DateTime.UtcNow;
            var rule = new IotEventRule
            {
                Status = IotEventRuleStatus.Active, ClientId = caller.ClientId, TenantId = caller.TenantId, CreatedAt = now, CreatedBy = caller.Actor.Name,
                UpdatedAt = now, UpdatedBy = caller.Actor.Name
            };
            if (await ApplyAsync(rule, request, rules, lookups, caller, cancellationToken) is { Count: > 0 } errors)
            {
                return Results.ValidationProblem(errors);
            }

            rule.Code ??= await numbers.RuleAsync(caller.ClientId, cancellationToken);
            rule = await rules.CreateAsync(rule, cancellationToken);
            await eventLogger.LogAsync(Entity, rule.Id, $"{rule.Code} {rule.Name}", EventAction.Created, cancellationToken);
            return Results.Created($"/api/iot-engine/rules/{rule.Id}", rule);
        }, A360Actions.Create);

    /// <summary>A changed threshold starts counting readings in a row afresh; open events stay until they resolve.</summary>
    private static Task<IResult> UpdateAsync(
        string id, SaveIotEventRuleRequest request, HttpContext context, IotEventRuleRepository rules, IotRuleStateRepository states, IotRuleLookups lookups,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await rules.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } rule
                || (rule.ClientId != caller.ClientId && !caller.Actor.FullAccess))
            {
                return Results.NotFound();
            }

            var before = IotRuleEvaluator.Describe(rule, null);
            if (await ApplyAsync(rule, request, rules, lookups, caller, cancellationToken) is { Count: > 0 } errors)
            {
                return Results.ValidationProblem(errors);
            }

            rule.UpdatedAt = DateTime.UtcNow;
            rule.UpdatedBy = caller.Actor.Name;
            await rules.UpdateAsync(rule.Id, rule, cancellationToken);
            if (before != IotRuleEvaluator.Describe(rule, null))
            {
                await states.DeleteForRuleAsync(rule.Id, cancellationToken);
            }

            await eventLogger.LogAsync(Entity, rule.Id, $"{rule.Code} {rule.Name}", EventAction.Updated, cancellationToken);
            return Results.Ok(rule);
        }, A360Actions.Edit);

    private static Task<IResult> DeleteAsync(
        string id, HttpContext context, IotEventRuleRepository rules, IotEventRepository events, IotRuleStateRepository states, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await rules.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } rule
                || (rule.ClientId != caller.ClientId && !caller.Actor.FullAccess))
            {
                return Results.NotFound();
            }

            var open = await events.CountOpenForRuleAsync(rule.Id, cancellationToken);
            if (open > 0)
            {
                return Results.Conflict(new { message = $"{rule.Code} has {open} open event(s). Resolve them first, or set the rule Inactive." });
            }

            rule.IsDeleted = true;
            rule.UpdatedAt = DateTime.UtcNow;
            rule.UpdatedBy = caller.Actor.Name;
            await rules.UpdateAsync(rule.Id, rule, cancellationToken);
            await states.DeleteForRuleAsync(rule.Id, cancellationToken);
            await eventLogger.LogAsync(Entity, rule.Id, $"{rule.Code} {rule.Name}", EventAction.Deleted, cancellationToken);
            return Results.NoContent();
        }, A360Actions.Delete);

    private static async Task<IotErrors> ApplyAsync(
        IotEventRule rule, SaveIotEventRuleRequest request, IotEventRuleRepository rules, IotRuleLookups lookups, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var errors = new IotErrors();
        if (request.Condition is not null)
        {
            // As typed on the screens; it stands in for the separate fields.
            var c = IotConditionParser.Parse(request.Condition, await lookups.MetricsAsync(caller.ClientId, cancellationToken));
            if (c.Error is not null) errors.Add("Condition", c.Error);
            else request = request with { Kind = c.Kind, MetricKey = c.MetricKey, Operator = c.Operator, Value = c.Value, Value2 = c.Value2, TextValue = c.TextValue, ConsecutiveReadings = c.Readings };
        }

        var events = (await lookups.Settings.GetAsync(caller.ClientId, cancellationToken)).Events;
        var type = events.AllTypes().FirstOrDefault(t => t.Name.Equals((request.EventType ?? rule.EventType)?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (IotText.Clean(request.EventType) is { } wanted && type is null) errors.Add("EventType", $"There is no event type {wanted}");
        var action = IotText.Pick(request.Action, IotRuleActions.All, rule.Action);
        if (action.Length == 0) errors.Add("Action", $"Action is one of {string.Join(", ", IotRuleActions.All)}");
        var correlateBy = string.IsNullOrWhiteSpace(request.CorrelateBy) ? (request.CorrelateBy is null ? rule.CorrelateBy : null) : IotText.Pick(request.CorrelateBy, IotCorrelations.All, "");
        var correlateMinutes = request.CorrelateMinutes ?? rule.CorrelateMinutes;
        if (correlateBy?.Length == 0) errors.Add("CorrelateBy", $"Correlation is one of {string.Join(", ", IotCorrelations.All)}");
        else if (correlateBy is not null && correlateMinutes is not (>= 1 and <= 10080)) errors.Add("CorrelateMinutes", "1 minute to 7 days");
        if (request.Notify is not null)
        {
            var (people, unknown) = await lookups.People.ClassifyAsync(request.Notify, cancellationToken);
            if (unknown.Count + people.Addresses.Count > 0) errors.Add("Notify", $"Not an active user or role: {string.Join(", ", unknown.Concat(people.Addresses))}");
            request = request with { NotifyUsers = people.Users, NotifyRoles = people.Roles };
        }

        string? assignTo = null;
        if (action == IotRuleActions.RaiseIncident)
        {
            var person = IotText.Clean(request.AssignTo) ?? rule.AssignTo;
            assignTo = person is null ? null : (await lookups.People.ClassifyAsync([person], cancellationToken)).People.Users.FirstOrDefault();
            if (assignTo is null) errors.Add("AssignTo", person is null ? "Say who incidents are assigned to" : $"{person} isn't an active user");
        }
        else if (action == IotRuleActions.NotifyTeam && IotText.List(request.NotifyUsers).Count + IotText.List(request.NotifyRoles).Count == 0
                 && events.Recipients.Users.Count + events.Recipients.Roles.Count + events.Recipients.Addresses.Count == 0)
        {
            errors.Add("Notify", "Say who is told, or set default recipients in Event Management › Notifications");
        }

        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > 150) errors.Add("Name", "Name is required (at most 150 characters)");
        if (request.Description?.Length > 2000) errors.Add("Description", "Description is at most 2000 characters");

        var code = IotText.Clean(request.Code);
        if (code is not null && !IotText.IsCode(code)) errors.Add("Code", "Code is at most 30 letters, digits, '-' or '_'");
        else if (code is not null && !code.Equals(rule.Code, StringComparison.OrdinalIgnoreCase) && await rules.CodeTakenAsync(code, caller.ClientId, rule.Id, cancellationToken))
            errors.Add("Code", $"Code {code} is already used");

        var status = IotText.Pick(request.Status, IotEventRuleStatus.All, rule.Status ?? IotEventRuleStatus.Active);
        if (status.Length == 0) errors.Add("Status", "Status is Active or Inactive");
        var kind = IotText.Pick(request.Kind, IotRuleKinds.All, rule.Kind);
        if (kind.Length == 0) errors.Add("Kind", "Kind is Threshold or Offline");
        var severity = IotText.Pick(request.Severity, NotificationSeverities.All, rule.Id is null && type is not null ? type.Severity : rule.Severity);
        if (severity.Length == 0) errors.Add("Severity", $"Severity is one of {string.Join(", ", NotificationSeverities.All)}");

        var deviceIds = IotText.List(request.DeviceIds);
        var deviceTypes = IotText.List(request.DeviceTypes);
        var connectionIds = IotText.List(request.ConnectionIds);
        if (deviceIds.Count + deviceTypes.Count + connectionIds.Count > 500) errors.Add("Scope", "At most 500 devices, types and connections");

        string? op = null, metric = null, text = null;
        if (kind == IotRuleKinds.Threshold)
        {
            metric = IotText.Clean(request.MetricKey);
            if (!IotText.IsMetricKey(metric)) errors.Add("MetricKey", "Choose the metric to watch (its key)");
            op = IotText.Pick(request.Operator, IotRuleOperators.All, "");
            text = IotText.Clean(request.TextValue);
            if (op.Length == 0) errors.Add("Operator", $"Operator is one of {string.Join(", ", IotRuleOperators.All)}");
            else if (text is not null && op is not (IotRuleOperators.Equals or IotRuleOperators.NotEquals)) errors.Add("TextValue", "Text compares only with Equals or NotEquals");
            else if (text is null && request.Value is not { } low) errors.Add("Value", "Give the threshold");
            else if (text is null && IotRuleOperators.Ranged.Contains(op) && (request.Value2 is not { } high || high < request.Value)) errors.Add("Value2", "Give the high end (not below the low end)");
            if (text?.Length > 200) errors.Add("TextValue", "At most 200 characters");
            if (request.ConsecutiveReadings is < 1 or > 1000) errors.Add("ConsecutiveReadings", "1 to 1000 readings in a row");
        }

        var users = IotText.List(request.NotifyUsers);
        var roles = IotText.List(request.NotifyRoles);
        if (users.Count + roles.Count > 100) errors.Add("Notify", "At most 100 users and roles");

        if (errors.Count > 0)
        {
            return errors;
        }

        rule.Code = code ?? rule.Code!;   // null for a new rule until it is numbered
        rule.Name = request.Name!.Trim();
        rule.Description = IotText.Clean(request.Description);
        rule.Status = status;
        rule.Kind = kind;
        rule.Severity = severity;
        rule.DeviceIds = deviceIds;
        rule.DeviceTypes = deviceTypes;
        rule.ConnectionIds = connectionIds;
        rule.MetricKey = metric;
        rule.Operator = op;
        rule.Value = kind == IotRuleKinds.Threshold && text is null ? request.Value : null;
        rule.Value2 = kind == IotRuleKinds.Threshold && text is null && op is not null && IotRuleOperators.Ranged.Contains(op) ? request.Value2 : null;
        rule.TextValue = text;
        rule.ConsecutiveReadings = kind == IotRuleKinds.Threshold ? request.ConsecutiveReadings ?? 1 : 1;
        rule.AutoResolve = request.AutoResolve ?? rule.AutoResolve;
        rule.NotifyUsers = users;
        rule.NotifyRoles = roles;
        rule.EventType = type?.Name ?? (kind == IotRuleKinds.Offline ? IotEventType.DeviceOffline : null);
        rule.Action = action;
        rule.AssignTo = assignTo;
        rule.CorrelateBy = correlateBy;
        rule.CorrelateMinutes = correlateBy is null ? null : correlateMinutes;
        return errors;
    }
}
