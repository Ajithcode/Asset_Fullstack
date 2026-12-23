using System.Text.RegularExpressions;
using A360.Domain.Entities;
using A360.Domain.Notifications;
using A360.Repository.Activity;
using A360.Security;

namespace A360.SharedPlatform.Api.SlaEngine.SlaDefinition;

/// <summary>
/// An SLA as the SLA Definition screen fills it (Name, BusinessService, PriorityLevel, ResponseTarget, ResolutionTarget,
/// ApplicableTo, Status, Description) or in full (module, record type, conditions, any targets, alerts, calendar).
/// </summary>
/// <param name="Priority">Precedence when several SLAs match a record (higher wins), not the record priority: that is <paramref name="PriorityLevel"/>.</param>
/// <param name="CalendarCode">Working calendar the targets count in (Calendar Engine); none or empty: every hour (24×7).</param>
/// <param name="SourceModule">The module whose records it covers; none: those record types from any module.</param>
/// <param name="RecordType">The kind of record; none: the first of <paramref name="ApplicableTo"/>.</param>
/// <param name="PriorityLevel">The record priority it is for (Critical, High, Medium, Normal, Low): it covers records whose data says that priority.</param>
public sealed record SaveSlaDefinitionRequest(
    string? Code, string? Name, string? Description, string? Status, string? SourceModule, string? RecordType, int? Priority,
    List<SlaCondition>? Conditions, List<SlaTargetDefinition>? Targets, SlaAlertSettings? Alerts, string? CalendarCode,
    string? BusinessService = null, string? PriorityLevel = null, List<string>? ApplicableTo = null, SlaTargetInput? ResponseTarget = null,
    SlaTargetInput? ResolutionTarget = null);

/// <summary>A target as entered: a number and its unit (min, hrs, days).</summary>
public sealed record SlaTargetInput(int? Value, string? Unit);

/// <summary>The Applicability tab: the kinds of record each SLA applies to.</summary>
public sealed record SaveSlaApplicabilityRequest(List<SlaApplicability>? Items);

public sealed record SlaApplicability(string? Id, List<string>? ApplicableTo);

/// <param name="Action">Activate, Expire, Deactivate, Draft (back to draft) or Delete.</param>
public sealed record SlaDefinitionBulkRequest(List<string>? Ids, string? Action);

public sealed record SlaBulkOutcome(string Id, string? Code, string? Name, string? Reason);

