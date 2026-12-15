using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;

namespace A360.SharedPlatform.Api.ChecklistEngine.Categories;

/// <param name="Name">Category Name (required, unique).</param>
/// <param name="Status">Active (default) or Inactive: an inactive category can't be given to new templates or items.</param>
public sealed record SaveChecklistCategoryRequest(string? Name, string? Description, string? Status = null, string? Color = null);

/// <param name="Templates">Templates in the category.</param>
/// <param name="Active">Of those, the active (published) ones.</param>
/// <param name="Items">Checklist items on those templates.</param>
/// <param name="LibraryItems">Library items (Checklist Items page) in the category.</param>
/// <param name="Assignments">Active module links to those templates.</param>
/// <param name="Shared">A built-in category (no client): only a full-access user can change it.</param>
public sealed record ChecklistCategoryResponse(
    string Id, string Name, string? Description, string Status, string? Color, int Templates, int Active, int Items, int LibraryItems, int Assignments,
    bool Shared, DateTime? UpdatedAt, string? UpdatedBy);

/// <summary>
/// Checklist categories (Maintenance, Compliance, Safety …) for templates and library items, with how much uses each.
/// Renaming a category renames it on the client's templates and items; one in use can't be deleted (set it Inactive).
/// </summary>
public static class ChecklistCategoryEndpoints
{
    private const string EntityName = "ChecklistCategory";

