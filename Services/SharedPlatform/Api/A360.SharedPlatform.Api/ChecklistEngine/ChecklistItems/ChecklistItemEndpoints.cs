using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;

namespace A360.SharedPlatform.Api.ChecklistEngine.ChecklistItems;

/// <summary>The "Input Configuration" block of the New Checklist Item form; only the fields of the item type are used.</summary>
/// <param name="DataType">Numeric: Number or Integer.</param>
/// <param name="Options">Single Select: the dropdown values.</param>
/// <param name="PassOptions">Single Select: the values that pass (empty = any).</param>
/// <param name="ExpectedValue">Yes / No: the passing answer.</param>
/// <param name="MaxLength">Text: longest answer.</param>
/// <param name="FileTypes">Attachment: Image, PDF, Document.</param>
public sealed record ChecklistInputConfiguration(
    string? DataType = null, decimal? MinValue = null, decimal? MaxValue = null, string? Unit = null, List<string>? Options = null,
    List<string>? PassOptions = null, string? ExpectedValue = null, int? MaxLength = null, bool? Multiline = null, List<string>? FileTypes = null);

/// <summary>
/// A library item. The screen sends the flat fields (Name, ItemType, Mandatory, Active, Description, InputConfiguration);
/// <see cref="Definition"/> is the full form (scoring weight, critical, failure action …). Flat fields win over it.
/// On update, fields left out keep their value.
/// </summary>
/// <param name="Code">Empty: the next ITM- number.</param>
/// <param name="ItemType">Yes / No, Pass / Fail, Numeric, Single Select, Text, Date, Photo, Attachment, Signature (or a response type).</param>
/// <param name="Description">Shown to the person filling in the checklist (the definition's help text).</param>
public sealed record SaveChecklistItemRequest(
    string? Code, string? Category, List<string>? Tags, List<string>? Modules, string? Status, ChecklistItemDefinition? Definition,
    string? Name = null, string? ItemType = null, bool? Mandatory = null, bool? Active = null, string? Description = null,
    ChecklistInputConfiguration? InputConfiguration = null);

public sealed record ChecklistItemResponse(
    string Id, string Code, string? Category, IReadOnlyList<string> Tags, IReadOnlyList<string> Modules, string Status,
    ChecklistItemDefinition Definition, int Revision, IReadOnlyList<string>? UsedInTemplates, DateTime? UpdatedAt, string? UpdatedBy,
    string Name, string ItemType, bool Mandatory, bool Active, string InputType, int UsedIn)
{
    public static ChecklistItemResponse From(ChecklistItem i, IReadOnlyList<string>? usedIn = null, int? usedInCount = null) => new(
        i.Id, i.Code, i.Category, i.Tags, i.Modules, i.Status ?? ChecklistItemStatus.Active, i.Definition, i.Revision, usedIn, i.UpdatedAt, i.UpdatedBy,
        i.Definition.Text, ChecklistItemTypes.NameOf(i.Definition.ResponseType), i.Definition.Required, (i.Status ?? ChecklistItemStatus.Active) == ChecklistItemStatus.Active,
        ChecklistItemRules.InputTypeLabel(i.Definition), usedInCount ?? usedIn?.Count ?? 0);
}

public sealed record ChecklistItemPage(IReadOnlyList<ChecklistItemResponse> Items, long Total, int Page, int PageSize);

