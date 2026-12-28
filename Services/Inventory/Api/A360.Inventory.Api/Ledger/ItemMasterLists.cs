using System.Globalization;
using MongoDB.Driver;
using A360.Inventory.Api.Contracts;
using A360.Inventory.Domain.Entities;
using A360.Inventory.Repository.Repositories;

namespace A360.Inventory.Api.Ledger;

/// <summary>
/// The Item Master's tab lists (Categories, Units of Measure, Attributes, Item Groups) and how items use them: an item's
/// category / UoM / group must be an active entry, attribute values must fit their definition, a rename carries over
/// to the items, and an entry in use cannot be deleted.
/// </summary>
public sealed class ItemMasterLists(
    IItemMasterListRepository<ItemCategory> categories,
    IItemMasterListRepository<UnitOfMeasure> units,
    IItemMasterListRepository<ItemAttributeDefinition> attributes,
    IItemMasterListRepository<ItemGroup> groups,
    IInventoryItemRepository items)
{
    public IItemMasterListRepository<ItemCategory> Categories => categories;
    public IItemMasterListRepository<UnitOfMeasure> Units => units;
    public IItemMasterListRepository<ItemAttributeDefinition> Attributes => attributes;
    public IItemMasterListRepository<ItemGroup> Groups => groups;

    /// <summary>A client's first look at the lists fills Categories and Units of Measure with the usual entries.</summary>
    public async Task EnsureDefaultsAsync(string? clientId, CancellationToken ct)
    {
        var scope = Builders<ItemCategory>.Filter.Eq(x => x.ClientId, clientId);
        if (await categories.CountAsync(scope, ct) == 0)
        {
            var order = 0;
            foreach (var (code, name, description, color, icon) in ItemMasterDefaults.Categories)
            {
                await TryCreateAsync(categories, new ItemCategory
                {
                    Code = code, Name = name, Description = description, Color = color, Icon = icon, DefaultUom = "Nos", SortOrder = ++order,
                }, clientId, ct);
            }
        }

        if (await units.CountAsync(Builders<UnitOfMeasure>.Filter.Eq(x => x.ClientId, clientId), ct) == 0)
        {
            var order = 0;
            foreach (var (code, name, type, decimals) in ItemMasterDefaults.Units)
            {
                await TryCreateAsync(units, new UnitOfMeasure { Code = code, Name = name, UomType = type, DecimalPlaces = decimals, SortOrder = ++order }, clientId, ct);
            }
        }
    }

    private static async Task TryCreateAsync<T>(IItemMasterListRepository<T> repository, T entry, string? clientId, CancellationToken ct) where T : ItemMasterListEntry
    {
        entry.ClientId = clientId;
        entry.Status = RecordStatuses.Active;
        entry.CreatedBy = "system";
        entry.CreatedAt = DateTime.UtcNow;
        try
        {
            await repository.CreateAsync(entry, ct);
        }
        catch (MongoWriteException exception) when (exception.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            // Another request seeded it at the same moment.
        }
    }

    /// <summary>What an item stores for an entry: the UoM code, else the name.</summary>
    public static string KeyOf(ItemMasterListKind kind, ItemMasterListEntry entry) => kind == ItemMasterListKind.Uom ? entry.Code : entry.Name;

    /// <summary>The client's live (not deleted) items that use the value.</summary>
    public static FilterDefinition<InventoryItem> ItemsUsing(ItemMasterListKind kind, string value, string? clientId)
    {
        var f = Builders<InventoryItem>.Filter;
        var scope = f.Eq(x => x.ClientId, clientId) & f.Ne(x => x.IsDeleted, true);
        return scope & kind switch
        {
            ItemMasterListKind.Category => f.Eq(x => x.Category, value),
            ItemMasterListKind.Uom => f.Eq(x => x.Uom, value),
            ItemMasterListKind.ItemGroup => f.Eq(x => x.ItemGroup, value),
            _ => f.ElemMatch(x => x.Attributes, a => a.Name == value) | f.AnyEq(x => x.AttributeTags, value),
        };
    }

    public async Task<long> UsageAsync(ItemMasterListKind kind, ItemMasterListEntry entry, CancellationToken ct) =>
        await items.CountAsync(ItemsUsing(kind, KeyOf(kind, entry), entry.ClientId), ct);

    /// <summary>Item counts per entry key, for a list page.</summary>
    public async Task<Dictionary<string, long>> UsageByKeyAsync(ItemMasterListKind kind, string? clientId, bool scoped, CancellationToken ct)
    {
        var f = Builders<InventoryItem>.Filter;
        var filter = f.Ne(x => x.IsDeleted, true);
        if (scoped) filter &= f.Eq(x => x.ClientId, clientId);
        var rows = await items.FindAsync(filter, cancellationToken: ct);
        IEnumerable<string?> keys = kind switch
        {
            ItemMasterListKind.Category => rows.Select(i => i.Category),
            ItemMasterListKind.Uom => rows.Select(i => i.Uom),
            ItemMasterListKind.ItemGroup => rows.Select(i => i.ItemGroup),
            _ => rows.SelectMany(i => i.Attributes.Select(a => a.Name).Concat(i.AttributeTags).Distinct(StringComparer.OrdinalIgnoreCase)),
        };
        return keys.OfType<string>().GroupBy(k => k, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => (long)g.Count(), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Carries a renamed category / group / attribute (or a recoded unit) over to the items that use it.</summary>
    public async Task CascadeAsync(ItemMasterListKind kind, string oldValue, string newValue, string? clientId, CancellationToken ct)
    {
        if (oldValue == newValue) return;
        if (kind == ItemMasterListKind.Category)
        {
            // Attributes are linked to categories by name.
            foreach (var definition in await attributes.FindAsync(Builders<ItemAttributeDefinition>.Filter.Eq(x => x.ClientId, clientId)
                         & Builders<ItemAttributeDefinition>.Filter.AnyEq(x => x.Categories, oldValue), cancellationToken: ct))
            {
                definition.Categories = definition.Categories.Select(c => c == oldValue ? newValue : c).ToList();
                await attributes.UpdateAsync(definition.Id, definition, ct);
            }
        }

        foreach (var item in await items.FindAsync(ItemsUsing(kind, oldValue, clientId), cancellationToken: ct))
        {
            switch (kind)
            {
                case ItemMasterListKind.Category: item.Category = newValue; break;
                case ItemMasterListKind.Uom: item.Uom = newValue; break;
                case ItemMasterListKind.ItemGroup: item.ItemGroup = newValue; break;
                default:
                    foreach (var attribute in item.Attributes.Where(a => a.Name == oldValue)) attribute.Name = newValue;
                    item.AttributeTags = item.AttributeTags.Select(t => t == oldValue ? newValue : t).ToList();
                    break;
            }

            item.UpdatedAt = DateTime.UtcNow;
            await items.UpdateAsync(item.Id, item, ct);
        }
    }

    /// <summary>
    /// Takes a deleted category off the attributes linked to it. An attribute left with no category would apply to
    /// every category, so it is switched off (Inactive) instead.
    /// </summary>
    public async Task UnlinkCategoryAsync(string name, string? clientId, CancellationToken ct)
    {
        foreach (var definition in await attributes.FindAsync(Builders<ItemAttributeDefinition>.Filter.Eq(x => x.ClientId, clientId)
                     & Builders<ItemAttributeDefinition>.Filter.AnyEq(x => x.Categories, name), cancellationToken: ct))
        {
            if (definition.Categories.Count == 1) definition.Status = RecordStatuses.Inactive;
            else definition.Categories.RemoveAll(c => c == name);
            definition.UpdatedAt = DateTime.UtcNow;
            await attributes.UpdateAsync(definition.Id, definition, ct);
        }
    }

    /// <summary>
    /// Checks an item's category, UoM, item group and attributes against the lists and writes the list's own spelling
    /// back onto the item. A value the item already had (<paramref name="before"/>) stays allowed after its entry was
    /// made inactive.
    /// </summary>
    public async Task<Dictionary<string, string[]>> CheckItemAsync(InventoryItem item, InventoryItem? before, CancellationToken ct)
    {
        var errors = Text.Errors();
        await EnsureDefaultsAsync(item.ClientId, ct);

        var category = await MatchAsync(categories, item.ClientId, item.Category, byCode: false, ct);
        if (category is null) errors["Category"] = [$"Category '{item.Category}' is not in the Categories list."];
        else if (category.Status == RecordStatuses.Inactive && !Text.Is(before?.Category, category.Name)) errors["Category"] = [$"Category '{category.Name}' is inactive."];
        else item.Category = category.Name;

        var unit = await MatchAsync(units, item.ClientId, item.Uom, byCode: true, ct);
        if (unit is null) errors["Uom"] = [$"Unit '{item.Uom}' is not in the Units of Measure list."];
        else if (unit.Status == RecordStatuses.Inactive && !Text.Is(before?.Uom, unit.Code)) errors["Uom"] = [$"Unit '{unit.Code}' is inactive."];
        else item.Uom = unit.Code;

        if (item.ItemGroup is not null)
        {
            var group = await MatchAsync(groups, item.ClientId, item.ItemGroup, byCode: false, ct);
            if (group is null) errors["ItemGroup"] = [$"Item group '{item.ItemGroup}' is not in the Item Groups list."];
            else if (group.Status == RecordStatuses.Inactive && !Text.Is(before?.ItemGroup, group.Name)) errors["ItemGroup"] = [$"Item group '{group.Name}' is inactive."];
            else item.ItemGroup = group.Name;
        }

        var definitions = await attributes.FindAsync(Builders<ItemAttributeDefinition>.Filter.Eq(x => x.ClientId, item.ClientId)
            & Builders<ItemAttributeDefinition>.Filter.Ne(x => x.Status, RecordStatuses.Inactive), cancellationToken: ct);
        var problems = new List<string>();
        foreach (var attribute in item.Attributes)
        {
            var definition = definitions.FirstOrDefault(d => Text.Is(d.Name, attribute.Name));
            if (definition is null || attribute.Value is null) continue;   // free attributes are kept as typed

            attribute.Name = definition.Name;
            var (value, problem) = Normalize(definition, attribute.Value);
            if (problem is not null) problems.Add(problem);
            else attribute.Value = value;
        }

        foreach (var definition in definitions.Where(d => d.IsRequired && (d.Categories.Count == 0 || d.Categories.Any(c => Text.Is(c, item.Category)))))
        {
            if (!item.Attributes.Any(a => Text.Is(a.Name, definition.Name) && a.Value is not null)) problems.Add($"{definition.Name} is required.");
        }

        if (problems.Count > 0) errors["Attributes"] = [.. problems];
        return errors;
    }

    /// <summary>The value in its stored form, or why it does not fit the attribute.</summary>
    public static (string? Value, string? Problem) Normalize(ItemAttributeDefinition definition, string value)
    {
        switch (definition.DataType)
        {
            case AttributeDataTypes.Number:
                var number = value.Trim();
                if (definition.Unit is { } unit && number.EndsWith(unit, StringComparison.OrdinalIgnoreCase)) number = number[..^unit.Length].Trim();
                return double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
                    ? (parsed.ToString(CultureInfo.InvariantCulture), null)
                    : (null, $"{definition.Name} must be a number.");
            case AttributeDataTypes.Dropdown:
                var option = definition.Options.FirstOrDefault(o => Text.Is(o, value));
                return option is null ? (null, $"{definition.Name} must be one of: {string.Join(", ", definition.Options)}.") : (option, null);
            case AttributeDataTypes.YesNo:
                return value.Trim().ToLowerInvariant() switch
                {
                    "yes" or "y" or "true" or "1" => ("Yes", null),
                    "no" or "n" or "false" or "0" => ("No", null),
                    _ => (null, $"{definition.Name} must be Yes or No.")
                };
            case AttributeDataTypes.Date:
                return DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date)
                    ? (date.ToString("yyyy-MM-dd"), null)
                    : (null, $"{definition.Name} must be a date.");
            default:
                return (value.Trim(), null);
        }
    }

    /// <summary>An entry by name or code, ignoring case (a unit is matched by code first).</summary>
    public static async Task<T?> MatchAsync<T>(IItemMasterListRepository<T> repository, string? clientId, string? text, bool byCode, CancellationToken ct)
        where T : ItemMasterListEntry
    {
        if (Text.Clean(text) is not { } value) return null;
        var exact = new MongoDB.Bson.BsonRegularExpression($"^{System.Text.RegularExpressions.Regex.Escape(value)}$", "i");
        var f = Builders<T>.Filter;
        var rows = await repository.FindAsync(f.Eq(x => x.ClientId, clientId) & (f.Regex(x => x.Code, exact) | f.Regex(x => x.Name, exact)), cancellationToken: ct);
        return byCode
            ? rows.FirstOrDefault(r => Text.Is(r.Code, value)) ?? rows.FirstOrDefault()
            : rows.FirstOrDefault(r => Text.Is(r.Name, value)) ?? rows.FirstOrDefault();
    }
}