    public static RouteGroupBuilder MapChecklistCategoryEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/checklist-engine/categories").WithTags("Checklist Engine · Categories");
        group.MapGet("", SearchAsync).WithName("GetChecklistCategories");
        group.MapGet("/options", OptionsAsync).WithName("GetChecklistCategoryOptions");
        group.MapGet("/{id}", GetAsync).WithName("GetChecklistCategory");
        group.MapPost("", CreateAsync).WithName("CreateChecklistCategory");
        group.MapPut("/{id}", UpdateAsync).WithName("UpdateChecklistCategory");
        group.MapDelete("/{id}", DeleteAsync).WithName("DeleteChecklistCategory");
        return group;
    }

    /// <summary>Names for the Category dropdowns (active ones only unless <paramref name="all"/>).</summary>
    private static Task<IResult> OptionsAsync(
        bool? all, HttpContext context, ChecklistCategoryRepository categories, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok((await categories.SearchAsync(caller.ClientId, all == true ? null : ChecklistCategoryStatus.Active, null, cancellationToken))
                .Select(c => new { c.Id, c.Name, c.Color })));

    private static Task<IResult> SearchAsync(
        string? status, string? search, HttpContext context, ChecklistCategoryRepository categories, ChecklistTemplateRepository templates,
        ChecklistItemRepository items, ChecklistBindingRepository bindings, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var found = await categories.SearchAsync(caller.ClientId, status, search, cancellationToken);
            var usage = await ChecklistCategoryUsage.LoadAsync(templates, items, bindings, caller.ClientId, cancellationToken);
            return Results.Ok(found.Select(usage.Response));
        });

    private static Task<IResult> GetAsync(
        string id, HttpContext context, ChecklistCategoryRepository categories, ChecklistTemplateRepository templates, ChecklistItemRepository items,
        ChecklistBindingRepository bindings, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            await categories.GetVisibleAsync(id, caller.ClientId, cancellationToken) is { } category
                ? Results.Ok((await ChecklistCategoryUsage.LoadAsync(templates, items, bindings, caller.ClientId, cancellationToken)).Response(category))
                : Results.NotFound());

    private static Task<IResult> CreateAsync(
        SaveChecklistCategoryRequest request, HttpContext context, ChecklistCategoryRepository categories, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var now = DateTime.UtcNow;
            var category = new ChecklistCategory
            {
                ClientId = caller.ClientId, TenantId = caller.TenantId, CreatedAt = now, CreatedBy = caller.Actor.Name, UpdatedAt = now, UpdatedBy = caller.Actor.Name
            };
            if (await ApplyAsync(category, request, categories, caller.ClientId, cancellationToken) is { Count: > 0 } errors)
            {
                return Results.ValidationProblem(errors);
            }

            category = await categories.CreateAsync(category, cancellationToken);
            await eventLogger.LogAsync(EntityName, category.Id, category.Name, EventAction.Created, cancellationToken);
            return Results.Created($"/api/checklist-engine/categories/{category.Id}", ChecklistCategoryUsage.Empty.Response(category));
        }, A360Actions.Create);

    private static Task<IResult> UpdateAsync(
        string id, SaveChecklistCategoryRequest request, HttpContext context, ChecklistCategoryRepository categories, ChecklistTemplateRepository templates,
        ChecklistItemRepository items, ChecklistBindingRepository bindings, ICurrentUserAccessor currentUser, ICallerAccessProvider access,
        IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await OwnAsync(id, categories, caller, cancellationToken) is not { } category)
            {
                return Results.NotFound();
            }

            var oldName = category.Name;
            if (await ApplyAsync(category, request, categories, category.ClientId, cancellationToken) is { Count: > 0 } errors)
            {
                return Results.ValidationProblem(errors);
            }

            category.UpdatedAt = DateTime.UtcNow;
            category.UpdatedBy = caller.Actor.Name;
            await categories.UpdateAsync(category.Id, category, cancellationToken);
            if (!oldName.Equals(category.Name, StringComparison.Ordinal))
            {
                // Templates and items store the name: they follow the rename (the client's own records; a shared category's
                // rename reaches the shared records only).
                await templates.RenameCategoryAsync(oldName, category.Name, category.ClientId, cancellationToken);
                await items.RenameCategoryAsync(oldName, category.Name, category.ClientId, cancellationToken);
            }

            await eventLogger.LogAsync(EntityName, category.Id, category.Name, EventAction.Updated, cancellationToken);
            return Results.Ok((await ChecklistCategoryUsage.LoadAsync(templates, items, bindings, caller.ClientId, cancellationToken)).Response(category));
        }, A360Actions.Edit);

    private static Task<IResult> DeleteAsync(
        string id, HttpContext context, ChecklistCategoryRepository categories, ChecklistTemplateRepository templates, ChecklistItemRepository items,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await OwnAsync(id, categories, caller, cancellationToken) is not { } category)
            {
                return Results.NotFound();
            }

            var usedByTemplates = await templates.CountInCategoryAsync(category.Name, caller.ClientId, cancellationToken);
            var usedByItems = await items.CountInCategoryAsync(category.Name, caller.ClientId, cancellationToken);
            if (usedByTemplates + usedByItems > 0)
            {
                return Results.Conflict(new
                {
                    message = $"{category.Name} is used by {usedByTemplates} template(s) and {usedByItems} checklist item(s). Move them to another category or set this one Inactive."
                });
            }

            category.IsDeleted = true;
            category.UpdatedAt = DateTime.UtcNow;
            category.UpdatedBy = caller.Actor.Name;
            await categories.UpdateAsync(category.Id, category, cancellationToken);
            await eventLogger.LogAsync(EntityName, category.Id, category.Name, EventAction.Deleted, cancellationToken);
            return Results.NoContent();
        }, A360Actions.Delete);

    /// <summary>The client's own category, or a shared one for a full-access user.</summary>
    private static async Task<ChecklistCategory?> OwnAsync(string id, ChecklistCategoryRepository categories, PlatformCaller caller, CancellationToken cancellationToken) =>
        await categories.GetVisibleAsync(id, caller.ClientId, cancellationToken) is { } category && (category.ClientId == caller.ClientId || caller.Actor.FullAccess)
            ? category
            : null;

    public static async Task<Dictionary<string, string[]>> ApplyAsync(
        ChecklistCategory category, SaveChecklistCategoryRequest request, ChecklistCategoryRepository categories, string? clientId, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        var name = request.Name?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > 100) errors["Name"] = ["Category Name is required (at most 100 characters)"];
        else if (await categories.NameTakenAsync(name, clientId, category.Id, cancellationToken)) errors["Name"] = [$"A category named {name} already exists"];
        if (request.Description?.Length > 1000) errors["Description"] = ["Description is at most 1000 characters"];
        var status = request.Status is null ? category.Status ?? ChecklistCategoryStatus.Active
            : ChecklistCategoryStatus.All.FirstOrDefault(s => s.Equals(request.Status.Trim(), StringComparison.OrdinalIgnoreCase));
        if (status is null) errors["Status"] = ["Status is Active or Inactive"];
        var color = string.IsNullOrWhiteSpace(request.Color) ? null : request.Color.Trim();
        if (color is not null && !System.Text.RegularExpressions.Regex.IsMatch(color, "^#[0-9A-Fa-f]{6}$")) errors["Color"] = ["Color is like #7C3AED"];
        if (errors.Count > 0)
        {
            return errors;
        }

        category.Name = name!;
        category.Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();
        category.Status = status;
        category.Color = color;
        return errors;
    }
}

