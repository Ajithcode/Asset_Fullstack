using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;

namespace A360.SharedPlatform.Api.WorkflowEngine.WorkflowBuilder;

/// <param name="DefaultSla">As picked on the screen, e.g. "2 Business Days"; <paramref name="DefaultSlaHours"/> is what counts.</param>
/// <param name="CalendarCode">Working calendar; none = every hour.</param>
public sealed record SaveWorkflowSetupRequest(
    string? DefaultSla, double? DefaultSlaHours, string? CalendarCode, string? NumberPrefix, int? RetainDays, bool? AllowParallelVersions, bool? AutoArchive,
    bool? NotifyOnStart, bool? NotifyOnComplete, bool? AuditTrail);

/// <param name="Saved">False: nobody saved settings yet, these are the defaults.</param>
public sealed record WorkflowSetupResponse(
    bool Saved, string? DefaultSla, double? DefaultSlaHours, string? CalendarCode, string NumberPrefix, int RetainDays, bool AllowParallelVersions, bool AutoArchive,
    bool NotifyOnStart, bool NotifyOnComplete, bool AuditTrail)
{
    public static WorkflowSetupResponse From(WorkflowSetup s) => new(
        s.UpdatedAt is not null, s.DefaultSla, s.DefaultSlaHours, s.CalendarCode, s.NumberPrefix, s.RetainDays, s.AllowParallelVersions, s.AutoArchive, s.NotifyOnStart,
        s.NotifyOnComplete, s.AuditTrail);
}

/// <summary>Workflow Builder › Settings, and what the engine's forms pick from (people, roles, groups, calendars).</summary>
public static class WorkflowSetupEndpoints
{
    public static void MapWorkflowSetupEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/workflow-engine/setup").WithTags("Workflow Engine · Settings");
        group.MapGet("", GetAsync).WithName("GetWorkflowSetup");
        group.MapPut("", SaveAsync).WithName("SaveWorkflowSetup");
        group.MapGet("/options", OptionsAsync).WithName("GetWorkflowSetupOptions");
    }

    private static Task<IResult> GetAsync(
        HttpContext context, WorkflowSetupRepository setups, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(WorkflowSetupResponse.From(await setups.InForceAsync(caller.ClientId, cancellationToken))));

    private static Task<IResult> OptionsAsync(
        HttpContext context, PlatformUsers users, A360.SharedPlatform.Repository.DocumentEngine.AccessControl.DocumentGroupRepository groups,
        WorkCalendarRepository calendars, WorkflowDefinitionRepository definitions, WorkflowEngineSettings settings, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var people = await users.SearchAsync(null, 200, cancellationToken);
            return Results.Ok(new
            {
                Me = caller.Actor.Keys,
                caller.Actor.Name,
                Modules = settings.TaskModules,
                People = people.Select(p => new { p.Key, Name = p.Name ?? p.Key, p.Role }),
                Roles = people.Select(p => p.Role).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Order(),
                Groups = (await groups.SearchAsync(caller.ClientId, null, "Active", cancellationToken)).Select(g => new { g.Id, g.Name }),
                Calendars = (await calendars.SearchAsync(caller.ClientId, WorkCalendarStatus.Active, null, cancellationToken)).Select(c => new { c.Code, c.Name, c.IsDefault }),
                Workflows = (await definitions.SearchAsync(caller.ClientId, null, null, null, cancellationToken))
                    .Where(d => d.Status != WorkflowDefinitionStatus.Archived)
                    .Select(d => new { d.Id, d.Code, d.Name, d.Module, WorkflowType = WorkflowTypes.Of(d.WorkflowType), d.Status }),
                settings.Currency
            });
        });

    private static Task<IResult> SaveAsync(
        SaveWorkflowSetupRequest request, HttpContext context, WorkflowSetupRepository setups, WorkflowSlaCalendar calendars, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var own = await setups.GetForAsync(caller.ClientId, cancellationToken);
            var setup = own ?? new WorkflowSetup { ClientId = caller.ClientId, TenantId = caller.TenantId, CreatedAt = DateTime.UtcNow, CreatedBy = caller.Actor.Name };
            var errors = new Dictionary<string, string[]>();
            var prefix = request.NumberPrefix?.Trim();
            var calendar = string.IsNullOrWhiteSpace(request.CalendarCode) ? null : request.CalendarCode.Trim();
            if (prefix is null or { Length: 0 or > 15 } || !System.Text.RegularExpressions.Regex.IsMatch(prefix, "^[A-Za-z0-9/_-]+$"))
                errors["NumberPrefix"] = ["The prefix is 1 to 15 letters, digits, '-', '_' or '/'"];
            if (request.RetainDays is not (>= 1 and <= 36500)) errors["RetainDays"] = ["Retain at least 1 day"];
            if (request.DefaultSlaHours is <= 0 or > 24 * 365) errors["DefaultSlaHours"] = ["The default SLA is more than 0 and at most 8760 hours"];
            if (request.DefaultSla?.Length > 50) errors["DefaultSla"] = ["The default SLA is at most 50 characters"];
            if (calendar is not null && !calendar.Equals(setup.CalendarCode, StringComparison.OrdinalIgnoreCase)
                && await calendars.ProblemAsync(calendar, caller.ClientId, cancellationToken) is { } problem) errors["CalendarCode"] = [problem];
            if (errors.Count > 0)
            {
                return Results.ValidationProblem(errors);
            }

            setup.DefaultSla = string.IsNullOrWhiteSpace(request.DefaultSla) ? null : request.DefaultSla.Trim();
            setup.DefaultSlaHours = request.DefaultSlaHours;
            setup.CalendarCode = calendar;
            setup.NumberPrefix = prefix!;
            setup.RetainDays = request.RetainDays!.Value;
            setup.AllowParallelVersions = request.AllowParallelVersions ?? setup.AllowParallelVersions;
            setup.AutoArchive = request.AutoArchive ?? setup.AutoArchive;
            setup.NotifyOnStart = request.NotifyOnStart ?? setup.NotifyOnStart;
            setup.NotifyOnComplete = request.NotifyOnComplete ?? setup.NotifyOnComplete;
            setup.AuditTrail = request.AuditTrail ?? setup.AuditTrail;
            setup.UpdatedAt = DateTime.UtcNow;
            setup.UpdatedBy = caller.Actor.Name;
            if (own is null) setup = await setups.CreateAsync(setup, cancellationToken);
            else await setups.UpdateAsync(setup.Id, setup, cancellationToken);
            await eventLogger.LogAsync("WorkflowSetup", setup.Id, "Workflow engine settings", EventAction.Updated, cancellationToken);
            return Results.Ok(WorkflowSetupResponse.From(setup));
        }, A360Actions.Edit);
}
