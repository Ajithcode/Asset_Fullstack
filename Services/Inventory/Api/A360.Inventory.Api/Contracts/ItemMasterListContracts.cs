using A360.Inventory.Domain.Entities;

namespace A360.Inventory.Api.Contracts;

/// <summary>The Add / Edit form of an Item Master tab list.</summary>
public interface ISaveListEntry<in TEntry> where TEntry : ItemMasterListEntry
{
    string? Code { get; }
    string? Name { get; }
    string? Status { get; }
    string? ClientId { get; }

    Dictionary<string, string[]> Validate();

    /// <summary>Copies the form's own fields (code, name and status are set by the caller).</summary>
    void ApplyTo(TEntry entry);
}

internal static class ListEntryRules
{
    public static Dictionary<string, string[]> Common(string? code, string? name, string? status, int nameMax = 100)
    {
        var errors = Text.Errors();
        if (Text.Clean(code) is { Length: > 30 }) errors["Code"] = ["Code must be at most 30 characters."];
        errors.Require("Name", name, nameMax);
        if (status is not null && !Text.Is(status, RecordStatuses.Active) && !Text.Is(status, RecordStatuses.Inactive))
        {
            errors["Status"] = ["Status must be Active or Inactive."];
        }

        return errors;
    }

    public static string? Color(string? text) => Text.Clean(text) is { } c && System.Text.RegularExpressions.Regex.IsMatch(c, "^#[0-9a-fA-F]{6}$") ? c.ToUpperInvariant() : null;
}

// ---------------------------------------------------------------- Categories

/// <summary>
/// The New / Edit Category form: Details (code, name, parent, status, icon, description) and Settings (default UoM,
/// GL account). Attributes is the list on the form, by name: a new name becomes a Text attribute of this category; left out, the
/// links stay. A blank code, or just "CAT-", gets one made from the name (Mechanical → CAT-MEC, Safety (PPE) → CAT-PPE).
/// </summary>
public sealed record SaveItemCategoryRequest(string? Code, string? Name, string? Description, string? Color, string? Icon, int? SortOrder, string? Status,
    string? ClientId = null, string? ParentCategoryId = null, string? DefaultUom = null, string? GlAccount = null, bool? TrackBatch = null,
    bool? TrackSerial = null, bool? LowStockAlerts = null, List<string>? Attributes = null) : ISaveListEntry<ItemCategory>
{
    public Dictionary<string, string[]> Validate()
    {
        var errors = ListEntryRules.Common(Code, Name, Status);
        if (Text.Clean(Color) is not null && ListEntryRules.Color(Color) is null) errors[nameof(Color)] = ["Color must be a hex colour like #6366F1."];
        if (Text.Clean(GlAccount) is { Length: > 100 }) errors[nameof(GlAccount)] = ["GlAccount must be at most 100 characters."];
        if (Attributes is { Count: > 50 }) errors[nameof(Attributes)] = ["At most 50 attributes."];
        else if (Attributes?.Any(a => a?.Trim().Length > 100) == true) errors[nameof(Attributes)] = ["An attribute name must be at most 100 characters."];
        return errors;
    }

    public string? Parent => Text.Clean(ParentCategoryId) is { } id && !Text.Is(id, "None") && !id.StartsWith("--") ? id : null;

    public void ApplyTo(ItemCategory entry)
    {
        entry.Description = Text.Clean(Description);
        entry.Color = ListEntryRules.Color(Color) ?? entry.Color;
        entry.Icon = Text.Clean(Icon) ?? entry.Icon ?? ItemDisplayStatuses.IconOf(entry.Name);
        entry.SortOrder = SortOrder ?? entry.SortOrder;
        entry.ParentCategoryId = Parent;
        entry.DefaultUom = Text.Clean(DefaultUom);
        entry.GlAccount = Text.Clean(GlAccount);
        entry.TrackBatch = TrackBatch ?? entry.TrackBatch;
        entry.TrackSerial = TrackSerial ?? entry.TrackSerial;
        entry.LowStockAlerts = LowStockAlerts ?? entry.LowStockAlerts;
    }
}