/// <summary>How much uses each category (by name, ignoring case).</summary>
public sealed class ChecklistCategoryUsage
{
    private readonly Dictionary<string, (int Templates, int Active, int Items, int Assignments)> _templates = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _libraryItems = new(StringComparer.OrdinalIgnoreCase);

    public static readonly ChecklistCategoryUsage Empty = new();

    public static async Task<ChecklistCategoryUsage> LoadAsync(
        ChecklistTemplateRepository templates, ChecklistItemRepository items, ChecklistBindingRepository bindings, string? clientId,
        CancellationToken cancellationToken)
    {
        var usage = new ChecklistCategoryUsage();
        var assignments = await bindings.ActiveCountsByTemplateAsync(clientId, cancellationToken);
        foreach (var template in await templates.AllVisibleAsync(clientId, cancellationToken))
        {
            if (template.Category is not { } name) continue;
            var (count, active, itemCount, assigned) = usage._templates.GetValueOrDefault(name);
            usage._templates[name] = (count + 1, active + (template.Status == ChecklistTemplateStatus.Published ? 1 : 0),
                itemCount + ChecklistTemplateFigures.ItemCount(template), assigned + assignments.GetValueOrDefault(template.Id));
        }

        foreach (var item in await items.AllVisibleAsync(clientId, cancellationToken))
        {
            if (item.Category is { } name) usage._libraryItems[name] = usage._libraryItems.GetValueOrDefault(name) + 1;
        }

        return usage;
    }

    public ChecklistCategoryResponse Response(ChecklistCategory c)
    {
        var (templates, active, items, assignments) = _templates.GetValueOrDefault(c.Name);
        return new ChecklistCategoryResponse(
            c.Id, c.Name, c.Description, c.Status ?? ChecklistCategoryStatus.Active, c.Color, templates, active, items, _libraryItems.GetValueOrDefault(c.Name),
            assignments, c.ClientId is null, c.UpdatedAt ?? c.CreatedAt, c.UpdatedBy ?? c.CreatedBy);
    }
}

public static class ChecklistCategoryRules
{
    /// <summary>
    /// The category's stored name for a request value: it must be an active category (or the one the record already has).
    /// Null when none is given; adds to <paramref name="errors"/> when it is required and missing, unknown or inactive.
    /// </summary>
    public static async Task<string?> ResolveAsync(
        string? requested, string? current, bool required, ChecklistCategoryRepository categories, string? clientId, Dictionary<string, string[]> errors,
        CancellationToken cancellationToken)
    {
        var value = string.IsNullOrWhiteSpace(requested) ? null : requested.Trim();
        if (value is null)
        {
            if (required) errors["Category"] = ["Category is required"];
            return null;
        }

        if (await categories.GetByNameAsync(value, clientId, cancellationToken) is not { } category)
        {
            if (current is not null && current.Equals(value, StringComparison.OrdinalIgnoreCase)) return current;
            errors["Category"] = [$"Category {value} doesn't exist; add it under Categories first"];
            return null;
        }

        if (category.Status == ChecklistCategoryStatus.Inactive && !category.Name.Equals(current, StringComparison.OrdinalIgnoreCase))
        {
            errors["Category"] = [$"Category {category.Name} is inactive"];
            return null;
        }

        return category.Name;
    }
}

/// <summary>Adds the default shared categories (ChecklistEngine:DefaultCategories) at start-up; existing ones are left alone.</summary>
public sealed class ChecklistCategorySeeder(IServiceScopeFactory scopes, ChecklistEngineSettings settings, ILogger<ChecklistCategorySeeder> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            using var scope = scopes.CreateScope();
            var categories = scope.ServiceProvider.GetRequiredService<ChecklistCategoryRepository>();
            await categories.SeedSharedAsync(settings.DefaultCategories.Select(name => (name, $"{name} checklists")), stoppingToken);
        }
        catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
        {
            logger.LogWarning(exception, "Default checklist categories could not be added; add them under Categories.");
        }
    }
}
