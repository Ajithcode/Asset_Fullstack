using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;

namespace A360.SharedPlatform.Api.ChecklistEngine.ReusableAcrossModules;

/// <summary>The Manage Mapping form.</summary>
/// <param name="TemplateId">The template (or <see cref="TemplateCode"/>); on PUT it comes from the route.</param>
/// <param name="TemplateName">Template Name: renames the template when it differs.</param>
/// <param name="Status">Active, Inactive or Draft (the template's status; Active needs a published template).</param>
/// <param name="Modules">Reusable In (Modules): at least one.</param>
public sealed record SaveChecklistModuleMappingRequest(
    string? TemplateId, string? TemplateCode, string? TemplateName, string? Category, string? Status, List<string>? Modules);

public sealed record ChecklistModuleMappingResponse(
    string TemplateId, string TemplateCode, string TemplateName, string? Category, IReadOnlyList<string> Modules, string Status, string? Version,
    int Assignments, DateTime? LastUpdated, string? UpdatedBy)
{
    public static ChecklistModuleMappingResponse From(ChecklistTemplate t, int assignments) => new(
        t.Id, t.Code, t.Name, t.Category, t.Modules, ChecklistTemplateStatus.ScreenName(t.Status), t.PublishedVersionLabel ?? ChecklistTemplateFigures.DraftLabel(t),
        assignments, t.UpdatedAt ?? t.CreatedAt, t.UpdatedBy ?? t.CreatedBy);
}

/// <summary>
/// Reusable Across Modules: which modules a template is meant for. The mapping is the template's module list; a
/// template with no modules is open to every module, so removing a mapping makes it general again. Modules can't be
/// taken off while a module link (binding) of that module still uses the template.
/// </summary>
public static class ChecklistModuleMappingEndpoints
{
    private const string EntityName = "ChecklistTemplate";

