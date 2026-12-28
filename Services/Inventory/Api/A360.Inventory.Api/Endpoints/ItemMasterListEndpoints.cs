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
/// The Item Master's tabs besides Items: Categories, Units of Measure, Attributes and Item Groups. Each tab has the same
/// list / get / create / update / delete routes; every row carries how many items use it.
/// </summary>
public static class ItemMasterListEndpoints
{
    public static IEndpointRouteBuilder MapItemMasterListEndpoints(this IEndpointRouteBuilder routes)
    {
        var root = routes.MapGroup(ItemMasterEndpoints.Route);

        root.MapGet("/tabs", TabCountsAsync).WithTags("Inventory · Item Master").WithName("ItemMasterTabCounts");
        root.MapGet("/lists/form-options", ListFormOptionsAsync).WithTags("Inventory · Item Master").WithName("ItemMasterListFormOptions");

        // Categories: the Item Category submodule's handlers (ItemCategoryEndpoints) serve the Categories tab too.
        MapList<UnitOfMeasure, SaveUnitOfMeasureRequest, UnitOfMeasureResponse>(root, "units", "Units of Measure", ItemMasterListKind.Uom, UnitOfMeasureResponse.From);
        MapList<ItemAttributeDefinition, SaveItemAttributeRequest, ItemAttributeResponse>(root, "attributes", "Attributes", ItemMasterListKind.Attribute, ItemAttributeResponse.From);
        MapList<ItemGroup, SaveItemGroupRequest, ItemGroupResponse>(root, "item-groups", "Item Groups", ItemMasterListKind.ItemGroup, ItemGroupResponse.From);

        return routes;
    }

    private static void MapList<T, TRequest, TResponse>(RouteGroupBuilder root, string path, string tab, ItemMasterListKind kind, Func<T, long, TResponse> map)
        where T : ItemMasterListEntry, new()
        where TRequest : ISaveListEntry<T>
    {
        var group = root.MapGroup($"/{path}").WithTags($"Inventory · Item Master · {tab}");
        var name = tab.Replace(" ", string.Empty);

        group.MapGet("", (string? search, string? status, int? page, int? pageSize, IItemMasterListRepository<T> repository, ItemMasterLists lists,
                InventoryActor actor, CancellationToken ct) => ListAsync(kind, search, status, page, pageSize, repository, lists, actor, map, ct))
            .WithName($"ListItemMaster{name}");

        group.MapGet("/{id}", (string id, IItemMasterListRepository<T> repository, ItemMasterLists lists, InventoryActor actor, CancellationToken ct) =>
                GetAsync(kind, id, repository, lists, actor, map, ct))
            .WithName($"GetItemMaster{name}");

        group.MapPost("", (TRequest request, IItemMasterListRepository<T> repository, ItemMasterLists lists, InventoryActor actor, IEventLogger log,
                CancellationToken ct) => CreateAsync(kind, request, repository, lists, actor, log, map, ct))
            .WithName($"CreateItemMaster{name}");

        group.MapPut("/{id}", (string id, TRequest request, IItemMasterListRepository<T> repository, ItemMasterLists lists, InventoryActor actor, IEventLogger log,
                CancellationToken ct) => UpdateAsync(kind, id, request, repository, lists, actor, log, map, ct))
            .WithName($"UpdateItemMaster{name}");

        group.MapDelete("/{id}", (string id, IItemMasterListRepository<T> repository, ItemMasterLists lists, InventoryActor actor, IEventLogger log,
                CancellationToken ct) => DeleteAsync(kind, id, repository, lists, actor, log, ct))
            .WithName($"DeleteItemMaster{name}");
    }

    // ---------------------------------------------------------------- handlers (shared by the four tabs)

    public static async Task<IResult> ListAsync<T, TResponse>(
        ItemMasterListKind kind, string? search, string? status, int? page, int? pageSize,
        IItemMasterListRepository<T> repository, ItemMasterLists lists, InventoryActor actor, Func<T, long, TResponse> map, CancellationToken ct)
        where T : ItemMasterListEntry
    {
        await lists.EnsureDefaultsAsync(actor.ClientId, ct);

        var filter = actor.Filter<T>();
        if (Text.Clean(status) is { } s) filter &= Builders<T>.Filter.Eq(x => x.Status, RecordStatuses.Of(s));
        var search_ = Text.Search(search);
        var usage = await lists.UsageByKeyAsync(kind, actor.ClientId, actor.IsScoped, ct);

        var rows = (await repository.FindAsync(filter, Builders<T>.Sort.Ascending(x => x.SortOrder).Ascending(x => x.Name), cancellationToken: ct))
            .Where(e => Text.Matches(search_, e.Code, e.Name, e.Description))
            .Select(e => map(e, usage.GetValueOrDefault(ItemMasterLists.KeyOf(kind, e))))
            .ToList();
        return Results.Ok(Paging.Slice(rows, page, pageSize));
    }

