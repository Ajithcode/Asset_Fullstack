using System.Text.RegularExpressions;
using A360.Domain.Entities;
using A360.Domain.Notifications;
using A360.Repository.Activity;
using A360.Security;

namespace A360.SharedPlatform.Api.SlaEngine.SlaDefinition;

/// <param name="CalendarCode">Working calendar the targets count in (Calendar Engine); none or empty: every hour (24×7).</param>
public sealed record SaveSlaDefinitionRequest(
    string? Code, string? Name, string? Description, string? Status, string? SourceModule, string? RecordType, int? Priority,
    List<SlaCondition>? Conditions, List<SlaTargetDefinition>? Targets, SlaAlertSettings? Alerts, string? CalendarCode);

public sealed record SlaMatchRequest(string? SourceModule, string? RecordType, Dictionary<string, string>? Data, DateTime? StartedAt);

public sealed record SlaMatchTarget(string Key, string Name, int TargetMinutes, int AtRiskPercent, DateTime AtRiskAt, DateTime DueAt);

/// <summary>
/// SLA Definition: which records of which module an SLA covers, the targets they must meet and who hears about breaches.
/// Needs the Shared Platform Services permissions. A running clock keeps the SLA as it was when it started, so changing
/// an SLA affects new records only. An SLA with a working calendar counts its target minutes in working hours only.
/// </summary>
public static class SlaDefinitionEndpoints
{
    private const string Entity = "SlaDefinition";