/// <param name="VariableItems">Items whose answer is a value entered (Numeric, Text, Date).</param>
/// <param name="UsedInTemplates">Items used in at least one template.</param>
public sealed record ChecklistItemSummary(
    int TotalItems, int Active, int Inactive, int Mandatory, int VariableItems, int UsedInTemplates, IReadOnlyDictionary<string, int> ByType);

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
        group.MapGet("/options", OptionsAsync).WithName("GetChecklistItemOptions");
        group.MapGet("/summary", SummaryAsync).WithName("GetChecklistItemSummary");
        group.MapGet("/next-code", NextCodeAsync).WithName("GetNextChecklistItemCode");
        group.MapGet("/{id}", GetAsync).WithName("GetChecklistItem");
        group.MapPost("", CreateAsync).WithName("CreateChecklistItem");
        group.MapPut("/{id}", UpdateAsync).WithName("UpdateChecklistItem");
        group.MapDelete("/{id}", DeleteAsync).WithName("DeleteChecklistItem");
        return group;
    }

    private static Task<IResult> OptionsAsync(
        HttpContext context, ChecklistCategoryRepository categories, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller => Results.Ok(new
        {
            ItemTypes = ChecklistItemTypes.All.Select(t => new { t.Name, t.ResponseType, Variable = ChecklistItemTypes.IsVariable(t.ResponseType) }),
            ResponseTypes = ChecklistResponseTypes.All,
            DataTypes = ChecklistDataTypes.All,
            FileTypes = ChecklistFileTypes.All,
            FailureActions = ChecklistFailureActions.All,
            Statuses = ChecklistItemStatus.All,
            YesNoExpectedValues = new[] { "Yes", "No" },
            Categories = (await categories.SearchAsync(caller.ClientId, ChecklistCategoryStatus.Active, null, cancellationToken)).Select(c => c.Name)
        }));

    /// <param name="itemType">Screen name ("Single Select") or response type ("Choice"); responseType is the older name of the filter.</param>
    /// <param name="page">Given: one page (with the total) instead of the whole list.</param>
    private static Task<IResult> SearchAsync(
        string? category, string? responseType, string? itemType, string? status, string? module, string? tag, bool? mandatory, string? search, int? limit,
        int? page, int? pageSize, HttpContext context, ChecklistItemRepository items, ChecklistTemplateRepository templates, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var type = itemType ?? responseType;
            var resolvedType = type is null ? null : ChecklistItemTypes.ResponseTypeOf(type) ?? type;
            var query = new ChecklistItemQuery(caller.ClientId, category, resolvedType, status, module, tag, search, limit ?? 500, mandatory);
            var usage = await templates.ItemUsageAsync(caller.ClientId, cancellationToken);
            ChecklistItemResponse Response(ChecklistItem i) => ChecklistItemResponse.From(i, usedInCount: usage.GetValueOrDefault(i.Id));
            if (page is null)
            {
                return Results.Ok((await items.SearchAsync(query, cancellationToken)).Select(Response));
            }

            var number = Math.Max(1, page.Value);
            var size = Math.Clamp(pageSize ?? 10, 1, 200);
            var (found, total) = await items.PageAsync(query, number, size, cancellationToken);
            return Results.Ok(new ChecklistItemPage(found.Select(Response).ToList(), total, number, size));
        });

    private static Task<IResult> SummaryAsync(
        HttpContext context, ChecklistItemRepository items, ChecklistTemplateRepository templates, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var all = await items.AllVisibleAsync(caller.ClientId, cancellationToken);
            var usage = await templates.ItemUsageAsync(caller.ClientId, cancellationToken);
            var active = all.Count(i => (i.Status ?? ChecklistItemStatus.Active) == ChecklistItemStatus.Active);
            return Results.Ok(new ChecklistItemSummary(
                all.Count, active, all.Count - active, all.Count(i => i.Definition.Required), all.Count(i => ChecklistItemTypes.IsVariable(i.Definition.ResponseType)),
                all.Count(i => usage.ContainsKey(i.Id)),
                all.GroupBy(i => ChecklistItemTypes.NameOf(i.Definition.ResponseType)).ToDictionary(g => g.Key, g => g.Count())));
        });

    private static Task<IResult> NextCodeAsync(
        HttpContext context, ChecklistNumbers numbers, ICurrentUserAccessor currentUser, ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            Results.Ok(new { Code = await numbers.NextItemCodeAsync(caller.ClientId, cancellationToken) }));

    private static Task<IResult> GetAsync(
        string id, HttpContext context, ChecklistItemRepository items, ChecklistTemplateRepository templates, ICurrentUserAccessor currentUser,
        ICallerAccessProvider access, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
            await items.GetVisibleAsync(id, caller.ClientId, cancellationToken) is { } item
                ? Results.Ok(ChecklistItemResponse.From(item, await templates.CodesUsingItemAsync(item.Id, cancellationToken)))
                : Results.NotFound());

    private static Task<IResult> CreateAsync(
        SaveChecklistItemRequest request, HttpContext context, ChecklistItemRepository items, ChecklistCategoryRepository categories, ChecklistNumbers numbers,
        ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            var now = DateTime.UtcNow;
            var item = new ChecklistItem
            {
                ClientId = caller.ClientId, TenantId = caller.TenantId, CreatedAt = now, CreatedBy = caller.Actor.Name, UpdatedAt = now, UpdatedBy = caller.Actor.Name
            };
            if (await ApplyAsync(item, request, true, items, categories, caller, cancellationToken) is { Count: > 0 } errors)
            {
                return Results.ValidationProblem(errors);
            }

            item.Code ??= await numbers.ItemAsync(caller.ClientId, cancellationToken);
            item = await items.CreateAsync(item, cancellationToken);
            await eventLogger.LogAsync(EntityName, item.Id, $"{item.Code} {item.Definition.Text}", EventAction.Created, cancellationToken);
            return Results.Created($"/api/checklist-engine/items/{item.Id}", ChecklistItemResponse.From(item));
        }, A360Actions.Create);

    private static Task<IResult> UpdateAsync(
        string id, SaveChecklistItemRequest request, HttpContext context, ChecklistItemRepository items, ChecklistCategoryRepository categories,
        ChecklistTemplateRepository templates, ICurrentUserAccessor currentUser, ICallerAccessProvider access, IEventLogger eventLogger,
        CancellationToken cancellationToken) =>
        PlatformAccess.RunAsync(context, currentUser, access, cancellationToken, async caller =>
        {
            if (await items.GetVisibleAsync(id, caller.ClientId, cancellationToken) is not { } item || (item.ClientId != caller.ClientId && !caller.Actor.FullAccess))
            {
                return Results.NotFound();
            }

            if (await ApplyAsync(item, request, false, items, categories, caller, cancellationToken) is { Count: > 0 } errors)
            {
                return Results.ValidationProblem(errors);
            }

            item.Revision++;
            item.UpdatedAt = DateTime.UtcNow;
            item.UpdatedBy = caller.Actor.Name;
            await items.UpdateAsync(item.Id, item, cancellationToken);
            await eventLogger.LogAsync(EntityName, item.Id, $"{item.Code} {item.Definition.Text}", EventAction.Updated, cancellationToken);
            return Results.Ok(ChecklistItemResponse.From(item, await templates.CodesUsingItemAsync(item.Id, cancellationToken)));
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

    public static async Task<Dictionary<string, string[]>> ApplyAsync(
        ChecklistItem item, SaveChecklistItemRequest request, bool isNew, ChecklistItemRepository items, ChecklistCategoryRepository categories,
        PlatformCaller caller, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        var definition = Compose(request, isNew ? null : item.Definition, errors);
        if (definition is not null) ChecklistItemRules.Normalize(definition);
        if (ChecklistItemRules.Validate(definition) is { Count: > 0 } problems)
            errors["Definition"] = [.. problems.Select(p => p.Replace("Text is required", "Item Name is required"))];

        var code = string.IsNullOrWhiteSpace(request.Code) ? null : request.Code.Trim();
        if (code is not null && (code.Length > 30 || !System.Text.RegularExpressions.Regex.IsMatch(code, "^[A-Za-z0-9][A-Za-z0-9_-]*$")))
            errors["Code"] = ["Code is at most 30 letters, digits, '-' or '_'"];
        else if (code is not null && !code.Equals(item.Code, StringComparison.OrdinalIgnoreCase)
                 && await items.CodeTakenAsync(code, caller.ClientId, item.Id, cancellationToken))
            errors["Code"] = [$"Code {code} is already used"];

        var requested = request.Status ?? (request.Active is { } active ? active ? ChecklistItemStatus.Active : ChecklistItemStatus.Inactive : null);
        var status = requested is null ? item.Status ?? ChecklistItemStatus.Active
            : ChecklistItemStatus.All.FirstOrDefault(s => s.Equals(requested.Trim(), StringComparison.OrdinalIgnoreCase));
        if (status is null) errors["Status"] = ["Status is Active or Inactive"];

        var category = request.Category is null && !isNew
            ? item.Category
            : await ChecklistCategoryRules.ResolveAsync(request.Category, item.Category, isNew, categories, caller.ClientId, errors, cancellationToken);
        if (errors.Count > 0)
        {
            return errors;
        }

        item.Code = code ?? item.Code;
        item.Category = category;
        item.Tags = request.Tags is null && !isNew ? item.Tags : List(request.Tags);
        item.Modules = request.Modules is null && !isNew ? item.Modules : List(request.Modules);
        item.Status = status;
        item.Definition = definition!;
        return errors;
    }

    /// <summary>The definition from the request: <see cref="SaveChecklistItemRequest.Definition"/> (or the current one), with the flat screen fields on top.</summary>
    private static ChecklistItemDefinition? Compose(SaveChecklistItemRequest request, ChecklistItemDefinition? current, Dictionary<string, string[]> errors)
    {
        var flat = request.Name is not null || request.ItemType is not null || request.Mandatory is not null || request.Description is not null
                   || request.InputConfiguration is not null;
        if (!flat)
        {
            return request.Definition ?? current;
        }

        var definition = request.Definition ?? (current is null ? new ChecklistItemDefinition { Text = null! } : ChecklistTemplateContentRules.Copy(current));
        if (request.Name is not null) definition.Text = request.Name;
        if (request.ItemType is not null)
        {
            if (ChecklistItemTypes.ResponseTypeOf(request.ItemType) is { } type) definition.ResponseType = type;
            else errors["ItemType"] = [$"Item type must be one of {string.Join(", ", ChecklistItemTypes.All.Select(t => t.Name))}"];
        }

        if (request.Mandatory is { } mandatory) definition.Required = mandatory;
        if (request.Description is not null) definition.HelpText = request.Description;
        if (request.InputConfiguration is { } input)
        {
            definition.DataType = input.DataType ?? definition.DataType;
            definition.MinValue = input.MinValue;
            definition.MaxValue = input.MaxValue;
            definition.Unit = input.Unit;
            if (input.Options is not null) definition.Options = input.Options;
            if (input.PassOptions is not null) definition.PassOptions = input.PassOptions;
            definition.ExpectedValue = input.ExpectedValue ?? definition.ExpectedValue;
            definition.MaxLength = input.MaxLength;
            if (input.Multiline is { } multiline) definition.Multiline = multiline;
            if (input.FileTypes is not null) definition.FileTypes = input.FileTypes;
        }

        // A pass / fail rule that no longer fits the new type would only produce an error; drop it.
        if (!ChecklistResponseTypes.CanFail(definition.ResponseType))
        {
            definition.Critical = false;
            definition.FailureAction = ChecklistFailureActions.None;
        }

        return definition;
    }

    private static List<string> List(List<string>? values) =>
        (values ?? []).Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
}
