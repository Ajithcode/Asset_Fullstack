using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;

namespace A360.SharedPlatform.Api.ReportingEngine.StandardCustom;

public sealed record UseTemplateRequest(string? Name, string? Code, string? Description, string? Module, string? Visibility, List<string>? TeamRoles);

public sealed record TemplateFromReportRequest(string? Name, string? Description, string? Visibility, List<string>? TeamRoles);

public sealed record TemplateSummary(ReportTemplate Template, string SourceName, string Module, string ReportType, bool CanUse, bool CanEdit);

/// <summary>
/// Report templates: report designs to start from. Saving one checks the design like a report; using one makes a new
/// private report. Same sharing rules as reports; standard templates are read-only.
/// </summary>
public sealed class ReportTemplateService(
    ReportTemplateRepository templates,
    ReportService reports,
    ReportRunner runner,
    ReportingNumbers numbers)
{
    public async Task<IReadOnlyList<TemplateSummary>> SearchAsync(
        string? kind, string? module, string? search, PlatformCaller caller, CancellationToken cancellationToken) =>
        (await templates.SearchAsync(ReportHttp.Viewer(caller), kind, null, search, null, cancellationToken))
        .Select(t => Summary(t, caller))
        .Where(t => string.IsNullOrWhiteSpace(module) || t.Module.Equals(module.Trim(), StringComparison.OrdinalIgnoreCase))
        .ToList();

    public TemplateSummary Summary(ReportTemplate template, PlatformCaller caller)
    {
        var source = ReportSources.Find(template.Source);
        return new TemplateSummary(template, source?.Name ?? template.Source, ReportService.ModuleOf(template.Module, source),
            ReportService.TypeOf(Definition(template)), source?.CanView(caller) == true, ReportService.CanEdit(template, caller));
    }

    public async Task<ReportTemplate> GetAsync(string idOrCode, PlatformCaller caller, CancellationToken cancellationToken) =>
        await templates.FindAsync(idOrCode, ReportHttp.Viewer(caller), cancellationToken) ?? throw PlatformException.NotFound($"Template {idOrCode} not found");

    /// <summary>"Save as Template" from the builder: the report as typed (not saved as a report).</summary>
    public async Task<ReportTemplate> CreateAsync(SaveReportCommand command, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var draft = reports.Draft(command with { Visibility = ReportVisibility.Private }, caller);
        var template = new ReportTemplate
        {
            ClientId = caller.ClientId, TenantId = caller.TenantId, Kind = ReportKinds.Custom, Status = "Active", Owner = caller.Actor.Name,
            OwnerKeys = caller.Actor.Keys.ToList(), CreatedAt = DateTime.UtcNow, CreatedBy = caller.Actor.Name, Revision = 1
        };
        Copy(draft, template);
        SetVisibility(template, command.Visibility, command.TeamRoles, caller);
        template.Code = await numbers.TemplateAsync(caller.ClientId, cancellationToken);
        template.UpdatedAt = template.CreatedAt;
        await templates.CreateAsync(template, cancellationToken);
        return template;
    }

    /// <summary>A template from a saved report the caller can see.</summary>
    public async Task<ReportTemplate> FromReportAsync(string idOrCode, TemplateFromReportRequest? request, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var report = await reports.GetAsync(idOrCode, caller, cancellationToken);
        var copy = BsonSerializer.Deserialize<ReportDefinition>(report.ToBson());
        return await CreateAsync(new SaveReportCommand(null, request?.Name ?? report.Name, request?.Description ?? copy.Description, copy.Category, copy.Source,
            copy.Columns, copy.Filters, copy.Parameters, copy.GroupBy, copy.Measures, copy.Sort, copy.RowLimit, copy.Chart, request?.Visibility, null, copy.Module,
            copy.ReportType, request?.TeamRoles), caller, cancellationToken);
    }

    public async Task<ReportTemplate> UpdateAsync(string id, SaveReportCommand command, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var template = await EditableAsync(id, caller, cancellationToken);
        if (command.Revision is { } revision && revision != template.Revision)
        {
            throw PlatformException.Conflict($"{template.Code} was changed by someone else (revision {template.Revision}); reload it and try again");
        }

        var current = Definition(template);
        var merged = new SaveReportCommand(null, command.Name ?? template.Name, command.Description ?? template.Description, command.Category ?? template.Category,
            command.Source ?? template.Source, command.Columns ?? current.Columns, command.Filters ?? current.Filters, command.Parameters ?? current.Parameters,
            command.GroupBy ?? current.GroupBy, command.Measures ?? current.Measures, command.Sort ?? current.Sort, command.RowLimit ?? current.RowLimit,
            command.Chart ?? current.Chart, ReportVisibility.Private, null, command.Module ?? template.Module, command.ReportType ?? template.ReportType);
        Copy(reports.Draft(merged, caller), template);
        if (command.Visibility is not null || command.TeamRoles is not null) SetVisibility(template, command.Visibility ?? template.Visibility, command.TeamRoles, caller);
        return await SaveAsync(template, caller, cancellationToken);
    }

    public async Task<ReportTemplate> DeleteAsync(string id, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var template = await GetAsync(id, caller, cancellationToken);
        if (template.Kind == ReportKinds.Standard) throw PlatformException.Conflict("Standard templates can't be deleted");
        if (!(caller.Actor.FullAccess || ReportHttp.Owns(template, caller) || (ReportVisibility.IsShared(template.Visibility) && caller.Allows(A360Actions.Delete))))
        {
            throw PlatformException.Forbidden($"Only the owner of {template.Code}, or someone allowed to delete in {PlatformAccess.PermissionModule}, can delete it");
        }

        template.IsDeleted = true;
        return await SaveAsync(template, caller, cancellationToken);
    }

    /// <summary>A new private report from the template.</summary>
    public async Task<ReportDefinition> UseAsync(string idOrCode, UseTemplateRequest? request, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var template = await GetAsync(idOrCode, caller, cancellationToken);
        var copy = Definition(BsonSerializer.Deserialize<ReportTemplate>(template.ToBson()));
        var report = await reports.CreateAsync(new SaveReportCommand(request?.Code, request?.Name ?? template.Name, request?.Description ?? template.Description,
            template.Category, template.Source, copy.Columns, copy.Filters, copy.Parameters, copy.GroupBy, copy.Measures, copy.Sort, copy.RowLimit, copy.Chart,
            request?.Visibility ?? ReportVisibility.Private, null, request?.Module ?? template.Module, template.ReportType, request?.TeamRoles, template.Code),
            caller, cancellationToken);
        await templates.CountUseAsync(template.Id, cancellationToken);
        return report;
    }

    /// <summary>The template as an (unsaved) report.</summary>
    public static ReportDefinition Definition(ReportTemplate template) => new()
    {
        Code = template.Code, Name = template.Name, Description = template.Description, Category = template.Category, Kind = template.Kind,
        Module = template.Module, ReportType = template.ReportType, Source = template.Source, Columns = template.Columns, Filters = template.Filters,
        Parameters = template.Parameters, GroupBy = template.GroupBy, Measures = template.Measures, Sort = template.Sort, RowLimit = template.RowLimit,
        Chart = template.Chart, ClientId = template.ClientId, Visibility = template.Visibility
    };

    private static void Copy(ReportDefinition draft, ReportTemplate template)
    {
        template.Name = draft.Name;
        template.Description = draft.Description;
        template.Category = draft.Category;
        template.Module = draft.Module;
        template.ReportType = draft.ReportType;
        template.Source = draft.Source;
        template.Columns = draft.Columns;
        template.Filters = draft.Filters;
        template.Parameters = draft.Parameters;
        template.GroupBy = draft.GroupBy;
        template.Measures = draft.Measures;
        template.Sort = draft.Sort;
        template.RowLimit = draft.RowLimit;
        template.Chart = draft.Chart;
    }

    private static void SetVisibility(ReportTemplate template, string? visibility, List<string>? teamRoles, PlatformCaller caller)
    {
        var chosen = visibility is null ? template.Visibility
            : ReportVisibility.Parse(visibility) ?? throw PlatformException.Invalid($"Visibility is one of {string.Join(", ", ReportVisibility.All)}");
        if (ReportVisibility.IsShared(chosen) && chosen != template.Visibility && !caller.Allows(A360Actions.Create))
        {
            throw PlatformException.Forbidden($"Sharing a template needs the create permission of {PlatformAccess.PermissionModule}; keep it private");
        }

        template.Visibility = chosen;
        if (chosen == ReportVisibility.Team)
        {
            template.TeamRoles = ReportHttp.TeamRoles(teamRoles, caller);
            if (template.TeamRoles.Count == 0) throw PlatformException.Invalid("Name the team's roles (TeamRoles)");
        }
    }

    private async Task<ReportTemplate> EditableAsync(string id, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var template = await GetAsync(id, caller, cancellationToken);
        if (template.Kind == ReportKinds.Standard) throw PlatformException.Conflict($"{template.Code} is a standard template; use it to make a report");
        return ReportService.CanEdit(template, caller)
            ? template
            : throw PlatformException.Forbidden($"Only the owner of {template.Code}, or someone allowed to edit in {PlatformAccess.PermissionModule}, can change it");
    }

    private async Task<ReportTemplate> SaveAsync(ReportTemplate template, PlatformCaller caller, CancellationToken cancellationToken)
    {
        template.UpdatedAt = DateTime.UtcNow;
        template.UpdatedBy = caller.Actor.Name;
        template.Revision++;
        return await templates.ReplaceIfRevisionAsync(template, cancellationToken)
            ? template
            : throw PlatformException.Conflict($"{template.Code} was changed by someone else at the same time; reload it and try again");
    }
}

