using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Repository.Repositories;
using A360.Security;
using A360.SharedPlatform.Domain.NotificationEngine.Templates;
using MongoDB.Driver;

namespace A360.SharedPlatform.Api.WorkflowEngine.SlaEscalation;

/// <summary>The Create SLA Rule form. Fields marked * on the screen are required.</summary>
/// <param name="Name">* Policy Name, e.g. "Critical Breakdown SLA".</param>
/// <param name="Module">* Applicable Module.</param>
/// <param name="Workflow">* The workflow's id, code or name (within the module).</param>
/// <param name="SlaHours">* SLA Target (hours).</param>
/// <param name="EscalationTemplate">Escalation Template: id, code or name; none = no escalations.</param>
/// <param name="CalendarCode">Working calendar for business hours; none = every hour.</param>
/// <param name="Status">Active (default) or Inactive.</param>
/// <param name="WarnAtPercent">Tasks turn At Risk at this share of the target (1 to 100). This and all below: none = unchanged.</param>
/// <param name="Channels">InApp, Email, Sms.</param>
/// <param name="Recipients">Told besides the assignees when a task is overdue: roles, or "Line Manager".</param>
/// <param name="Levels">The rule's own ladder, used instead of the template; empty = use the template.</param>
public sealed record SaveWorkflowSlaRuleRequest(
    string? Name, string? Module, string? Workflow, double? SlaHours, string? EscalationTemplate, string? CalendarCode, string? Description,
    string? Status = null, int? WarnAtPercent = null, bool? AutoEscalation = null, bool? NotifyOnBreach = null, List<string>? Channels = null,
    List<string>? Recipients = null, List<WorkflowSlaRuleLevel>? Levels = null, string? Icon = null);

/// <summary>A rule with its template's ladder (the Escalation tab).</summary>
public sealed record WorkflowSlaRuleResponse(WorkflowSlaRule Rule, WorkflowEscalationTemplate? EscalationTemplate);

/// <summary>
/// SLA &amp; Escalation › SLA rules (SLA Library): the SLA target and escalation template for every task of a workflow
/// whose step doesn't set its own SLA in Workflow Builder. Rules apply to tasks created after they are saved.
/// </summary>
public static class WorkflowSlaRuleEndpoints
{
    private const string EntityName = "WorkflowSlaRule";