/// <summary>One row of the Item Categories list. The item figures, groups and attributes are filled on the Item Category screen.</summary>
public sealed record ItemCategoryResponse(string Id, string Code, string Name, string? Description, string? Color, string Icon, int SortOrder, string Status,
    long ItemCount, string? CreatedBy, DateTime? CreatedAt, string? UpdatedBy, DateTime? UpdatedAt,
    string? ParentCategoryId = null, string? ParentCategoryName = null, string? Path = null, int Level = 0, int ChildCount = 0,
    string? DefaultUom = null, string? GlAccount = null, bool TrackBatch = false, bool TrackSerial = false, bool LowStockAlerts = true,
    int InactiveItems = 0, int MinStockAlerts = 0, int ReorderItems = 0, IReadOnlyList<string>? ItemGroups = null, IReadOnlyList<string>? Attributes = null)
{
    public static ItemCategoryResponse From(ItemCategory c, long itemCount) => From(c, itemCount, null, 0);

    /// <param name="ancestors">The parent chain, nearest first.</param>
    public static ItemCategoryResponse From(ItemCategory c, long itemCount, IReadOnlyList<ItemCategory>? ancestors, int childCount) =>
        new(c.Id, c.Code, c.Name, c.Description, c.Color, c.Icon ?? ItemDisplayStatuses.IconOf(c.Name), c.SortOrder, c.Status ?? RecordStatuses.Active, itemCount,
            c.CreatedBy, c.CreatedAt, c.UpdatedBy, c.UpdatedAt,
            c.ParentCategoryId, ancestors is { Count: > 0 } ? ancestors[0].Name : null,
            string.Join(" › ", (ancestors ?? []).Reverse().Select(a => a.Name).Append(c.Name)), ancestors?.Count ?? 0, childCount,
            c.DefaultUom, c.GlAccount, c.TrackBatch, c.TrackSerial, c.LowStockAlerts);
}

/// <summary>The Category Summary panel.</summary>
public sealed record CategorySummary(int TotalItems, int ActiveItems, int InactiveItems, int MinStockAlerts, int ReorderItems, double StockValue);

/// <summary>The Linked Information panel.</summary>
public sealed record CategoryLinks(int ItemGroups, int Attributes, string DefaultUom, string? GlAccount, int SubCategories);

/// <summary>A category with its summary and linked information (the right-hand panel when a row is opened).</summary>
public sealed record ItemCategoryDetailResponse(ItemCategoryResponse Category, CategorySummary Summary, CategoryLinks Links);

/// <summary>Attributes tab: which attributes items of the category use. Ids replace the category's explicit links.</summary>
public sealed record SetCategoryAttributesRequest(List<string>? AttributeIds);

/// <summary>An attribute on the category's Attributes tab; AllCategories ones apply without being linked.</summary>
public sealed record CategoryAttributeResponse(string Id, string Code, string Name, string DataType, string? Unit, IReadOnlyList<string> Options, bool IsRequired,
    bool AllCategories, string Status);

public sealed record ItemCategoryFormOptions(
    string CodePrefix,
    IReadOnlyList<Option> ParentCategories,
    IReadOnlyList<string> Units,
    IReadOnlyList<string> Icons,
    IReadOnlyList<string> Statuses,
    IReadOnlyList<string> GlAccounts);

public sealed record ItemCategoryListSummary(int Total, int Active, int Inactive, int TopLevel);

// ---------------------------------------------------------------- Units of Measure

/// <summary>Code is what items show (Nos, Ltr); Name is the full name (Numbers, Litre).</summary>
public sealed record SaveUnitOfMeasureRequest(string? Code, string? Name, string? UomType, int? DecimalPlaces, string? Description, int? SortOrder, string? Status,
    string? ClientId = null) : ISaveListEntry<UnitOfMeasure>
{
    public Dictionary<string, string[]> Validate()
    {
        var errors = ListEntryRules.Common(Code, Name, Status);
        if (Text.Clean(Code) is null) errors[nameof(Code)] = ["Code is required (the short unit shown on items, e.g. Nos)."];
        else if (Code!.Trim().Length > 20) errors[nameof(Code)] = ["Code must be at most 20 characters."];
        if (DecimalPlaces is < 0 or > 6) errors[nameof(DecimalPlaces)] = ["DecimalPlaces must be between 0 and 6."];
        return errors;
    }

    public void ApplyTo(UnitOfMeasure entry)
    {
        entry.UomType = Text.Clean(UomType);
        entry.DecimalPlaces = DecimalPlaces ?? entry.DecimalPlaces;
        entry.Description = Text.Clean(Description);
        entry.SortOrder = SortOrder ?? entry.SortOrder;
    }
}

