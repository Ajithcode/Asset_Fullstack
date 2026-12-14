using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;

namespace A360.SharedPlatform.Api.ChecklistEngine.ChecklistItems;

public sealed record SaveChecklistItemRequest(
    string? Code, string? Category, List<string>? Tags, List<string>? Modules, string? Status, ChecklistItemDefinition? Definition);

public sealed record ChecklistItemResponse(
    string Id, string Code, string? Category, IReadOnlyList<string> Tags, IReadOnlyList<string> Modules, string Status,
    ChecklistItemDefinition Definition, int Revision, IReadOnlyList<string>? UsedInTemplates, DateTime? UpdatedAt, string? UpdatedBy)
{
    public static ChecklistItemResponse From(ChecklistItem i, IReadOnlyList<string>? usedIn = null) => new(
        i.Id, i.Code, i.Category, i.Tags, i.Modules, i.Status ?? ChecklistItemStatus.Active, i.Definition, i.Revision, usedIn, i.UpdatedAt, i.UpdatedBy);
}

/// <summary>
/// Checklist Items: the library of reusable questions every template (and so every module) can use. Reading needs
/// sign-in; changes need the Shared Platform Services permission. Templates keep a copy, so edits here reach a template
/// only when its items are refreshed and it is published again.
/// </summary>
public static class ChecklistItemEndpoints
{
    private const string EntityName = "ChecklistItem";