    public static RouteGroupBuilder MapWorkflowSlaRuleEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/workflow-engine/sla-rules").WithTags("Workflow Engine · SLA & Escalation");
        group.MapGet("/options", OptionsAsync).WithName("GetWorkflowSlaRuleOptions");
        group.MapGet("", SearchAsync).WithName("GetWorkflowSlaRules");
        group.MapGet("/{id}", GetAsync).WithName("GetWorkflowSlaRule");
        group.MapPost("", CreateAsync).WithName("CreateWorkflowSlaRule");
        group.MapPut("/{id}", UpdateAsync).WithName("UpdateWorkflowSlaRule");
        group.MapDelete("/{id}", DeleteAsync).WithName("DeleteWorkflowSlaRule");
        return group;
    }

    private static Task<IResult> OptionsAsync(
        HttpContext context, WorkflowDefinitionRepository definitions, WorkflowEscalationTemplateRepository templates, WorkCalendarRepository calendars,
        WorkflowEngineSettings settings, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller => Results.Ok(new
        {
            Modules = settings.TaskModules,
            Workflows = (await definitions.SearchAsync(caller.ClientId, null, null, null, cancellationToken))
                .Where(d => d.Status != WorkflowDefinitionStatus.Archived)
                .Select(d => new { d.Id, d.Code, d.Name, d.Module, WorkflowType = WorkflowTypes.Of(d.WorkflowType), d.Status }),
            EscalationTemplates = (await templates.SearchAsync(caller.ClientId, WorkflowSlaRuleStatus.Active, null, cancellationToken))
                .Select(t => new { t.Id, t.Code, t.Name, Levels = t.Levels.Count }),
            Calendars = (await calendars.SearchAsync(caller.ClientId, WorkCalendarStatus.Active, null, cancellationToken))
                .Select(c => new { c.Code, c.Name, c.IsDefault }),
            Statuses = WorkflowSlaRuleStatus.All
        }));

    private static Task<IResult> SearchAsync(
        string? module, string? status, string? workflow, string? search, HttpContext context, WorkflowSlaRuleRepository rules,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(await rules.SearchAsync(caller.ClientId, module, status, workflow, search, cancellationToken)));

    private static Task<IResult> GetAsync(
        string id, HttpContext context, WorkflowSlaRuleRepository rules, WorkflowEscalationTemplateRepository templates,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await rules.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } rule)
            {
                return Results.NotFound();
            }

            var template = rule.EscalationTemplateCode is null ? null : await templates.GetByCodeAsync(rule.EscalationTemplateCode, caller.ClientId, cancellationToken);
            return Results.Ok(new WorkflowSlaRuleResponse(rule, template));
        });

    private static Task<IResult> CreateAsync(
        SaveWorkflowSlaRuleRequest request, HttpContext context, WorkflowSlaRuleRepository rules, WorkflowDefinitionRepository definitions,
        WorkflowEscalationTemplateRepository templates, WorkflowSlaCalendar calendars, WorkflowNumbers numbers, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var now = DateTime.UtcNow;
            var rule = new WorkflowSlaRule
            {
                ClientId = caller.ClientId, TenantId = caller.TenantId, CreatedAt = now, CreatedBy = caller.Actor.Name, UpdatedAt = now,
                UpdatedBy = caller.Actor.Name
            };
            if (await ApplyAsync(rule, request, rules, definitions, templates, calendars, caller, cancellationToken) is { Count: > 0 } errors)
            {
                return Results.ValidationProblem(errors);
            }

            if (await ActiveConflictAsync(rule, rules, cancellationToken) is { } conflict)
            {
                return conflict;
            }

            rule.Code = await numbers.SlaRuleAsync(caller.ClientId, cancellationToken);
            try
            {
                rule = await rules.CreateAsync(rule, cancellationToken);
            }
            catch (MongoWriteException exception) when (exception.WriteError?.Category == ServerErrorCategory.DuplicateKey)
            {
                return Results.Conflict(new { message = $"Workflow {rule.WorkflowName} got an active SLA rule at the same moment; reload and try again." });
            }

            await eventLogger.LogAsync(EntityName, rule.Id, $"{rule.Code} {rule.Name}", EventAction.Created, cancellationToken);
            return Results.Created($"/api/workflow-engine/sla-rules/{rule.Id}", rule);
        }, A360Actions.Create);

    private static Task<IResult> UpdateAsync(
        string id, SaveWorkflowSlaRuleRequest request, HttpContext context, WorkflowSlaRuleRepository rules, WorkflowDefinitionRepository definitions,
        WorkflowEscalationTemplateRepository templates, WorkflowSlaCalendar calendars, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await OwnAsync(id, rules, caller, cancellationToken) is not { } rule)
            {
                return Results.NotFound();
            }

            if (await ApplyAsync(rule, request, rules, definitions, templates, calendars, caller, cancellationToken) is { Count: > 0 } errors)
            {
                return Results.ValidationProblem(errors);
            }

            if (await ActiveConflictAsync(rule, rules, cancellationToken) is { } conflict)
            {
                return conflict;
            }

            rule.UpdatedAt = DateTime.UtcNow;
            rule.UpdatedBy = caller.Actor.Name;
            try
            {
                await rules.UpdateAsync(rule.Id, rule, cancellationToken);
            }
            catch (MongoWriteException exception) when (exception.WriteError?.Category == ServerErrorCategory.DuplicateKey)
            {
                return Results.Conflict(new { message = $"Workflow {rule.WorkflowName} got an active SLA rule at the same moment; reload and try again." });
            }

            await eventLogger.LogAsync(EntityName, rule.Id, $"{rule.Code} {rule.Name}", EventAction.Updated, cancellationToken);
            return Results.Ok(rule);
        }, A360Actions.Edit);

    private static Task<IResult> DeleteAsync(
        string id, HttpContext context, WorkflowSlaRuleRepository rules, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await OwnAsync(id, rules, caller, cancellationToken) is not { } rule)
            {
                return Results.NotFound();
            }

            // Tasks already made keep the SLA they were given.
            rule.IsDeleted = true;
            rule.UpdatedAt = DateTime.UtcNow;
            rule.UpdatedBy = caller.Actor.Name;
            await rules.UpdateAsync(rule.Id, rule, cancellationToken);
            await eventLogger.LogAsync(EntityName, rule.Id, $"{rule.Code} {rule.Name}", EventAction.Deleted, cancellationToken);
            return Results.NoContent();
        }, A360Actions.Delete);

    /// <summary>A rule the caller may change: their client's own (a shared one, without client, only with full access).</summary>
    private static async Task<WorkflowSlaRule?> OwnAsync(string id, WorkflowSlaRuleRepository rules, PlatformCaller caller, CancellationToken cancellationToken) =>
        await rules.GetVisibleAsync(id, caller.ClientId, cancellationToken) is { } rule && (rule.ClientId == caller.ClientId || caller.Actor.FullAccess)
            ? rule
            : null;

    private static async Task<IResult?> ActiveConflictAsync(WorkflowSlaRule rule, WorkflowSlaRuleRepository rules, CancellationToken cancellationToken) =>
        rule.Status == WorkflowSlaRuleStatus.Active
        && await rules.OtherActiveAsync(rule.WorkflowCode, rule.ClientId, rule.Id, cancellationToken) is { } other
            ? Results.Conflict(new { message = $"{other.Name} ({other.Code}) is already the active SLA rule of {rule.WorkflowName}; set it Inactive first." })
            : null;

    private static async Task<Dictionary<string, string[]>> ApplyAsync(
        WorkflowSlaRule rule, SaveWorkflowSlaRuleRequest request, WorkflowSlaRuleRepository rules, WorkflowDefinitionRepository definitions,
        WorkflowEscalationTemplateRepository templates, WorkflowSlaCalendar calendars, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        var name = Clean(request.Name);
        var module = Clean(request.Module);
        if (name is null || name.Length > 150) errors["Name"] = ["Policy Name is required (at most 150 characters)"];
        else if (await rules.NameTakenAsync(name, caller.ClientId, rule.Id, cancellationToken)) errors["Name"] = [$"An SLA rule is already called {name}"];
        if (module is null || module.Length > 100) errors["Module"] = ["Applicable Module is required"];
        if (request.SlaHours is not { } hours || hours <= 0 || hours > 24 * 365) errors["SlaHours"] = ["SLA Target is more than 0 and at most 8760 hours"];
        if (request.Description?.Length > 2000) errors["Description"] = ["Description is at most 2000 characters"];
        var status = request.Status is null ? rule.Status ?? WorkflowSlaRuleStatus.Active
            : WorkflowSlaRuleStatus.All.FirstOrDefault(s => s.Equals(request.Status.Trim(), StringComparison.OrdinalIgnoreCase));
        if (status is null) errors["Status"] = ["Status is Active or Inactive"];

        WorkflowDefinition? workflow = null;
        if (Clean(request.Workflow) is not { } workflowKey)
        {
            errors["Workflow"] = ["Workflow is required"];
        }
        else if (module is not null)
        {
            workflow = (MongoObjectId.IsValid(workflowKey) ? await definitions.GetVisibleAsync(workflowKey, caller.ClientId, cancellationToken) : null)
                       ?? await definitions.GetByCodeAsync(workflowKey, caller.ClientId, cancellationToken)
                       ?? (await definitions.SearchAsync(caller.ClientId, module, null, null, cancellationToken))
                           .FirstOrDefault(d => d.Name.Equals(workflowKey, StringComparison.OrdinalIgnoreCase));
            if (workflow is null) errors["Workflow"] = [$"There is no workflow {workflowKey} in {module}"];
            else if (!string.IsNullOrWhiteSpace(workflow.Module) && !workflow.Module.Equals(module, StringComparison.OrdinalIgnoreCase))
                errors["Workflow"] = [$"Workflow {workflow.Name} is for {workflow.Module}, not {module}"];
        }

        WorkflowEscalationTemplate? template = null;
        if (Clean(request.EscalationTemplate) is { } templateKey)
        {
            template = await templates.FindAsync(templateKey, caller.ClientId, cancellationToken);
            if (template is null) errors["EscalationTemplate"] = [$"There is no escalation template {templateKey}"];
            else if (template.Status == WorkflowSlaRuleStatus.Inactive && !template.Code.Equals(rule.EscalationTemplateCode, StringComparison.OrdinalIgnoreCase))
                errors["EscalationTemplate"] = [$"Escalation template {template.Name} is inactive"];
        }

        var calendar = Clean(request.CalendarCode);
        if (calendar is not null && !calendar.Equals(rule.CalendarCode, StringComparison.OrdinalIgnoreCase)
            && await calendars.ProblemAsync(calendar, caller.ClientId, cancellationToken) is { } problem)
            errors["CalendarCode"] = [problem];

        if (request.WarnAtPercent is < 1 or > 100) errors["WarnAtPercent"] = ["Warn at 1 to 100 % of the target"];
        var channels = request.Channels?.Select(c => Channels.FirstOrDefault(x => x.Equals(c?.Trim(), StringComparison.OrdinalIgnoreCase))).Distinct().ToList();
        if (channels?.Contains(null) == true) errors["Channels"] = [$"Channels are {string.Join(", ", Channels)}"];
        var recipients = request.Recipients?.Select(r => r?.Trim() ?? "").Where(r => r.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (recipients is { Count: > 20 } || recipients?.Any(r => r.Length > 100) == true) errors["Recipients"] = ["At most 20 recipients of at most 100 characters"];
        if (request.Icon?.Length > 30) errors["Icon"] = ["Icon is at most 30 characters"];
        if (request.Levels is { } levels && LevelProblem(levels) is { } levelProblem) errors["Levels"] = [levelProblem];

        if (errors.Count > 0)
        {
            return errors;
        }

        rule.WarnAtPercent = request.WarnAtPercent ?? rule.WarnAtPercent;
        rule.AutoEscalation = request.AutoEscalation ?? rule.AutoEscalation;
        rule.NotifyOnBreach = request.NotifyOnBreach ?? rule.NotifyOnBreach;
        rule.Channels = channels?.OfType<string>().ToList() ?? rule.Channels;
        rule.Recipients = recipients ?? rule.Recipients;
        rule.Levels = request.Levels?.Select(l => new WorkflowSlaRuleLevel { Role = l.Role.Trim(), UpToHours = l.UpToHours }).ToList() ?? rule.Levels;
        rule.Icon = Clean(request.Icon) ?? rule.Icon;
        rule.Name = name!;
        rule.Module = module!;
        rule.Description = Clean(request.Description);
        rule.WorkflowId = workflow!.Id;
        rule.WorkflowCode = workflow.Code;
        rule.WorkflowName = workflow.Name;
        rule.SlaHours = request.SlaHours!.Value;
        rule.EscalationTemplateCode = template?.Code;
        rule.CalendarCode = calendar;
        rule.Status = status;
        return errors;
    }

    public static readonly string[] Channels = [NotificationChannelNames.InApp, NotificationChannelNames.Email, NotificationChannelNames.Sms];

    private static string? LevelProblem(List<WorkflowSlaRuleLevel> levels)
    {
        if (levels.Count > EscalationTemplateEndpoints.MaxLevels) return $"At most {EscalationTemplateEndpoints.MaxLevels} levels";
        if (levels.Any(l => string.IsNullOrWhiteSpace(l?.Role) || l.Role.Length > 100)) return "Every level needs a role (at most 100 characters)";
        var last = 0.0;
        for (var i = 0; i < levels.Count; i++)
        {
            if (levels[i].UpToHours is { } end)
            {
                if (!(end > last && end <= 24 * 365)) return $"Level {i + 1} must end after the level before it";
                last = end;
            }
            else if (i < levels.Count - 1) return $"Say when level {i + 1} ends; only the last one has no end";
        }

        return null;
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

/// <summary>The escalation template form: a name and its levels (L1, L2, …).</summary>
public sealed record SaveEscalationTemplateRequest(string? Name, string? Description, string? Status, List<EscalationLevelRequest>? Levels);

/// <param name="Name">e.g. "Team Lead".</param>
/// <param name="FromHours">Hours after assignment when the level applies.</param>
/// <param name="ToHours">Where the level ends on the ladder (optional).</param>
/// <param name="Action">Notify (default) or Reassign.</param>
/// <param name="To">Who: Role, User, Requester, DataField, or Assignee (whoever has the task).</param>
public sealed record EscalationLevelRequest(string? Name, double? FromHours, double? ToHours, string? Action, List<WorkflowAssignee>? To);

/// <summary>SLA &amp; Escalation › Escalation templates: reusable ladders (L1 Assignee → L2 Team Lead → L3 Manager …) for SLA rules.</summary>
public static class EscalationTemplateEndpoints
{
    private const string EntityName = "WorkflowEscalationTemplate";
    public const int MaxLevels = 10;

    public static readonly string[] TargetTypes =
        [WorkflowAssigneeTypes.CurrentAssignee, WorkflowAssigneeTypes.Role, WorkflowAssigneeTypes.User, WorkflowAssigneeTypes.Requester, WorkflowAssigneeTypes.DataField];

    public static RouteGroupBuilder MapEscalationTemplateEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/workflow-engine/escalation-templates").WithTags("Workflow Engine · SLA & Escalation");
        group.MapGet("/options", () => Results.Ok(new
        {
            TargetTypes, Actions = WorkflowEscalationActions.All, Statuses = WorkflowSlaRuleStatus.All, MaxLevels
        })).WithName("GetEscalationTemplateOptions");
        group.MapGet("", SearchAsync).WithName("GetEscalationTemplates");
        group.MapGet("/{id}", GetAsync).WithName("GetEscalationTemplate");
        group.MapPost("", CreateAsync).WithName("CreateEscalationTemplate");
        group.MapPut("/{id}", UpdateAsync).WithName("UpdateEscalationTemplate");
        group.MapDelete("/{id}", DeleteAsync).WithName("DeleteEscalationTemplate");
        return group;
    }

    private static Task<IResult> SearchAsync(
        string? status, string? search, HttpContext context, WorkflowEscalationTemplateRepository templates, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(await templates.SearchAsync(caller.ClientId, status, search, cancellationToken)));

    private static Task<IResult> GetAsync(
        string id, HttpContext context, WorkflowEscalationTemplateRepository templates, WorkflowSlaRuleRepository rules, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            await templates.GetVisibleAsync(id, caller.ClientId, cancellationToken) is { } template
                ? Results.Ok(new { Template = template, UsedBySlaRules = await rules.CodesUsingTemplateAsync(template.Code, cancellationToken) })
                : Results.NotFound());

    private static Task<IResult> CreateAsync(
        SaveEscalationTemplateRequest request, HttpContext context, WorkflowEscalationTemplateRepository templates, WorkflowNumbers numbers,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var now = DateTime.UtcNow;
            var template = new WorkflowEscalationTemplate
            {
                ClientId = caller.ClientId, TenantId = caller.TenantId, CreatedAt = now, CreatedBy = caller.Actor.Name, UpdatedAt = now,
                UpdatedBy = caller.Actor.Name
            };
            if (await ApplyAsync(template, request, templates, caller, cancellationToken) is { Count: > 0 } errors)
            {
                return Results.ValidationProblem(errors);
            }

            template.Code = await numbers.EscalationTemplateAsync(caller.ClientId, cancellationToken);
            template = await templates.CreateAsync(template, cancellationToken);
            await eventLogger.LogAsync(EntityName, template.Id, $"{template.Code} {template.Name}", EventAction.Created, cancellationToken);
            return Results.Created($"/api/workflow-engine/escalation-templates/{template.Id}", template);
        }, A360Actions.Create);

    private static Task<IResult> UpdateAsync(
        string id, SaveEscalationTemplateRequest request, HttpContext context, WorkflowEscalationTemplateRepository templates,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await OwnAsync(id, templates, caller, cancellationToken) is not { } template)
            {
                return Results.NotFound();
            }

            if (await ApplyAsync(template, request, templates, caller, cancellationToken) is { Count: > 0 } errors)
            {
                return Results.ValidationProblem(errors);
            }

            template.UpdatedAt = DateTime.UtcNow;
            template.UpdatedBy = caller.Actor.Name;
            await templates.UpdateAsync(template.Id, template, cancellationToken);
            await eventLogger.LogAsync(EntityName, template.Id, $"{template.Code} {template.Name}", EventAction.Updated, cancellationToken);
            return Results.Ok(template);
        }, A360Actions.Edit);

    private static Task<IResult> DeleteAsync(
        string id, HttpContext context, WorkflowEscalationTemplateRepository templates, WorkflowSlaRuleRepository rules, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await OwnAsync(id, templates, caller, cancellationToken) is not { } template)
            {
                return Results.NotFound();
            }

            if (await rules.CodesUsingTemplateAsync(template.Code, cancellationToken) is { Count: > 0 } usedBy)
            {
                return Results.Conflict(new { message = $"SLA rule(s) {string.Join(", ", usedBy)} use {template.Name}. Change them first, or set the template Inactive." });
            }

            template.IsDeleted = true;
            template.UpdatedAt = DateTime.UtcNow;
            template.UpdatedBy = caller.Actor.Name;
            await templates.UpdateAsync(template.Id, template, cancellationToken);
            await eventLogger.LogAsync(EntityName, template.Id, $"{template.Code} {template.Name}", EventAction.Deleted, cancellationToken);
            return Results.NoContent();
        }, A360Actions.Delete);

    private static async Task<WorkflowEscalationTemplate?> OwnAsync(
        string id, WorkflowEscalationTemplateRepository templates, PlatformCaller caller, CancellationToken cancellationToken) =>
        await templates.GetVisibleAsync(id, caller.ClientId, cancellationToken) is { } template && (template.ClientId == caller.ClientId || caller.Actor.FullAccess)
            ? template
            : null;

    private static async Task<Dictionary<string, string[]>> ApplyAsync(
        WorkflowEscalationTemplate template, SaveEscalationTemplateRequest request, WorkflowEscalationTemplateRepository templates, PlatformCaller caller,
        CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        var name = string.IsNullOrWhiteSpace(request.Name) ? null : request.Name.Trim();
        if (name is null || name.Length > 150) errors["Name"] = ["Name is required (at most 150 characters)"];
        else if (await templates.NameTakenAsync(name, caller.ClientId, template.Id, cancellationToken)) errors["Name"] = [$"A template is already called {name}"];
        if (request.Description?.Length > 2000) errors["Description"] = ["Description is at most 2000 characters"];
        var status = request.Status is null ? template.Status ?? WorkflowSlaRuleStatus.Active
            : WorkflowSlaRuleStatus.All.FirstOrDefault(s => s.Equals(request.Status.Trim(), StringComparison.OrdinalIgnoreCase));
        if (status is null) errors["Status"] = ["Status is Active or Inactive"];

        var levels = request.Levels ?? [];
        if (levels.Count is 0 or > MaxLevels) errors["Levels"] = [$"Give 1 to {MaxLevels} levels"];
        var built = new List<WorkflowEscalationTemplateLevel>();
        for (var i = 0; i < levels.Count; i++)
        {
            var level = levels[i];
            var key = $"Levels[{i}]";
            var levelName = string.IsNullOrWhiteSpace(level.Name) ? null : level.Name.Trim();
            var action = level.Action is null ? WorkflowEscalationActions.Notify
                : WorkflowEscalationActions.All.FirstOrDefault(a => a.Equals(level.Action.Trim(), StringComparison.OrdinalIgnoreCase));
            var to = (level.To ?? []).Select(t => new WorkflowAssignee
            {
                Type = TargetTypes.FirstOrDefault(type => type.Equals(t.Type?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? t.Type?.Trim() ?? "",
                Value = string.IsNullOrWhiteSpace(t.Value) ? null : t.Value.Trim()
            }).ToList();

            var problems = new List<string>();
            if (levelName is null || levelName.Length > 100) problems.Add("Name is required (at most 100 characters)");
            if (level.FromHours is not { } from || from < 0 || from > 24 * 365) problems.Add("From hours is 0 to 8760");
            if (level.ToHours is { } toHours && (level.FromHours is null || toHours <= level.FromHours)) problems.Add("To hours must be after From hours");
            if (action is null) problems.Add($"Action is {string.Join(" or ", WorkflowEscalationActions.All)}");
            if (to.Count == 0) problems.Add("Say who the level goes to");
            foreach (var target in to)
            {
                if (!TargetTypes.Contains(target.Type)) problems.Add($"Target type is {string.Join(", ", TargetTypes)}");
                else if (target.Type is WorkflowAssigneeTypes.Role or WorkflowAssigneeTypes.User or WorkflowAssigneeTypes.DataField && target.Value is null)
                    problems.Add($"Name the {target.Type.ToLowerInvariant()}");
            }

            if (action == WorkflowEscalationActions.Reassign && to.All(t => t.Type == WorkflowAssigneeTypes.CurrentAssignee))
                problems.Add("Reassign needs someone other than the assignee");
            if (i > 0 && level.FromHours is { } current && levels[i - 1].FromHours is { } previous && current <= previous)
                problems.Add("Each level starts later than the one before");
            if (problems.Count > 0)
            {
                errors[key] = problems.Distinct().ToArray();
                continue;
            }

            built.Add(new WorkflowEscalationTemplateLevel
            {
                Level = i + 1, Name = levelName!, FromHours = level.FromHours!.Value, ToHours = level.ToHours, Action = action!, To = to
            });
        }

        if (errors.Count > 0)
        {
            return errors;
        }

        template.Name = name!;
        template.Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();
        template.Status = status;
        template.Levels = built;
        return errors;
    }
}
