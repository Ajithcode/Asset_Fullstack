using MongoDB.Driver;
using A360.Domain.Entities;
using A360.Inventory.Api.Contracts;
using A360.Inventory.Api.Ledger;
using A360.Inventory.Domain.Entities;
using A360.Inventory.Repository.Repositories;
using A360.Repository.Activity;
using static A360.Inventory.Api.Endpoints.EndpointSupport;

namespace A360.Inventory.Api.Endpoints;

/// <summary>
/// Inventory › Item Category: the category list (code, name, description, items, status) and the New / Edit Category
/// panel with its Details, Assigned Items, Attributes and Settings tabs, Category Summary and Linked Information.
/// The Item Master's Categories tab is served by the same handlers.
/// </summary>
public static class ItemCategoryEndpoints
{
    public const string Route = "/api/inventory/item-categories";
    public const string ItemMasterTabRoute = ItemMasterEndpoints.Route + "/categories";
    private const string Entity = "InventoryItemCategory";
    private const string CodePrefix = "CAT-";

    public static IEndpointRouteBuilder MapItemCategoryEndpoints(this IEndpointRouteBuilder routes)
    {
        Map(routes.MapGroup(Route).WithTags("Inventory · Item Category"), "ItemCategory");
        Map(routes.MapGroup(ItemMasterTabRoute).WithTags("Inventory · Item Master · Categories"), "ItemMasterCategory");
        return routes;
    }

    private static void Map(RouteGroupBuilder group, string name)
    {
        group.MapGet("", ListAsync).WithName($"List{name}");
        group.MapGet("/summary", SummaryAsync).WithName($"{name}Summary");
        group.MapGet("/form-options", FormOptionsAsync).WithName($"{name}FormOptions");
        group.MapGet("/{id}", GetAsync).WithName($"Get{name}");
        group.MapPost("", CreateAsync).WithName($"Create{name}");
        group.MapPut("/{id}", UpdateAsync).WithName($"Update{name}");
        group.MapDelete("/{id}", DeleteAsync).WithName($"Delete{name}");
        group.MapGet("/{id}/items", AssignedItemsAsync).WithName($"{name}AssignedItems");
        group.MapGet("/{id}/attributes", AttributesAsync).WithName($"{name}Attributes");
        group.MapPut("/{id}/attributes", SetAttributesAsync).WithName($"Set{name}Attributes");
    }

    // ---------------------------------------------------------------- list

    /// <param name="parentId">Only the children of this category; "none" for top-level categories.</param>
    public static async Task<IResult> ListAsync(
        string? search, string? status, string? parentId, int? page, int? pageSize, ItemMasterLists lists, InventoryActor actor, CancellationToken ct)
    {
        var all = await AllAsync(lists, actor, ct);
        var usage = await lists.UsageByKeyAsync(ItemMasterListKind.Category, actor.ClientId, actor.IsScoped, ct);
        var search_ = Text.Search(search);
        var parent = Text.Clean(parentId);

        var rows = all
            .Where(c => Text.Clean(status) is not { } s || c.Status == RecordStatuses.Of(s))
            .Where(c => parent is null || (Text.Is(parent, "none") || Text.Is(parent, "top") ? c.ParentCategoryId is null : c.ParentCategoryId == parent))
            .Where(c => Text.Matches(search_, c.Code, c.Name, c.Description))
            .Select(c => Response(c, all, usage.GetValueOrDefault(c.Name)))
            .ToList();
        return Results.Ok(Paging.Slice(rows, page, pageSize));
    }

    public static async Task<IResult> SummaryAsync(ItemMasterLists lists, InventoryActor actor, CancellationToken ct)
    {
        var all = await AllAsync(lists, actor, ct);
        var active = all.Count(c => c.Status != RecordStatuses.Inactive);
        return Results.Ok(new ItemCategoryListSummary(all.Count, active, all.Count - active, all.Count(c => c.ParentCategoryId is null)));
    }