    public static RouteGroupBuilder MapChecklistModuleMappingEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/checklist-engine/module-mappings").WithTags("Checklist Engine · Reusable across modules");
        group.MapGet("", SearchAsync).WithName("GetChecklistModuleMappings");
        group.MapGet("/options", OptionsAsync).WithName("GetChecklistModuleMappingOptions");
        group.MapGet("/{templateId}", GetAsync).WithName("GetChecklistModuleMapping");
        group.MapPost("", CreateAsync).WithName("CreateChecklistModuleMapping");
        group.MapPut("/{templateId}", UpdateAsync).WithName("UpdateChecklistModuleMapping");
        group.MapDelete("/{templateId}", DeleteAsync).WithName("DeleteChecklistModuleMapping");
        return group;
    }

    private static Task<IResult> OptionsAsync(
        HttpContext context, ChecklistTemplateRepository templates, ChecklistCategoryRepository categories, ChecklistEngineSettings settings,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller => Results.Ok(new
        {
            Modules = settings.Modules,
            Categories = (await categories.SearchAsync(caller.ClientId, ChecklistCategoryStatus.Active, null, cancellationToken)).Select(c => c.Name),
            Statuses = ChecklistTemplateStatus.ScreenStatuses,
            Templates = (await templates.AllVisibleAsync(caller.ClientId, cancellationToken)).OrderBy(t => t.Code).Select(t => new
            {
                t.Id, t.Code, t.Name, t.Category, t.Modules, Status = ChecklistTemplateStatus.ScreenName(t.Status), Label = $"{t.Code} – {t.Name}"
            })
        }));

    /// <param name="status">Active, Inactive or Draft.</param>
    /// <param name="includeUnmapped">Also templates open to every module (no modules chosen).</param>
    private static Task<IResult> SearchAsync(
        string? module, string? category, string? status, string? search, bool? includeUnmapped, HttpContext context, ChecklistTemplateRepository templates,
        ChecklistBindingRepository bindings, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var stored = status is null ? null : ChecklistTemplateStatus.Stored(status) ?? status;
            var found = await templates.MappingsAsync(caller.ClientId, module, category, stored, search, includeUnmapped == true, cancellationToken);
            var assignments = await bindings.ActiveCountsByTemplateAsync(caller.ClientId, cancellationToken);
            return Results.Ok(found.Select(t => ChecklistModuleMappingResponse.From(t, assignments.GetValueOrDefault(t.Id))));
        });

    private static Task<IResult> GetAsync(
        string templateId, HttpContext context, ChecklistTemplateRepository templates, ChecklistBindingRepository bindings, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            await templates.GetVisibleAsync(templateId, caller.ClientId, cancellationToken) is { } template
                ? Results.Ok(ChecklistModuleMappingResponse.From(template, (int)await bindings.CountForTemplateAsync(template.Id, cancellationToken)))
                : Results.NotFound());

    private static Task<IResult> CreateAsync(
        SaveChecklistModuleMappingRequest request, HttpContext context, ChecklistTemplateRepository templates, ChecklistBindingRepository bindings,
        ChecklistCategoryRepository categories, ChecklistEngineSettings settings, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var template = !string.IsNullOrWhiteSpace(request.TemplateId)
                ? await templates.GetVisibleAsync(request.TemplateId.Trim(), caller.ClientId, cancellationToken)
                : !string.IsNullOrWhiteSpace(request.TemplateCode)
                    ? await templates.GetByCodeAsync(request.TemplateCode.Trim(), caller.ClientId, cancellationToken)
                    : null;
            if (template is null || (template.ClientId != caller.ClientId && !caller.Actor.FullAccess))
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["Template"] = ["Choose a template"] });
            }

            if (template.Modules.Count > 0)
            {
                return Results.Conflict(new { message = $"{template.Code} is already mapped to {string.Join(", ", template.Modules)}; edit that mapping instead." });
            }

            return await SaveAsync(template, request, true, templates, bindings, categories, settings, caller, eventLogger, cancellationToken);
        }, A360Actions.Create);

    private static Task<IResult> UpdateAsync(
        string templateId, SaveChecklistModuleMappingRequest request, HttpContext context, ChecklistTemplateRepository templates,
        ChecklistBindingRepository bindings, ChecklistCategoryRepository categories, ChecklistEngineSettings settings, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            await templates.GetVisibleAsync(templateId, caller.ClientId, cancellationToken) is { } template
            && (template.ClientId == caller.ClientId || caller.Actor.FullAccess)
                ? await SaveAsync(template, request, false, templates, bindings, categories, settings, caller, eventLogger, cancellationToken)
                : Results.NotFound(), A360Actions.Edit);

    /// <summary>Removes the mapping: the template is open to every module again.</summary>
    private static Task<IResult> DeleteAsync(
        string templateId, HttpContext context, ChecklistTemplateRepository templates, ChecklistBindingRepository bindings, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await templates.GetVisibleAsync(templateId, caller.ClientId, cancellationToken) is not { } template
                || (template.ClientId != caller.ClientId && !caller.Actor.FullAccess))
            {
                return Results.NotFound();
            }

            if (await LinkedModulesAsync(template, [], bindings, caller, cancellationToken) is { Count: > 0 } linked)
            {
                return Results.Conflict(new { message = $"{template.Code} is linked in {string.Join(", ", linked)}. Remove those module links first." });
            }

            template.Modules = [];
            template.UpdatedAt = DateTime.UtcNow;
            template.UpdatedBy = caller.Actor.Name;
            await templates.UpdateAsync(template.Id, template, cancellationToken);
            await eventLogger.LogAsync(EntityName, template.Id, $"{template.Code} {template.Name} (module mapping removed)", EventAction.Updated, cancellationToken);
            return Results.NoContent();
        }, A360Actions.Delete);

    private static async Task<IResult> SaveAsync(
        ChecklistTemplate template, SaveChecklistModuleMappingRequest request, bool created, ChecklistTemplateRepository templates,
        ChecklistBindingRepository bindings, ChecklistCategoryRepository categories, ChecklistEngineSettings settings, PlatformCaller caller,
        IEventLogger eventLogger, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        var modules = ChecklistTemplateEndpoints.CanonicalModules(request.Modules, settings);
        if (modules.Count == 0) errors["Modules"] = ["Choose at least one module"];
        else if (modules.FirstOrDefault(m => !settings.Modules.Contains(m)) is { } unknown)
            errors["Modules"] = [$"{unknown} isn't a module; choose from {string.Join(", ", settings.Modules)}"];

        var name = request.TemplateName?.Trim();
        if (request.TemplateName is not null && (string.IsNullOrEmpty(name) || name.Length > 150)) errors["TemplateName"] = ["Template Name is required (at most 150 characters)"];
        var category = request.Category is null
            ? template.Category
            : await ChecklistCategoryRules.ResolveAsync(request.Category, template.Category, true, categories, caller.ClientId, errors, cancellationToken);
        var status = ChecklistTemplateEndpoints.TargetStatus(template, request.Status, out var statusError);
        if (statusError is not null) errors["Status"] = [statusError];
        else if (status == ChecklistTemplateStatus.Published && template.PublishedVersion is null)
            errors["Status"] = ["The template has never been published; publish it under Templates to make it Active"];
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        if (await LinkedModulesAsync(template, modules, bindings, caller, cancellationToken) is { Count: > 0 } linked)
        {
            return Results.Conflict(new { message = $"{template.Code} is linked in {string.Join(", ", linked)}; keep those modules or remove the links first." });
        }

        template.Modules = modules;
        template.Name = string.IsNullOrEmpty(name) ? template.Name : name;
        template.Category = category;
        template.Status = status;
        template.UpdatedAt = DateTime.UtcNow;
        template.UpdatedBy = caller.Actor.Name;
        await templates.UpdateAsync(template.Id, template, cancellationToken);
        await eventLogger.LogAsync(EntityName, template.Id, $"{template.Code} {template.Name} (reusable in {string.Join(", ", modules)})", EventAction.Updated, cancellationToken);
        var response = ChecklistModuleMappingResponse.From(template, (int)await bindings.CountForTemplateAsync(template.Id, cancellationToken));
        return created ? Results.Created($"/api/checklist-engine/module-mappings/{template.Id}", response) : Results.Ok(response);
    }

    /// <summary>Modules (not in <paramref name="keep"/>) whose links use the template.</summary>
    private static async Task<List<string>> LinkedModulesAsync(
        ChecklistTemplate template, IReadOnlyCollection<string> keep, ChecklistBindingRepository bindings, PlatformCaller caller, CancellationToken cancellationToken) =>
        (await bindings.SearchAsync(caller.ClientId, null, null, template.Code, cancellationToken))
        .Where(b => b.TemplateId == template.Id && !keep.Contains(b.Module, StringComparer.OrdinalIgnoreCase))
        .Select(b => b.Module).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
}