    public static async Task<IResult> GetAsync<T, TResponse>(
        ItemMasterListKind kind, string id, IItemMasterListRepository<T> repository, ItemMasterLists lists, InventoryActor actor, Func<T, long, TResponse> map,
        CancellationToken ct)
        where T : ItemMasterListEntry
    {
        var entry = await repository.GetByIdAsync(id, ct);
        if (!actor.CanSee(entry)) return NotFound(Label(kind));
        return Results.Ok(map(entry!, await lists.UsageAsync(kind, entry!, ct)));
    }

    public static async Task<IResult> CreateAsync<T, TRequest, TResponse>(
        ItemMasterListKind kind, TRequest request, IItemMasterListRepository<T> repository, ItemMasterLists lists, InventoryActor actor, IEventLogger log,
        Func<T, long, TResponse> map, CancellationToken ct)
        where T : ItemMasterListEntry, new()
        where TRequest : ISaveListEntry<T>
    {
        var errors = request.Validate();
        if (errors.Count > 0) return Invalid(errors);

        var clientId = actor.ClientFor(request.ClientId);
        await lists.EnsureDefaultsAsync(clientId, ct);

        var entry = new T
        {
            Name = request.Name!.Trim(),
            Status = RecordStatuses.Of(request.Status),
            ClientId = clientId,
            TenantId = actor.TenantId,
            CreatedBy = actor.UserName,
            CreatedAt = DateTime.UtcNow,
        };
        entry.Code = Text.Clean(request.Code) is { } code ? CodeOf(kind, code) : await GeneratedCodeAsync(repository, clientId, entry.Name, ct);
        if (entry.SortOrder == 0)
        {
            entry.SortOrder = (int)await repository.CountAsync(Builders<T>.Filter.Eq(x => x.ClientId, clientId), ct) + 1;
        }

        request.ApplyTo(entry);

        if (await ClashAsync(kind, repository, entry, null, ct) is { } clash) return clash;

        try
        {
            await repository.CreateAsync(entry, ct);
        }
        catch (MongoWriteException exception) when (IsDuplicateKey(exception))
        {
            return Problem(409, $"{Label(kind)} '{entry.Name}' or code '{entry.Code}' already exists.");
        }

        await log.LogAsync(EntityOf(kind), entry.Id, entry.Name, EventAction.Created, ct);
        return Results.Created($"{ItemMasterEndpoints.Route}/{PathOf(kind)}/{entry.Id}", map(entry, 0));
    }

    public static async Task<IResult> UpdateAsync<T, TRequest, TResponse>(
        ItemMasterListKind kind, string id, TRequest request, IItemMasterListRepository<T> repository, ItemMasterLists lists, InventoryActor actor,
        IEventLogger log, Func<T, long, TResponse> map, CancellationToken ct)
        where T : ItemMasterListEntry
        where TRequest : ISaveListEntry<T>
    {
        var errors = request.Validate();
        if (errors.Count > 0) return Invalid(errors);

        var entry = await repository.GetByIdAsync(id, ct);
        if (!actor.CanSee(entry)) return NotFound(Label(kind));

        var oldKey = ItemMasterLists.KeyOf(kind, entry!);
        var used = await lists.UsageAsync(kind, entry!, ct);

        entry!.Name = request.Name!.Trim();
        if (Text.Clean(request.Code) is { } code) entry.Code = CodeOf(kind, code);
        if (request.Status is not null) entry.Status = RecordStatuses.Of(request.Status);
        request.ApplyTo(entry);

        var newKey = ItemMasterLists.KeyOf(kind, entry);
        if (kind == ItemMasterListKind.Uom && used > 0 && !string.Equals(oldKey, newKey, StringComparison.Ordinal))
        {
            // Quantities already in stock were counted in this unit.
            return Problem(409, $"Unit '{oldKey}' is used by {used} item(s); its code cannot change. Edit the name instead, or add a new unit.");
        }

        if (await ClashAsync(kind, repository, entry, entry.Id, ct) is { } clash) return clash;

        entry.UpdatedBy = actor.UserName;
        entry.UpdatedAt = DateTime.UtcNow;
        try
        {
            await repository.UpdateAsync(entry.Id, entry, ct);
        }
        catch (MongoWriteException exception) when (IsDuplicateKey(exception))
        {
            return Problem(409, $"{Label(kind)} '{entry.Name}' or code '{entry.Code}' already exists.");
        }

        await lists.CascadeAsync(kind, oldKey, newKey, entry.ClientId, ct);
        await log.LogAsync(EntityOf(kind), entry.Id, entry.Name, EventAction.Updated, ct);
        return Results.Ok(map(entry, used));
    }

    public static async Task<IResult> DeleteAsync<T>(
        ItemMasterListKind kind, string id, IItemMasterListRepository<T> repository, ItemMasterLists lists, InventoryActor actor, IEventLogger log,
        CancellationToken ct)
        where T : ItemMasterListEntry
    {
        var entry = await repository.GetByIdAsync(id, ct);
        if (!actor.CanSee(entry)) return NotFound(Label(kind));

        var used = await lists.UsageAsync(kind, entry!, ct);
        if (used > 0)
        {
            return Problem(409, $"{Label(kind)} '{entry!.Name}' is used by {used} item(s) and cannot be deleted. Move those items first, or set it Inactive.");
        }

        await repository.DeleteAsync(id, ct);
        await log.LogAsync(EntityOf(kind), id, entry!.Name, EventAction.Deleted, ct);
        return Results.NoContent();
    }