    /// <param name="categoryId">The category being edited: it and its sub-categories are left out of the parent list.</param>
    public static async Task<IResult> FormOptionsAsync(string? categoryId, ItemMasterLists lists, InventoryActor actor, CancellationToken ct)
    {
        var all = await AllAsync(lists, actor, ct);
        var excluded = Text.Clean(categoryId) is { } id ? Descendants(id, all).Append(id).ToHashSet() : [];
        var parents = all.Where(c => c.Status != RecordStatuses.Inactive && !excluded.Contains(c.Id))
            .Select(c => new Option(c.Id, PathOf(c, all)))
            .OrderBy(o => o.Label)
            .Prepend(new Option(string.Empty, "-- None (Top Level) --"))
            .ToList();
        var units = await lists.Units.FindAsync(actor.Filter<UnitOfMeasure>() & Builders<UnitOfMeasure>.Filter.Ne(x => x.Status, RecordStatuses.Inactive),
            Builders<UnitOfMeasure>.Sort.Ascending(x => x.SortOrder).Ascending(x => x.Code), cancellationToken: ct);

        return Results.Ok(new ItemCategoryFormOptions(
            CodePrefix,
            parents,
            units.Select(u => u.Code).ToList(),
            ["settings", "zap", "fan", "hard-hat", "flask", "spray-can", "droplet", "filter", "gauge", "wrench", "package"],
            [RecordStatuses.Active, RecordStatuses.Inactive],
            all.Select(c => c.GlAccount).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Order().ToList()));
    }

    // ---------------------------------------------------------------- one category

    public static async Task<IResult> GetAsync(
        string id, ItemMasterLists lists, IInventoryItemRepository items, IStockBalanceRepository balances, InventoryActor actor, CancellationToken ct)
    {
        var all = await AllAsync(lists, actor, ct);
        var category = all.FirstOrDefault(c => c.Id == id);
        if (category is null) return NotFound("Category");
        return Results.Ok(await DetailAsync(category, all, lists, items, balances, actor, ct));
    }

    public static async Task<IResult> CreateAsync(
        SaveItemCategoryRequest request, ItemMasterLists lists, IInventoryItemRepository items, IStockBalanceRepository balances, InventoryActor actor,
        IEventLogger log, CancellationToken ct)
    {
        var errors = request.Validate();
        if (errors.Count > 0) return Invalid(errors);

        var clientId = actor.ClientFor(request.ClientId);
        await lists.EnsureDefaultsAsync(clientId, ct);
        var all = await lists.Categories.FindAsync(Builders<ItemCategory>.Filter.Eq(x => x.ClientId, clientId), cancellationToken: ct);

        var category = new ItemCategory
        {
            Name = request.Name!.Trim(),
            Status = RecordStatuses.Of(request.Status),
            SortOrder = all.Count == 0 ? 1 : all.Max(c => c.SortOrder) + 1,
            ClientId = clientId,
            TenantId = actor.TenantId,
            CreatedBy = actor.UserName,
            CreatedAt = DateTime.UtcNow,
        };
        request.ApplyTo(category);
        category.Code = CodeGiven(request.Code) ?? GeneratedCode(category.Name, all);

        if (await CheckAsync(category, all, lists, ct) is { } problem) return problem;

        try
        {
            await lists.Categories.CreateAsync(category, ct);
        }
        catch (MongoWriteException exception) when (IsDuplicateKey(exception))
        {
            return Problem(409, $"Category '{category.Name}' or code '{category.Code}' already exists.");
        }

        await log.LogAsync(Entity, category.Id, category.Name, EventAction.Created, ct);
        all.Add(category);
        return Results.Created($"{Route}/{category.Id}", await DetailAsync(category, all, lists, items, balances, actor, ct));
    }

    public static async Task<IResult> UpdateAsync(
        string id, SaveItemCategoryRequest request, ItemMasterLists lists, IInventoryItemRepository items, IStockBalanceRepository balances, InventoryActor actor,
        IEventLogger log, CancellationToken ct)
    {
        var errors = request.Validate();
        if (errors.Count > 0) return Invalid(errors);

        var all = await AllAsync(lists, actor, ct);
        var category = all.FirstOrDefault(c => c.Id == id);
        if (category is null) return NotFound("Category");

        var oldName = category.Name;
        category.Name = request.Name!.Trim();
        if (CodeGiven(request.Code) is { } code) category.Code = code;
        if (request.Status is not null) category.Status = RecordStatuses.Of(request.Status);
        request.ApplyTo(category);

        if (await CheckAsync(category, all, lists, ct) is { } problem) return problem;

        category.UpdatedBy = actor.UserName;
        category.UpdatedAt = DateTime.UtcNow;
        try
        {
            await lists.Categories.UpdateAsync(category.Id, category, ct);
        }
        catch (MongoWriteException exception) when (IsDuplicateKey(exception))
        {
            return Problem(409, $"Category '{category.Name}' or code '{category.Code}' already exists.");
        }

        await lists.CascadeAsync(ItemMasterListKind.Category, oldName, category.Name, category.ClientId, ct);
        await log.LogAsync(Entity, category.Id, category.Name, EventAction.Updated, ct);
        return Results.Ok(await DetailAsync(category, all, lists, items, balances, actor, ct));
    }