public sealed record SlaDefinitionCards(int Total, int Active, int Draft, int Inactive, int Expired);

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
        group.MapGet("/summary", SummaryAsync).WithName("GetSlaDefinitionSummary");
        group.MapPost("/bulk", BulkAsync).WithName("BulkActOnSlaDefinitions");
        group.MapPut("/applicability", SaveApplicabilityAsync).WithName("SaveSlaApplicability");
        group.MapGet("/options", (SlaEngineSettings settings) => Results.Ok(new
        {
            Statuses = SlaPolicyStatus.All,
            settings.BusinessServices,
            Priorities = SlaPriorityLevels.All,
            ApplicableTo = settings.RecordTypes,
            Units = SlaTimeUnits.All,
            BulkActions = BulkActions,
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

    private static readonly string[] BulkActions = ["Activate", "Expire", "Deactivate", "Draft", "Delete"];

    /// <summary>The SLA policies list: filter by business service (Service), priority, status, module, record type; search name, code or service.</summary>
    internal static Task<IResult> SearchAsync(
        string? sourceModule, string? recordType, string? status, string? search, string? businessService, string? priority, HttpContext context,
        SlaPolicyRepository definitions, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(await definitions.SearchAsync(caller.ClientId, sourceModule, recordType, status, search, cancellationToken, businessService, priority)),
            A360Actions.View);

    /// <summary>The cards: Total SLA Policies, Active SLAs, In Draft, Inactive, Expired.</summary>
    internal static Task<IResult> SummaryAsync(
        HttpContext context, SlaPolicyRepository definitions, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var counts = await definitions.CountByStatusAsync(caller.ClientId, cancellationToken);
            int Of(string status) => counts.GetValueOrDefault(status);
            return Results.Ok(new SlaDefinitionCards(counts.Values.Sum(), Of(SlaPolicyStatus.Active), Of(SlaPolicyStatus.Draft), Of(SlaPolicyStatus.Inactive),
                Of(SlaPolicyStatus.Expired)));
        }, A360Actions.View);

    /// <summary>
    /// The selected rows: Activate, Expire (retire; running clocks finish), Deactivate, Draft (back to draft) or Delete (needs the delete
    /// permission; an SLA still timing open records is skipped). Each SLA that can't be changed is listed with the reason.
    /// </summary>
    internal static Task<IResult> BulkAsync(
        SlaDefinitionBulkRequest request, HttpContext context, SlaPolicyRepository definitions, SlaTrackerRepository trackers, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var action = BulkActions.FirstOrDefault(a => a.Equals(request.Action?.Trim(), StringComparison.OrdinalIgnoreCase));
            var ids = (request.Ids ?? []).Where(id => !string.IsNullOrWhiteSpace(id)).Select(id => id.Trim()).Distinct().ToList();
            if (action is null || ids.Count is 0 or > 200)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    [action is null ? "Action" : "Ids"] = [action is null ? $"Action is one of {string.Join(", ", BulkActions)}" : "Select 1 to 200 SLAs"]
                });
            }

            if (!caller.Allows(action == "Delete" ? A360Actions.Delete : A360Actions.Edit))
            {
                return PlatformAccess.Forbidden($"You may not {(action == "Draft" ? "change" : action.ToLowerInvariant())} SLAs.");
            }

            var found = (await definitions.GetManyVisibleAsync(ids, caller.ClientId, cancellationToken)).ToDictionary(d => d.Id);
            var done = new List<SlaBulkOutcome>();
            var skipped = new List<SlaBulkOutcome>();
            var now = DateTime.UtcNow;
            foreach (var id in ids)
            {
                if (!found.TryGetValue(id, out var definition) || (definition.ClientId != caller.ClientId && !caller.Actor.FullAccess))
                {
                    skipped.Add(new SlaBulkOutcome(id, null, null, "Not found"));
                    continue;
                }

                var target = action switch { "Activate" => SlaPolicyStatus.Active, "Expire" => SlaPolicyStatus.Expired, "Deactivate" => SlaPolicyStatus.Inactive,
                    "Draft" => SlaPolicyStatus.Draft, _ => null };
                string? reason = null;
                if (target is not null && definition.Status == target) reason = $"Already {target}";
                else if (target == SlaPolicyStatus.Active && definition.Targets.Count == 0) reason = "It has no targets";
                else if (target is null && await trackers.CountOpenForDefinitionAsync(definition.Id, cancellationToken) is var open and > 0)
                    reason = $"Still times {open} open record(s); expire it instead";

                if (reason is not null)
                {
                    skipped.Add(new SlaBulkOutcome(id, definition.Code, definition.Name, reason));
                    continue;
                }

                if (target is null) definition.IsDeleted = true;
                else definition.Status = target;
                definition.UpdatedAt = now;
                definition.UpdatedBy = caller.Actor.Name;
                await definitions.UpdateAsync(definition.Id, definition, cancellationToken);
                await eventLogger.LogAsync(Entity, definition.Id, $"{definition.Code} {definition.Name}",
                    target is null ? EventAction.Deleted : action == "Draft" ? "Moved to draft" : $"{action}d", cancellationToken);  // Activated, Expired, Deactivated
                done.Add(new SlaBulkOutcome(id, definition.Code, definition.Name, null));
            }

            return Results.Ok(new { Action = action, Done = done, Skipped = skipped });
        });

    /// <summary>Sets which kinds of record several SLAs apply to, all or none of them; nothing else of an SLA changes.</summary>
    internal static Task<IResult> SaveApplicabilityAsync(
        SaveSlaApplicabilityRequest request, HttpContext context, SlaPolicyRepository definitions, SlaEngineSettings settings, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var items = (request.Items ?? []).Where(i => !string.IsNullOrWhiteSpace(i.Id)).DistinctBy(i => i.Id).ToList();
            var found = (await definitions.GetManyVisibleAsync(items.Select(i => i.Id!), caller.ClientId, cancellationToken))
                .Where(d => d.ClientId == caller.ClientId || caller.Actor.FullAccess).ToDictionary(d => d.Id);
            var errors = new List<string>();
            var changes = new List<(SlaPolicy Definition, List<string> Types)>();
            if (items.Count is 0 or > 500) errors.Add("Change 1 to 500 SLAs at a time");
            foreach (var item in items)
            {
                var types = SlaText.List(item.ApplicableTo).Select(a => settings.RecordTypes.FirstOrDefault(r => r.Equals(a, StringComparison.OrdinalIgnoreCase)) ?? a).ToList();
                if (!found.TryGetValue(item.Id!, out var definition)) errors.Add("One of the SLAs was deleted or can't be changed; reload the page");
                else if (types.Count == 0) errors.Add($"{definition.Name}: pick at least one record type");
                else if (types.Count > 20 || types.Any(t => t.Length > 100)) errors.Add($"{definition.Name}: at most 20 record types of at most 100 characters");
                else changes.Add((definition, types));
            }

            if (errors.Count > 0) return Results.ValidationProblem(new Dictionary<string, string[]> { ["Items"] = [.. errors] });

            var now = DateTime.UtcNow;
            foreach (var (definition, types) in changes)
            {
                definition.ApplicableTo = types;
                if (!types.Contains(definition.RecordType, StringComparer.OrdinalIgnoreCase)) definition.RecordType = types[0];
                definition.UpdatedAt = now;
                definition.UpdatedBy = caller.Actor.Name;
                await definitions.UpdateAsync(definition.Id, definition, cancellationToken);
                await eventLogger.LogAsync(Entity, definition.Id, $"{definition.Code} {definition.Name}", EventAction.Updated, cancellationToken);
            }

            return Results.Ok(new { Saved = changes.Count });
        }, A360Actions.Edit);

    internal static Task<IResult> GetAsync(
        string id, HttpContext context, SlaPolicyRepository definitions, SlaTrackerRepository trackers, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            await definitions.GetVisibleAsync(id, caller.ClientId, cancellationToken) is { } definition
                ? Results.Ok(new { Definition = definition, OpenTrackers = await trackers.CountOpenForDefinitionAsync(definition.Id, cancellationToken) })
                : Results.NotFound(), A360Actions.View);

    /// <summary>Which SLA a record would fall under, and when its targets would be at risk and due (nothing is saved).</summary>
    internal static Task<IResult> MatchAsync(
        SlaMatchRequest request, HttpContext context, SlaTrackerService service, SlaTimeSource times, SlaSetupRepository setups, ICurrentUserAccessor currentUser,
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
            var setup = await setups.InForceAsync(caller.ClientId, cancellationToken);
            var atRisk = setup?.TargetFor(SlaTrackerService.PriorityOf(definition, data))?.AtRiskPercent ?? settings.DefaultAtRiskPercent;
            var (time, warning) = await times.ForAsync(SlaTimeSource.CalendarOf(definition, setup), caller.ClientId, cancellationToken);
            var targets = definition.Targets.Select(t => SlaClock.NewTimer(t, start, atRisk, time))
                .Select(t => new SlaMatchTarget(t.Key, t.Name, t.TargetMinutes, t.AtRiskPercent, t.AtRiskAt, t.DueAt)).ToList();
            return Results.Ok(new { Matched = true, Definition = definition, time.CalendarCode, Warning = warning, Targets = targets });
        }, A360Actions.View);

    internal static Task<IResult> CreateAsync(
        SaveSlaDefinitionRequest request, HttpContext context, SlaPolicyRepository definitions, WorkCalendarRepository calendars, SlaNumbers numbers,
        SlaEngineSettings settings, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var now = DateTime.UtcNow;
            var definition = new SlaPolicy
            {
                Status = SlaPolicyStatus.Active, ClientId = caller.ClientId, TenantId = caller.TenantId, CreatedAt = now, CreatedBy = caller.Actor.Name,
                UpdatedAt = now, UpdatedBy = caller.Actor.Name
            };
            if (await ApplyAsync(definition, request, definitions, calendars, settings, caller, cancellationToken) is { Count: > 0 } errors)
            {
                return Results.ValidationProblem(errors);
            }

            definition.Code ??= await numbers.DefinitionAsync(caller.ClientId, cancellationToken);
            definition = await definitions.CreateAsync(definition, cancellationToken);
            await eventLogger.LogAsync(Entity, definition.Id, $"{definition.Code} {definition.Name}", EventAction.Created, cancellationToken);
            return Results.Created($"/api/sla-engine/definitions/{definition.Id}", definition);
        }, A360Actions.Create);

    internal static Task<IResult> UpdateAsync(
        string id, SaveSlaDefinitionRequest request, HttpContext context, SlaPolicyRepository definitions, WorkCalendarRepository calendars,
        SlaEngineSettings settings, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await definitions.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } definition
                || (definition.ClientId != caller.ClientId && !caller.Actor.FullAccess))
            {
                return Results.NotFound();
            }

            if (await ApplyAsync(definition, request, definitions, calendars, settings, caller, cancellationToken) is { Count: > 0 } errors)
            {
                return Results.ValidationProblem(errors);
            }

            definition.UpdatedAt = DateTime.UtcNow;
            definition.UpdatedBy = caller.Actor.Name;
            await definitions.UpdateAsync(definition.Id, definition, cancellationToken);
            await eventLogger.LogAsync(Entity, definition.Id, $"{definition.Code} {definition.Name}", EventAction.Updated, cancellationToken);
            return Results.Ok(definition);
        }, A360Actions.Edit);

    internal static Task<IResult> DeleteAsync(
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

    internal static async Task<Dictionary<string, string[]>> ApplyAsync(
        SlaPolicy definition, SaveSlaDefinitionRequest request, SlaPolicyRepository definitions, WorkCalendarRepository calendars, SlaEngineSettings settings,
        PlatformCaller caller, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        void Add(string field, string message) => errors[field] = errors.TryGetValue(field, out var list) ? [.. list, message] : [message];

        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > 150) Add("Name", "Name is required (at most 150 characters)");
        if (request.SourceModule?.Trim().Length > 100) Add("SourceModule", "Module is at most 100 characters");
        if (request.RecordType?.Trim().Length > 100) Add("RecordType", "Record type is at most 100 characters");

        // The screen's fields: business service, priority, applicable to and the two targets with their units.
        var screen = request.BusinessService is not null || request.PriorityLevel is not null || request.ResponseTarget is not null
                     || request.ResolutionTarget is not null || request.ApplicableTo is { Count: > 0 };
        string? businessService = null;
        if (SlaText.Clean(request.BusinessService) is { } wantedService)
        {
            businessService = settings.BusinessServices.FirstOrDefault(b => b.Equals(wantedService, StringComparison.OrdinalIgnoreCase));
            if (businessService is null) Add("BusinessService", $"Business Service is one of {string.Join(", ", settings.BusinessServices)}");
        }
        else if (screen) Add("BusinessService", "Business Service is required");

        string? priorityLevel = null;
        if (SlaText.Clean(request.PriorityLevel) is { } wantedPriority)
        {
            priorityLevel = SlaPriorityLevels.All.FirstOrDefault(p => p.Equals(wantedPriority, StringComparison.OrdinalIgnoreCase));
            if (priorityLevel is null) Add("PriorityLevel", $"Priority is one of {string.Join(", ", SlaPriorityLevels.All)}");
        }
        else if (screen) Add("PriorityLevel", "Priority is required");

        var applicable = SlaText.List(request.ApplicableTo)
            .Select(a => settings.RecordTypes.FirstOrDefault(r => r.Equals(a, StringComparison.OrdinalIgnoreCase)) ?? a).ToList();
        if (applicable.Count > 20 || applicable.Any(a => a.Length > 100)) Add("ApplicableTo", "At most 20 record types of at most 100 characters");
        var recordType = SlaText.Clean(request.RecordType) ?? applicable.FirstOrDefault();
        if (recordType is null) Add(screen ? "ApplicableTo" : "RecordType", screen ? "Pick what the SLA applies to" : "Record type is required");
        else if (!applicable.Contains(recordType, StringComparer.OrdinalIgnoreCase)) applicable.Insert(0, recordType);

        SlaTargetDefinition? ScreenTarget(SlaTargetInput? input, string key, string name)
        {
            if (input is null) return null;
            var unit = SlaTimeUnits.Of(input.Unit);
            if (input.Value is not { } value || value < 1 || unit is null)
            {
                Add(name + "Target", $"{name} Target is a number above 0 with a unit ({string.Join(", ", SlaTimeUnits.All)})");
                return null;
            }

            var minutes = SlaTimeUnits.ToMinutes(value, unit);
            if (minutes > 525600) Add(name + "Target", $"{name} Target is at most 365 days");
            var before = definition.Targets?.FirstOrDefault(t => t.Key == key);
            return new SlaTargetDefinition { Key = key, Name = name, TargetMinutes = minutes, Value = value, Unit = unit, AtRiskPercent = before?.AtRiskPercent };
        }

        var response = ScreenTarget(request.ResponseTarget, SlaTargetKeys.Response, "Response");
        var resolution = ScreenTarget(request.ResolutionTarget, SlaTargetKeys.Resolution, "Resolution");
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
        if (status is null) Add("Status", $"Status is one of {string.Join(", ", SlaPolicyStatus.All)}");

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

        var targets = request.Targets ?? (screen ? [.. definition.Targets ?? []] : []);
        foreach (var given in new[] { response, resolution }.OfType<SlaTargetDefinition>())
        {
            targets = [.. targets.Where(t => !string.Equals(t.Key?.Trim(), given.Key, StringComparison.OrdinalIgnoreCase)), given];
        }

        if (screen && request.ResponseTarget is null && !targets.Any(t => string.Equals(t.Key?.Trim(), SlaTargetKeys.Response, StringComparison.OrdinalIgnoreCase)))
            Add("ResponseTarget", "Response Target is required");
        if (screen && request.ResolutionTarget is null && !targets.Any(t => string.Equals(t.Key?.Trim(), SlaTargetKeys.Resolution, StringComparison.OrdinalIgnoreCase)))
            Add("ResolutionTarget", "Resolution Target is required");
        targets = [.. targets.OrderBy(t => string.Equals(t.Key?.Trim(), SlaTargetKeys.Response, StringComparison.OrdinalIgnoreCase) ? 0
            : string.Equals(t.Key?.Trim(), SlaTargetKeys.Resolution, StringComparison.OrdinalIgnoreCase) ? 1 : 2)];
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
            target.Unit = SlaTimeUnits.Of(target.Unit);
            if (target.Unit is null || target.Value is not { } entered || SlaTimeUnits.ToMinutes(entered, target.Unit) != target.TargetMinutes)
            {
                target.Value = null;  // not entered in a unit (or it doesn't match the minutes): shown from the minutes
                target.Unit = null;
            }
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
        definition.SourceModule = SlaText.Clean(request.SourceModule)!;  // none: any module
        definition.RecordType = recordType!;
        definition.ApplicableTo = applicable;
        definition.BusinessService = businessService;
        definition.PriorityLevel = priorityLevel;
        definition.Priority = request.Priority ?? definition.Priority;
        definition.Conditions = conditions;
        definition.Targets = targets;
        definition.Alerts = alerts;
        definition.CalendarCode = calendarCode;
        return errors;
    }
}