public sealed record UnitOfMeasureResponse(string Id, string Code, string Name, string? UomType, int DecimalPlaces, string? Description, int SortOrder, string Status,
    long ItemCount, string? CreatedBy, DateTime? CreatedAt, string? UpdatedBy, DateTime? UpdatedAt)
{
    public static UnitOfMeasureResponse From(UnitOfMeasure u, long itemCount) =>
        new(u.Id, u.Code, u.Name, u.UomType, u.DecimalPlaces, u.Description, u.SortOrder, u.Status ?? RecordStatuses.Active, itemCount,
            u.CreatedBy, u.CreatedAt, u.UpdatedBy, u.UpdatedAt);
}

// ---------------------------------------------------------------- Attributes

public sealed record SaveItemAttributeRequest(string? Code, string? Name, string? DataType, string? Unit, List<string>? Options, List<string>? Categories,
    bool? IsRequired, string? Description, int? SortOrder, string? Status, string? ClientId = null) : ISaveListEntry<ItemAttributeDefinition>
{
    public Dictionary<string, string[]> Validate()
    {
        var errors = ListEntryRules.Common(Code, Name, Status);
        var type = AttributeDataTypes.Of(DataType);
        if (type is null) errors[nameof(DataType)] = [$"DataType must be one of: {string.Join(", ", AttributeDataTypes.All)}."];

        var options = CleanOptions();
        if (type == AttributeDataTypes.Dropdown && options.Count == 0) errors[nameof(Options)] = ["A Dropdown attribute needs at least one option."];
        if (options.Count > 100) errors[nameof(Options)] = ["At most 100 options."];
        return errors;
    }

    public void ApplyTo(ItemAttributeDefinition entry)
    {
        entry.DataType = AttributeDataTypes.Of(DataType)!;
        entry.Unit = Text.Clean(Unit);
        entry.Options = entry.DataType == AttributeDataTypes.Dropdown ? CleanOptions() : [];
        entry.Categories = (Categories ?? []).Select(Text.Clean).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        entry.IsRequired = IsRequired ?? false;
        entry.Description = Text.Clean(Description);
        entry.SortOrder = SortOrder ?? entry.SortOrder;
    }

    private List<string> CleanOptions() => (Options ?? []).Select(Text.Clean).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
}

public sealed record ItemAttributeResponse(string Id, string Code, string Name, string DataType, string? Unit, IReadOnlyList<string> Options,
    IReadOnlyList<string> Categories, bool IsRequired, string? Description, int SortOrder, string Status, long ItemCount,
    string? CreatedBy, DateTime? CreatedAt, string? UpdatedBy, DateTime? UpdatedAt)
{
    public static ItemAttributeResponse From(ItemAttributeDefinition a, long itemCount) =>
        new(a.Id, a.Code, a.Name, a.DataType, a.Unit, a.Options, a.Categories, a.IsRequired, a.Description, a.SortOrder, a.Status ?? RecordStatuses.Active, itemCount,
            a.CreatedBy, a.CreatedAt, a.UpdatedBy, a.UpdatedAt);
}

// ---------------------------------------------------------------- Item Groups

public sealed record SaveItemGroupRequest(string? Code, string? Name, string? Description, int? SortOrder, string? Status, string? ClientId = null)
    : ISaveListEntry<ItemGroup>
{
    public Dictionary<string, string[]> Validate()
    {
        var errors = ListEntryRules.Common(Code, Name, Status);
        if (Text.Is(Name, "None")) errors[nameof(Name)] = ["\"None\" is reserved for items without a group."];
        return errors;
    }

    public void ApplyTo(ItemGroup entry)
    {
        entry.Description = Text.Clean(Description);
        entry.SortOrder = SortOrder ?? entry.SortOrder;
    }
}

public sealed record ItemGroupResponse(string Id, string Code, string Name, string? Description, int SortOrder, string Status, long ItemCount,
    string? CreatedBy, DateTime? CreatedAt, string? UpdatedBy, DateTime? UpdatedAt)
{
    public static ItemGroupResponse From(ItemGroup g, long itemCount) =>
        new(g.Id, g.Code, g.Name, g.Description, g.SortOrder, g.Status ?? RecordStatuses.Active, itemCount, g.CreatedBy, g.CreatedAt, g.UpdatedBy, g.UpdatedAt);
}

/// <summary>Tab counts for the Item Master header: Items (42), Categories, Units of Measure, Attributes, Item Groups.</summary>
public sealed record ItemMasterTabCounts(long Items, long Categories, long UnitsOfMeasure, long Attributes, long ItemGroups);

public sealed record ListEntryFormOptions(IReadOnlyList<string> Statuses, IReadOnlyList<string> UomTypes, IReadOnlyList<string> AttributeDataTypes,
    IReadOnlyList<string> Categories, IReadOnlyList<string> Icons);