    public static async Task<IResult> DeleteAsync(string id, ItemMasterLists lists, InventoryActor actor, IEventLogger log, CancellationToken ct)
    {
        var all = await AllAsync(lists, actor, ct);
        var category = all.FirstOrDefault(c => c.Id == id);
        if (category is null) return NotFound("Category");

        var used = await lists.UsageAsync(ItemMasterListKind.Category, category, ct);
        if (used > 0) return Problem(409, $"Category '{category.Name}' has {used} item(s) and cannot be deleted. Move those items first, or set it Inactive.");

        var children = all.Count(c => c.ParentCategoryId == id);
        if (children > 0) return Problem(409, $"Category '{category.Name}' has {children} sub-categor{(children == 1 ? "y" : "ies")}. Move or delete them first.");

        await lists.Categories.DeleteAsync(id, ct);
        await lists.UnlinkCategoryAsync(category.Name, category.ClientId, ct);
        await log.LogAsync(Entity, id, category.Name, EventAction.Deleted, ct);
        return Results.NoContent();
    }

    // ---------------------------------------------------------------- tabs

    /// <summary>Assigned Items tab: the category's items with their stock.</summary>
    public static async Task<IResult> AssignedItemsAsync(
        string id, string? search, string? status, int? page, int? pageSize, ItemMasterLists lists, IInventoryItemRepository items,
        IStockBalanceRepository balances, InventoryActor actor, CancellationToken ct)
    {
        var category = await lists.Categories.GetByIdAsync(id, ct);
        if (!actor.CanSee(category)) return NotFound("Category");

        var stock = await StockByItemAsync(balances, actor, null, ct);
        var search_ = Text.Search(search);
        var rows = (await items.FindAsync(ItemMasterLists.ItemsUsing(ItemMasterListKind.Category, category!.Name, category.ClientId),
                Builders<InventoryItem>.Sort.Ascending(x => x.ItemCode), cancellationToken: ct))
            .Where(i => Text.Matches(search_, i.ItemCode, i.ItemName, i.PartNumber, i.Model))
            .Select(i => ItemMasterResponse.From(i, stock.GetValueOrDefault(i.Id)))
            .Where(r => Text.Clean(status) is not { } s || Text.Is(r.DisplayStatus, s))
            .ToList();
        return Results.Ok(Paging.Slice(rows, page, pageSize));
    }

    /// <summary>Attributes tab: attributes linked to the category, and those that apply to every category.</summary>
    public static async Task<IResult> AttributesAsync(string id, ItemMasterLists lists, InventoryActor actor, CancellationToken ct)
    {
        var category = await lists.Categories.GetByIdAsync(id, ct);
        if (!actor.CanSee(category)) return NotFound("Category");
        return Results.Ok(await AttributesOfAsync(category!, lists, ct));
    }