    public static RouteGroupBuilder MapChecklistItemEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/checklist-engine/items").WithTags("Checklist Engine · Checklist Items");
        group.MapGet("", SearchAsync).WithName("GetChecklistItems");
        group.MapGet("/options", () => Results.Ok(new
        {
            ResponseTypes = ChecklistResponseTypes.All,
            FailureActions = ChecklistFailureActions.All,
            Statuses = ChecklistItemStatus.All,
            YesNoExpectedValues = new[] { "Yes", "No" }
        })).WithName("GetChecklistItemOptions");
        group.MapGet("/{id}", GetAsync).WithName("GetChecklistItem");
        group.MapPost("", CreateAsync).WithName("CreateChecklistItem");
        group.MapPut("/{id}", UpdateAsync).WithName("UpdateChecklistItem");
        group.MapDelete("/{id}", DeleteAsync).WithName("DeleteChecklistItem");
        return group;
    }

    private static Task<IResult> SearchAsync(
        string? category, string? responseType, string? status, string? module, string? tag, string? search, int? limit, HttpContext context,
        ChecklistItemRepository items, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok((await items.SearchAsync(new ChecklistItemQuery(caller.ClientId, category, responseType, status, module, tag, search, limit ?? 500), cancellationToken))
                .Select(i => ChecklistItemResponse.From(i))));

    private static Task<IResult> GetAsync(
        string id, HttpContext context, ChecklistItemRepository items, ChecklistTemplateRepository templates, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            await items.GetVisibleAsync(id, caller.ClientId, cancellationToken) is { } item
                ? Results.Ok(ChecklistItemResponse.From(item, await templates.CodesUsingItemAsync(item.Id, cancellationToken)))
                : Results.NotFound());

    private static Task<IResult> CreateAsync(
        SaveChecklistItemRequest request, HttpContext context, ChecklistItemRepository items, ChecklistNumbers numbers, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var now = DateTime.UtcNow;
            var item = new ChecklistItem
            {
                ClientId = caller.ClientId, TenantId = caller.TenantId, CreatedAt = now, CreatedBy = caller.Actor.Name, UpdatedAt = now, UpdatedBy = caller.Actor.Name
            };
            if (await ApplyAsync(item, request, items, caller, cancellationToken) is { Count: > 0 } errors)
            {
                return Results.ValidationProblem(errors);
            }

            item.Code ??= await numbers.ItemAsync(caller.ClientId, cancellationToken);
            item = await items.CreateAsync(item, cancellationToken);
            await eventLogger.LogAsync(EntityName, item.Id, $"{item.Code} {item.Definition.Text}", EventAction.Created, cancellationToken);
            return Results.Created($"/api/checklist-engine/items/{item.Id}", ChecklistItemResponse.From(item));
        }, A360Actions.Create);

    private static Task<IResult> UpdateAsync(
        string id, SaveChecklistItemRequest request, HttpContext context, ChecklistItemRepository items, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await items.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } item || (item.ClientId != caller.ClientId && !caller.Actor.FullAccess))
            {
                return Results.NotFound();
            }

            if (await ApplyAsync(item, request, items, caller, cancellationToken) is { Count: > 0 } errors)
            {
                return Results.ValidationProblem(errors);
            }

            item.Revision++;
            item.UpdatedAt = DateTime.UtcNow;
            item.UpdatedBy = caller.Actor.Name;
            await items.UpdateAsync(item.Id, item, cancellationToken);
            await eventLogger.LogAsync(EntityName, item.Id, $"{item.Code} {item.Definition.Text}", EventAction.Updated, cancellationToken);
            return Results.Ok(ChecklistItemResponse.From(item));
        }, A360Actions.Edit);

    private static Task<IResult> DeleteAsync(
        string id, HttpContext context, ChecklistItemRepository items, ChecklistTemplateRepository templates, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await items.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } item || (item.ClientId != caller.ClientId && !caller.Actor.FullAccess))
            {
                return Results.NotFound();
            }

            if (await templates.CodesUsingItemAsync(item.Id, cancellationToken) is { Count: > 0 } usedIn)
            {
                return Results.Conflict(new { message = $"{item.Code} is used in {string.Join(", ", usedIn)}. Set it Inactive instead, or remove it from those templates first." });
            }

            item.IsDeleted = true;
            item.UpdatedAt = DateTime.UtcNow;
            item.UpdatedBy = caller.Actor.Name;
            await items.UpdateAsync(item.Id, item, cancellationToken);
            await eventLogger.LogAsync(EntityName, item.Id, $"{item.Code} {item.Definition.Text}", EventAction.Deleted, cancellationToken);
            return Results.NoContent();
        }, A360Actions.Delete);

    private static async Task<Dictionary<string, string[]>> ApplyAsync(
        ChecklistItem item, SaveChecklistItemRequest request, ChecklistItemRepository items, PlatformCaller caller, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        var definition = request.Definition is null ? null : ChecklistItemRules.Normalize(request.Definition);
        if (ChecklistItemRules.Validate(definition) is { Count: > 0 } problems) errors["Definition"] = [.. problems];
        var code = string.IsNullOrWhiteSpace(request.Code) ? null : request.Code.Trim();
        if (code is not null && (code.Length > 30 || !System.Text.RegularExpressions.Regex.IsMatch(code, "^[A-Za-z0-9][A-Za-z0-9_-]*$")))
            errors["Code"] = ["Code is at most 30 letters, digits, '-' or '_'"];
        else if (code is not null && !code.Equals(item.Code, StringComparison.OrdinalIgnoreCase)
                 && await items.CodeTakenAsync(code, caller.ClientId, item.Id, cancellationToken))
            errors["Code"] = [$"Code {code} is already used"];
        var status = request.Status is null ? item.Status ?? ChecklistItemStatus.Active
            : ChecklistItemStatus.All.FirstOrDefault(s => s.Equals(request.Status.Trim(), StringComparison.OrdinalIgnoreCase));
        if (status is null) errors["Status"] = ["Status is Active or Inactive"];
        if (request.Category?.Length > 100) errors["Category"] = ["Category is at most 100 characters"];
        if (errors.Count > 0)
        {
            return errors;
        }

        item.Code = code ?? item.Code;
        item.Category = string.IsNullOrWhiteSpace(request.Category) ? null : request.Category.Trim();
        item.Tags = List(request.Tags);
        item.Modules = List(request.Modules);
        item.Status = status;
        item.Definition = definition!;
        return errors;
    }

    private static List<string> List(List<string>? values) =>
        (values ?? []).Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
}