    public static async Task<IResult> TabCountsAsync(IInventoryItemRepository items, ItemMasterLists lists, InventoryActor actor, CancellationToken ct)
    {
        await lists.EnsureDefaultsAsync(actor.ClientId, ct);
        return Results.Ok(new ItemMasterTabCounts(
            await items.CountAsync(ItemMasterEndpoints.ItemsOf(actor), ct),
            await lists.Categories.CountAsync(actor.Filter<ItemCategory>(), ct),
            await lists.Units.CountAsync(actor.Filter<UnitOfMeasure>(), ct),
            await lists.Attributes.CountAsync(actor.Filter<ItemAttributeDefinition>(), ct),
            await lists.Groups.CountAsync(actor.Filter<ItemGroup>(), ct)));
    }

    public static async Task<IResult> ListFormOptionsAsync(ItemMasterLists lists, InventoryActor actor, CancellationToken ct)
    {
        await lists.EnsureDefaultsAsync(actor.ClientId, ct);
        var categories = await lists.Categories.FindAsync(actor.Filter<ItemCategory>() & Builders<ItemCategory>.Filter.Ne(x => x.Status, RecordStatuses.Inactive),
            Builders<ItemCategory>.Sort.Ascending(x => x.SortOrder).Ascending(x => x.Name), cancellationToken: ct);
        return Results.Ok(new ListEntryFormOptions([RecordStatuses.Active, RecordStatuses.Inactive], ItemMasterDefaults.UomTypes, AttributeDataTypes.All,
            categories.Select(c => c.Name).ToList(), ["settings", "zap", "droplet", "filter", "hard-hat", "gauge", "wrench", "flask", "package"]));
    }

    // ---------------------------------------------------------------- helpers

    /// <summary>Unit codes keep their case (Nos, Ltr); other codes are upper case.</summary>
    private static string CodeOf(ItemMasterListKind kind, string code) => kind == ItemMasterListKind.Uom ? code.Trim() : code.Trim().ToUpperInvariant();

    /// <summary>A code from the name (Mechanical → MECHANICAL, Ball Bearings → BALL-BEARINGS), made unique.</summary>
    internal static async Task<string> GeneratedCodeAsync<T>(IItemMasterListRepository<T> repository, string? clientId, string name, CancellationToken ct)
        where T : ItemMasterListEntry
    {
        var words = System.Text.RegularExpressions.Regex.Split(name.ToUpperInvariant(), "[^A-Z0-9]+").Where(w => w.Length > 0);
        var stem = string.Join("-", words);
        stem = stem.Length == 0 ? "ENTRY" : stem[..Math.Min(stem.Length, 24)].TrimEnd('-');

        var candidate = stem;
        for (var n = 2; await repository.CountAsync(Builders<T>.Filter.Eq(x => x.ClientId, clientId) & Builders<T>.Filter.Eq(x => x.Code, candidate), ct) > 0; n++)
        {
            candidate = $"{stem}-{n}";
        }

        return candidate;
    }

    /// <summary>Code and name are unique per client, ignoring case.</summary>
    private static async Task<IResult?> ClashAsync<T>(ItemMasterListKind kind, IItemMasterListRepository<T> repository, T entry, string? exceptId, CancellationToken ct)
        where T : ItemMasterListEntry
    {
        var f = Builders<T>.Filter;
        var scope = f.Eq(x => x.ClientId, entry.ClientId);
        if (exceptId is not null) scope &= f.Ne(x => x.Id, exceptId);

        if (await repository.CountAsync(scope & f.Regex(x => x.Name, Exact(entry.Name)), ct) > 0) return Problem(409, $"{Label(kind)} '{entry.Name}' already exists.");
        if (await repository.CountAsync(scope & f.Regex(x => x.Code, Exact(entry.Code)), ct) > 0) return Problem(409, $"{Label(kind)} code '{entry.Code}' already exists.");
        return null;
    }

    private static MongoDB.Bson.BsonRegularExpression Exact(string text) => new($"^{System.Text.RegularExpressions.Regex.Escape(text)}$", "i");

    private static string Label(ItemMasterListKind kind) => kind switch
    {
        ItemMasterListKind.Category => "Category",
        ItemMasterListKind.Uom => "Unit of measure",
        ItemMasterListKind.Attribute => "Attribute",
        _ => "Item group",
    };

    private static string EntityOf(ItemMasterListKind kind) => kind switch
    {
        ItemMasterListKind.Category => "InventoryItemCategory",
        ItemMasterListKind.Uom => "InventoryUnitOfMeasure",
        ItemMasterListKind.Attribute => "InventoryItemAttribute",
        _ => "InventoryItemGroup",
    };

    private static string PathOf(ItemMasterListKind kind) => kind switch
    {
        ItemMasterListKind.Category => "categories",
        ItemMasterListKind.Uom => "units",
        ItemMasterListKind.Attribute => "attributes",
        _ => "item-groups",
    };
}