    /// <summary>
    /// Sets which attributes are linked to the category. Attributes that apply to every category stay as they are
    /// (they already apply); others gain or lose this category.
    /// </summary>
    public static async Task<IResult> SetAttributesAsync(string id, SetCategoryAttributesRequest request, ItemMasterLists lists, InventoryActor actor,
        IEventLogger log, CancellationToken ct)
    {
        var category = await lists.Categories.GetByIdAsync(id, ct);
        if (!actor.CanSee(category)) return NotFound("Category");

        var wanted = (request.AttributeIds ?? []).Select(Text.Clean).OfType<string>().ToHashSet();
        var definitions = await lists.Attributes.FindAsync(Builders<ItemAttributeDefinition>.Filter.Eq(x => x.ClientId, category!.ClientId), cancellationToken: ct);
        var unknown = wanted.Except(definitions.Select(d => d.Id)).ToList();
        if (unknown.Count > 0) return Problem(400, $"Attribute(s) not found: {string.Join(", ", unknown)}.");

        foreach (var definition in definitions.Where(d => d.Categories.Count > 0))
        {
            var linked = definition.Categories.Any(c => Text.Is(c, category.Name));
            if (wanted.Contains(definition.Id) == linked) continue;

            if (linked) definition.Categories.RemoveAll(c => Text.Is(c, category.Name));
            else definition.Categories.Add(category.Name);

            if (definition.Categories.Count == 0)
            {
                // Removing the last category would make the attribute apply everywhere: switch it off instead.
                definition.Status = RecordStatuses.Inactive;
                definition.Categories.Add(category.Name);
            }

            definition.UpdatedBy = actor.UserName;
            definition.UpdatedAt = DateTime.UtcNow;
            await lists.Attributes.UpdateAsync(definition.Id, definition, ct);
        }

        await log.LogDetailedAsync(Entity, category.Id, category.Name, EventAction.Updated, $"Attributes: {wanted.Count} linked", ct);
        return Results.Ok(await AttributesOfAsync(category, lists, ct));
    }

    // ---------------------------------------------------------------- helpers

    private static async Task<List<ItemCategory>> AllAsync(ItemMasterLists lists, InventoryActor actor, CancellationToken ct)
    {
        await lists.EnsureDefaultsAsync(actor.ClientId, ct);
        return await lists.Categories.FindAsync(actor.Filter<ItemCategory>(),
            Builders<ItemCategory>.Sort.Ascending(x => x.SortOrder).Ascending(x => x.Name), cancellationToken: ct);
    }

    private static ItemCategoryResponse Response(ItemCategory c, IReadOnlyList<ItemCategory> all, long itemCount) =>
        ItemCategoryResponse.From(c, itemCount, Ancestors(c, all), all.Count(x => x.ParentCategoryId == c.Id));

    /// <summary>The parent chain, nearest first (stops at a loop or a missing parent).</summary>
    private static List<ItemCategory> Ancestors(ItemCategory c, IReadOnlyList<ItemCategory> all)
    {
        var chain = new List<ItemCategory>();
        var next = c.ParentCategoryId;
        while (next is not null && chain.Count < 20 && all.FirstOrDefault(x => x.Id == next) is { } parent && parent.Id != c.Id)
        {
            chain.Add(parent);
            next = parent.ParentCategoryId;
        }

        return chain;
    }

    private static string PathOf(ItemCategory c, IReadOnlyList<ItemCategory> all) =>
        string.Join(" › ", Ancestors(c, all).AsEnumerable().Reverse().Select(a => a.Name).Append(c.Name));

    private static IEnumerable<string> Descendants(string id, IReadOnlyList<ItemCategory> all)
    {
        var found = new HashSet<string>();
        var queue = new Queue<string>([id]);
        while (queue.Count > 0)
        {
            foreach (var child in all.Where(c => c.ParentCategoryId == queue.Peek() && found.Add(c.Id))) queue.Enqueue(child.Id);
            queue.Dequeue();
        }

        return found;
    }

    /// <summary>Parent, default unit and uniqueness checks shared by create and update.</summary>
    private static async Task<IResult?> CheckAsync(ItemCategory category, IReadOnlyList<ItemCategory> all, ItemMasterLists lists, CancellationToken ct)
    {
        if (category.ParentCategoryId is { } parentId)
        {
            var parent = all.FirstOrDefault(c => c.Id == parentId);
            if (parent is null) return Problem(400, "Parent category not found.");
            if (parentId == category.Id || (category.Id is not null && Descendants(category.Id, all).Contains(parentId)))
            {
                return Problem(400, "A category cannot sit under itself or one of its sub-categories.");
            }
        }

        if (category.DefaultUom is { } uom)
        {
            var unit = await ItemMasterLists.MatchAsync(lists.Units, category.ClientId, uom, byCode: true, ct);
            if (unit is null) return Problem(400, $"Default UoM '{uom}' is not in the Units of Measure list.");
            category.DefaultUom = unit.Code;
        }

        var others = all.Where(c => c.Id != category.Id).ToList();
        if (others.Any(c => Text.Is(c.Name, category.Name))) return Problem(409, $"Category '{category.Name}' already exists.");
        if (others.Any(c => Text.Is(c.Code, category.Code))) return Problem(409, $"Category code '{category.Code}' already exists.");
        return null;
    }