    public static void MapSlaDefinitionEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/sla-engine/definitions").WithTags("SLA Engine · SLA Definition");
        group.MapGet("", SearchAsync).WithName("GetSlaDefinitions");
        group.MapGet("/options", (SlaEngineSettings settings) => Results.Ok(new
        {
            Statuses = SlaPolicyStatus.All,
            Operators = SlaConditionOperators.All,
            Severities = NotificationSeverities.All,
            settings.DefaultAtRiskPercent,
            SuggestedTargets = new[] { new { Key = "response", Name = "Response" }, new { Key = "resolution", Name = "Resolution" } }
        })).WithName("GetSlaDefinitionOptions");
        group.MapPost("/match", MatchAsync).WithName("MatchSlaDefinition");
        group.MapGet("/{id}", GetAsync).WithName("GetSlaDefinition");
        group.MapPost("", CreateAsync).WithName("CreateSlaDefinition");
        group.MapPut("/{id}", UpdateAsync).WithName("UpdateSlaDefinition");
        group.MapDelete("/{id}", DeleteAsync).WithName("DeleteSlaDefinition");
    }

    private static Task<IResult> SearchAsync(
        string? sourceModule, string? recordType, string? status, string? search, HttpContext context, SlaPolicyRepository definitions,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(await definitions.SearchAsync(caller.ClientId, sourceModule, recordType, status, search, cancellationToken)), A360Actions.View);

    private static Task<IResult> GetAsync(
        string id, HttpContext context, SlaPolicyRepository definitions, SlaTrackerRepository trackers, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            await definitions.GetVisibleAsync(id, caller.ClientId, cancellationToken) is { } definition
                ? Results.Ok(new { Definition = definition, OpenTrackers = await trackers.CountOpenForDefinitionAsync(definition.Id, cancellationToken) })
                : Results.NotFound(), A360Actions.View);

    /// <summary>Which SLA a record would fall under, and when its targets would be at risk and due (nothing is saved).</summary>
    private static Task<IResult> MatchAsync(
        SlaMatchRequest request, HttpContext context, SlaTrackerService service, SlaTimeSource times, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, SlaEngineSettings settings, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (string.IsNullOrWhiteSpace(request.SourceModule) || string.IsNullOrWhiteSpace(request.RecordType))
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["SourceModule"] = ["SourceModule and RecordType are required"] });
            }

            var data = new Dictionary<string, string>(request.Data ?? [], StringComparer.OrdinalIgnoreCase);
            var definition = await service.FindDefinitionAsync(caller.ClientId, request.SourceModule.Trim(), request.RecordType.Trim(), data, null, cancellationToken);
            if (definition is null)
            {
                return Results.Ok(new { Matched = false, Definition = (SlaPolicy?)null, Targets = Array.Empty<SlaMatchTarget>() });
            }

            var start = request.StartedAt?.ToUniversalTime() ?? DateTime.UtcNow;
            var (time, warning) = await times.ForAsync(definition.CalendarCode, caller.ClientId, cancellationToken);
            var targets = definition.Targets.Select(t => SlaClock.NewTimer(t, start, settings.DefaultAtRiskPercent, time))
                .Select(t => new SlaMatchTarget(t.Key, t.Name, t.TargetMinutes, t.AtRiskPercent, t.AtRiskAt, t.DueAt)).ToList();
            return Results.Ok(new { Matched = true, Definition = definition, time.CalendarCode, Warning = warning, Targets = targets });
        }, A360Actions.View);

    private static Task<IResult> CreateAsync(
        SaveSlaDefinitionRequest request, HttpContext context, SlaPolicyRepository definitions, WorkCalendarRepository calendars, SlaNumbers numbers,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var now = DateTime.UtcNow;
            var definition = new SlaPolicy
            {
                Status = SlaPolicyStatus.Active, ClientId = caller.ClientId, TenantId = caller.TenantId, CreatedAt = now, CreatedBy = caller.Actor.Name,
                UpdatedAt = now, UpdatedBy = caller.Actor.Name
            };
            if (await ApplyAsync(definition, request, definitions, calendars, caller, cancellationToken) is { Count: > 0 } errors)
            {
                return Results.ValidationProblem(errors);
            }

            definition.Code ??= await numbers.DefinitionAsync(caller.ClientId, cancellationToken);
            definition = await definitions.CreateAsync(definition, cancellationToken);
            await eventLogger.LogAsync(Entity, definition.Id, $"{definition.Code} {definition.Name}", EventAction.Created, cancellationToken);
            return Results.Created($"/api/sla-engine/definitions/{definition.Id}", definition);
        }, A360Actions.Create);

    private static Task<IResult> UpdateAsync(
        string id, SaveSlaDefinitionRequest request, HttpContext context, SlaPolicyRepository definitions, WorkCalendarRepository calendars,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await definitions.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } definition
                || (definition.ClientId != caller.ClientId && !caller.Actor.FullAccess))
            {
                return Results.NotFound();
            }

            if (await ApplyAsync(definition, request, definitions, calendars, caller, cancellationToken) is { Count: > 0 } errors)
            {
                return Results.ValidationProblem(errors);
            }

            definition.UpdatedAt = DateTime.UtcNow;
            definition.UpdatedBy = caller.Actor.Name;
            await definitions.UpdateAsync(definition.Id, definition, cancellationToken);
            await eventLogger.LogAsync(Entity, definition.Id, $"{definition.Code} {definition.Name}", EventAction.Updated, cancellationToken);
            return Results.Ok(definition);
        }, A360Actions.Edit);

    private static Task<IResult> DeleteAsync(
        string id, HttpContext context, SlaPolicyRepository definitions, SlaTrackerRepository trackers, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await definitions.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } definition
                || (definition.ClientId != caller.ClientId && !caller.Actor.FullAccess))
            {
                return Results.NotFound();
            }

            var open = await trackers.CountOpenForDefinitionAsync(definition.Id, cancellationToken);
            if (open > 0)
            {
                return Results.Conflict(new
                {
                    message = $"{definition.Code} still times {open} open record(s). Set it Inactive instead: new records won't use it and running clocks finish."
                });
            }

            definition.IsDeleted = true;
            definition.UpdatedAt = DateTime.UtcNow;
            definition.UpdatedBy = caller.Actor.Name;
            await definitions.UpdateAsync(definition.Id, definition, cancellationToken);
            await eventLogger.LogAsync(Entity, definition.Id, $"{definition.Code} {definition.Name}", EventAction.Deleted, cancellationToken);
            return Results.NoContent();
        }, A360Actions.Delete);

    private static async Task<Dictionary<string, string[]>> ApplyAsync(
        SlaPolicy definition, SaveSlaDefinitionRequest request, SlaPolicyRepository definitions, WorkCalendarRepository calendars, PlatformCaller caller,
        CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        void Add(string field, string message) => errors[field] = errors.TryGetValue(field, out var list) ? [.. list, message] : [message];

        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > 150) Add("Name", "Name is required (at most 150 characters)");
        if (string.IsNullOrWhiteSpace(request.SourceModule) || request.SourceModule.Trim().Length > 100) Add("SourceModule", "Module is required (at most 100 characters)");
        if (string.IsNullOrWhiteSpace(request.RecordType) || request.RecordType.Trim().Length > 100) Add("RecordType", "Record type is required (at most 100 characters)");
        if (request.Description?.Length > 2000) Add("Description", "Description is at most 2000 characters");
        if (request.Priority is < 0 or > 1000) Add("Priority", "Priority is 0 to 1000");

        var code = SlaText.Clean(request.Code);
        if (code is not null && (code.Length > 30 || !Regex.IsMatch(code, "^[A-Za-z0-9][A-Za-z0-9_-]*$")))
            Add("Code", "Code is at most 30 letters, digits, '-' or '_'");
        else if (code is not null && !code.Equals(definition.Code, StringComparison.OrdinalIgnoreCase)
                 && await definitions.CodeTakenAsync(code, caller.ClientId, definition.Id, cancellationToken))
            Add("Code", $"Code {code} is already used");

        var status = request.Status is null ? definition.Status ?? SlaPolicyStatus.Active
            : SlaPolicyStatus.All.FirstOrDefault(s => s.Equals(request.Status.Trim(), StringComparison.OrdinalIgnoreCase));
        if (status is null) Add("Status", "Status is Active or Inactive");

        var conditions = request.Conditions ?? [];
        if (conditions.Count > 20) Add("Conditions", "At most 20 conditions");
        foreach (var condition in conditions)
        {
            condition.Field = condition.Field?.Trim() ?? "";
            condition.Operator = SlaConditionOperators.All.FirstOrDefault(o => o.Equals(condition.Operator?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? "";
            condition.Value = SlaText.Clean(condition.Value);
            if (condition.Field.Length is 0 or > 100 || condition.Field.Contains('.') || condition.Field.StartsWith('$'))
                Add("Conditions", $"\"{condition.Field}\" isn't a data field name");
            if (condition.Operator.Length == 0)
                Add("Conditions", $"{condition.Field}: the operator is one of {string.Join(", ", SlaConditionOperators.All)}");
            else if (condition.Value is null && condition.Operator is not (SlaConditionOperators.Exists or SlaConditionOperators.NotExists))
                Add("Conditions", $"{condition.Field}: give a value to compare with");
        }

        var targets = request.Targets ?? [];
        if (targets.Count is 0 or > 10) Add("Targets", "An SLA has 1 to 10 targets");
        foreach (var target in targets)
        {
            target.Key = target.Key?.Trim().ToLowerInvariant() ?? "";
            target.Name = target.Name?.Trim() ?? "";
            var label = target.Name.Length > 0 ? target.Name : target.Key;
            if (!Regex.IsMatch(target.Key, "^[a-z0-9][a-z0-9_-]{0,29}$")) Add("Targets", $"{label}: the key is at most 30 lower-case letters, digits, '-' or '_'");
            if (target.Name.Length is 0 or > 100) Add("Targets", $"{label}: a name is required (at most 100 characters)");
            if (target.TargetMinutes is < 1 or > 525600) Add("Targets", $"{label}: the target is 1 minute to 365 days");
            if (target.AtRiskPercent is < 1 or > 99) Add("Targets", $"{label}: at risk after 1 to 99 percent of the time");
        }

        foreach (var duplicate in targets.GroupBy(t => t.Key).Where(g => g.Key.Length > 0 && g.Count() > 1))
        {
            Add("Targets", $"Target key \"{duplicate.Key}\" is used more than once");
        }

        string? calendarCode = null;
        if (SlaText.Clean(request.CalendarCode) is { } wantedCalendar)
        {
            var calendar = await calendars.GetByCodeAsync(wantedCalendar, caller.ClientId, cancellationToken);
            if (calendar is null) Add("CalendarCode", $"There is no working calendar {wantedCalendar}");
            else if (calendar.Status != WorkCalendarStatus.Active && !calendar.Code.Equals(definition.CalendarCode, StringComparison.OrdinalIgnoreCase))
                Add("CalendarCode", $"Working calendar {calendar.Code} is inactive");
            else calendarCode = calendar.Code;
        }

        var alerts = request.Alerts ?? definition.Alerts ?? new SlaAlertSettings();
        alerts.Users = SlaText.List(alerts.Users);
        alerts.Roles = SlaText.List(alerts.Roles);
        if (alerts.Users.Count + alerts.Roles.Count > 100) Add("Alerts", "At most 100 users and roles");
        var severity = NotificationSeverities.All.FirstOrDefault(s => s.Equals(alerts.BreachSeverity?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (severity is null) Add("Alerts", $"Breach severity is one of {string.Join(", ", NotificationSeverities.All)}");

        if (errors.Count > 0)
        {
            return errors;
        }

        alerts.BreachSeverity = severity!;
        definition.Code = code ?? definition.Code!;  // null for a new SLA until it is numbered
        definition.Name = request.Name!.Trim();
        definition.Description = SlaText.Clean(request.Description);
        definition.Status = status;
        definition.SourceModule = request.SourceModule!.Trim();
        definition.RecordType = request.RecordType!.Trim();
        definition.Priority = request.Priority ?? definition.Priority;
        definition.Conditions = conditions;
        definition.Targets = targets;
        definition.Alerts = alerts;
        definition.CalendarCode = calendarCode;
        return errors;
    }
}