/// <summary>Report Templates tab and the builder's "Save as Template": /api/reporting-engine/report-templates.</summary>
public static class ReportTemplateEndpoints
{
    private const string Entity = "Report Template";

    public static void MapReportTemplateEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/reporting-engine/report-templates").WithTags("Reporting Engine · Standard & Custom");
        group.MapGet("", SearchAsync).WithName("GetReportTemplates");
        group.MapGet("/{idOrCode}", GetAsync).WithName("GetReportTemplate");
        group.MapPost("", CreateAsync).WithName("CreateReportTemplate");
        group.MapPost("/from-report/{idOrCode}", FromReportAsync).WithName("CreateReportTemplateFromReport");
        group.MapPut("/{id}", UpdateAsync).WithName("UpdateReportTemplate");
        group.MapDelete("/{id}", DeleteAsync).WithName("DeleteReportTemplate");
        group.MapPost("/{idOrCode}/use", UseAsync).WithName("UseReportTemplate");
    }

    private static Task<IResult> SearchAsync(
        string? kind, string? module, string? search, int? page, int? pageSize, HttpContext context, ReportTemplateService service, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var found = await service.SearchAsync(kind, module, search, caller, cancellationToken);
            if (page is null && pageSize is null) return Results.Ok(found);
            var (number, size, skip) = ReportPaging.Of(page, pageSize);
            return Results.Ok(ReportPaging.Page(found.Skip(skip).Take(size).ToList(), found.Count, number, size));
        });

    private static Task<IResult> GetAsync(
        string idOrCode, HttpContext context, ReportTemplateService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(service.Summary(await service.GetAsync(idOrCode, caller, cancellationToken), caller)));

    private static Task<IResult> CreateAsync(
        SaveReportCommand command, HttpContext context, ReportTemplateService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var template = await service.CreateAsync(command, caller, cancellationToken);
            await eventLogger.LogAsync(Entity, template.Id, $"{template.Code} {template.Name}", EventAction.Created, cancellationToken);
            return Results.Created($"/api/reporting-engine/report-templates/{template.Id}", service.Summary(template, caller));
        });

    private static Task<IResult> FromReportAsync(
        string idOrCode, TemplateFromReportRequest? request, HttpContext context, ReportTemplateService service, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var template = await service.FromReportAsync(idOrCode, request, caller, cancellationToken);
            await eventLogger.LogAsync(Entity, template.Id, $"{template.Code} {template.Name} (from {idOrCode})", EventAction.Created, cancellationToken);
            return Results.Created($"/api/reporting-engine/report-templates/{template.Id}", service.Summary(template, caller));
        });

    private static Task<IResult> UpdateAsync(
        string id, SaveReportCommand command, HttpContext context, ReportTemplateService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var template = await service.UpdateAsync(id, command, caller, cancellationToken);
            await eventLogger.LogAsync(Entity, template.Id, $"{template.Code} {template.Name}", EventAction.Updated, cancellationToken);
            return Results.Ok(service.Summary(template, caller));
        });

    private static Task<IResult> DeleteAsync(
        string id, HttpContext context, ReportTemplateService service, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var template = await service.DeleteAsync(id, caller, cancellationToken);
            await eventLogger.LogAsync(Entity, template.Id, $"{template.Code} {template.Name}", EventAction.Deleted, cancellationToken);
            return Results.NoContent();
        });

    private static Task<IResult> UseAsync(
        string idOrCode, UseTemplateRequest? request, HttpContext context, ReportTemplateService service, ReportService reports, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var report = await service.UseAsync(idOrCode, request, caller, cancellationToken);
            await eventLogger.LogAsync("Report", report.Id, $"{report.Code} {report.Name} (from template {report.TemplateCode})", EventAction.Created, cancellationToken);
            return Results.Created($"/api/reporting-engine/reports/{report.Id}", reports.Summary(report, caller));
        });
}