    private static string? CodeGiven(string? code) =>
        Text.Clean(code) is { } c && !Text.Is(c, CodePrefix) && !Text.Is(c, CodePrefix.TrimEnd('-')) ? c.ToUpperInvariant() : null;

    /// <summary>
    /// CAT- and an abbreviation of the name: the part in brackets (Safety (PPE) → PPE), a short all-capitals name as it
    /// is (HVAC), else its first three letters (Mechanical → MEC); made unique with -2, -3 ….
    /// </summary>
    public static string GeneratedCode(string name, IReadOnlyList<ItemCategory> existing)
    {
        var bracket = System.Text.RegularExpressions.Regex.Match(name, @"\(([^)]+)\)");
        var letters = (string s) => new string(s.Where(char.IsLetterOrDigit).ToArray());
        var stem = bracket.Success && letters(bracket.Groups[1].Value).Length > 0
            ? letters(bracket.Groups[1].Value)
            : name.Trim() is var n && letters(n).Length is > 0 and <= 4 && letters(n) == letters(n).ToUpperInvariant()
                ? letters(n)
                : letters(name.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "CAT");
        stem = stem.ToUpperInvariant();
        if (stem.Length > 4 && !(bracket.Success)) stem = stem[..3];
        if (stem.Length == 0) stem = "GEN";

        var code = CodePrefix + stem;
        for (var i = 2; existing.Any(c => Text.Is(c.Code, code)); i++) code = $"{CodePrefix}{stem}-{i}";
        return code;
    }

    private static async Task<List<CategoryAttributeResponse>> AttributesOfAsync(ItemCategory category, ItemMasterLists lists, CancellationToken ct)
    {
        var definitions = await lists.Attributes.FindAsync(Builders<ItemAttributeDefinition>.Filter.Eq(x => x.ClientId, category.ClientId),
            Builders<ItemAttributeDefinition>.Sort.Ascending(x => x.SortOrder).Ascending(x => x.Name), cancellationToken: ct);
        return definitions
            .Where(d => d.Categories.Count == 0 || d.Categories.Any(c => Text.Is(c, category.Name)))
            .Select(d => new CategoryAttributeResponse(d.Id, d.Code, d.Name, d.DataType, d.Unit, d.Options, d.IsRequired, d.Categories.Count == 0,
                d.Status ?? RecordStatuses.Active))
            .ToList();
    }

    private static async Task<ItemCategoryDetailResponse> DetailAsync(ItemCategory category, IReadOnlyList<ItemCategory> all, ItemMasterLists lists,
        IInventoryItemRepository items, IStockBalanceRepository balances, InventoryActor actor, CancellationToken ct)
    {
        var members = await items.FindAsync(ItemMasterLists.ItemsUsing(ItemMasterListKind.Category, category.Name, category.ClientId), cancellationToken: ct);
        var stock = await StockByItemAsync(balances, actor, null, ct);
        var active = members.Where(i => i.Status != RecordStatuses.Inactive).ToList();
        var onHand = (InventoryItem i) => stock.GetValueOrDefault(i.Id)?.OnHand ?? 0;

        var summary = new CategorySummary(
            members.Count,
            active.Count,
            members.Count - active.Count,
            active.Count(i => onHand(i) <= 0 || (i.MinimumStock > 0 && onHand(i) < i.MinimumStock)),
            active.Count(i => StockLevels.Of(i, onHand(i)) is StockLevels.LowStock or StockLevels.OutOfStock),
            Math.Round(members.Sum(i => stock.GetValueOrDefault(i.Id)?.Value ?? 0), 2));

        var attributes = await lists.Attributes.CountAsync(Builders<ItemAttributeDefinition>.Filter.Eq(x => x.ClientId, category.ClientId)
            & Builders<ItemAttributeDefinition>.Filter.AnyEq(x => x.Categories, category.Name), ct);
        var links = new CategoryLinks(
            members.Select(i => i.ItemGroup).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Count(),
            (int)attributes,
            category.DefaultUom ?? "Nos",
            category.GlAccount,
            all.Count(c => c.ParentCategoryId == category.Id));

        return new ItemCategoryDetailResponse(Response(category, all, members.Count), summary, links);
    }
}
