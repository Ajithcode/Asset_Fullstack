using MongoDB.Bson.Serialization.Attributes;
using A360.Domain.Entities;

namespace A360.Inventory.Domain.Entities;

/// <summary>
/// One entry of an Item Master tab list (Categories, Units of Measure, Attributes, Item Groups). Items refer to an entry
/// by its <see cref="Name"/> (category, item group, attribute) or <see cref="Code"/> (unit of measure).
/// </summary>
public abstract class ItemMasterListEntry : BaseEntity
{
    [BsonElement("code")]
    public string Code { get; set; } = null!;

    [BsonElement("name")]
    public string Name { get; set; } = null!;

    [BsonElement("description")]
    public string? Description { get; set; }

    [BsonElement("sort_order")]
    public int SortOrder { get; set; }
}

/// <summary>Item Master › Categories: Mechanical, Electrical, Consumable, HVAC, PPE …</summary>
public class ItemCategory : ItemMasterListEntry
{
    /// <summary>Badge colour on the item list (hex, e.g. #6366F1).</summary>
    [BsonElement("color")]
    public string? Color { get; set; }

    /// <summary>Icon key for the item list's first column (settings, droplet, filter, hard-hat, zap …).</summary>
    [BsonElement("icon")]
    public string? Icon { get; set; }

    /// <summary>The category this one sits under; null for a top-level category.</summary>
    [BsonElement("parent_category_id")]
    public string? ParentCategoryId { get; set; }

    /// <summary>Settings: unit given to new items of the category when their form leaves UoM blank.</summary>
    [BsonElement("default_uom")]
    public string? DefaultUom { get; set; }

    /// <summary>Settings: ledger account the category's stock posts to in Finance / ERP (e.g. "5200 – Spares &amp; Parts").</summary>
    [BsonElement("gl_account")]
    public string? GlAccount { get; set; }

    /// <summary>Settings: Track batch / lot numbers. Kept on the category; an item's own tracking is set on the item.</summary>
    [BsonElement("track_batch")]
    public bool TrackBatch { get; set; }

    /// <summary>Settings: Track serial numbers. Kept on the category; an item's own tracking is set on the item.</summary>
    [BsonElement("track_serial")]
    public bool TrackSerial { get; set; }

    /// <summary>Settings: send low stock alerts for items of the category.</summary>
    [BsonElement("low_stock_alerts")]
    public bool LowStockAlerts { get; set; } = true;
}

/// <summary>Item Master › Units of Measure: Nos, Ltr, Kg, Box …</summary>
public class UnitOfMeasure : ItemMasterListEntry
{
    /// <summary>Count, Weight, Volume, Length, Area, Time, Pack.</summary>
    [BsonElement("uom_type")]
    public string? UomType { get; set; }

    /// <summary>Decimal places allowed in quantities (0 for whole units like Nos).</summary>
    [BsonElement("decimal_places")]
    public int DecimalPlaces { get; set; }
}

/// <summary>Item Master › Attributes: specification fields offered on the item form (Bore, Voltage, Viscosity …).</summary>
public class ItemAttributeDefinition : ItemMasterListEntry
{
    /// <summary>Text, Number, Dropdown, Yes/No, Date.</summary>
    [BsonElement("data_type")]
    public string DataType { get; set; } = "Text";

    /// <summary>Unit shown after a value (mm, V, kW …).</summary>
    [BsonElement("unit")]
    public string? Unit { get; set; }

    /// <summary>Choices of a Dropdown attribute.</summary>
    [BsonElement("options")]
    public List<string> Options { get; set; } = [];

    /// <summary>Categories (names) whose items use the attribute; empty means every category.</summary>
    [BsonElement("categories")]
    public List<string> Categories { get; set; } = [];

    [BsonElement("is_required")]
    public bool IsRequired { get; set; }
}

/// <summary>Item Master › Item Groups: a second grouping of items across categories (Bearings, Filters, Belts …).</summary>
public class ItemGroup : ItemMasterListEntry
{
}

public enum ItemMasterListKind
{
    Category,
    Uom,
    Attribute,
    ItemGroup,
}

public static class AttributeDataTypes
{
    public const string Text = "Text";
    public const string Number = "Number";
    public const string Dropdown = "Dropdown";
    public const string YesNo = "Yes/No";
    public const string Date = "Date";

    public static readonly string[] All = [Text, Number, Dropdown, YesNo, Date];

    public static string? Of(string? text)
    {
        var key = new string((text ?? Text).Where(char.IsLetter).ToArray()).ToLowerInvariant();
        return key switch
        {
            "text" or "string" => Text,
            "number" or "numeric" or "decimal" or "integer" => Number,
            "dropdown" or "list" or "select" or "option" or "options" => Dropdown,
            "yesno" or "boolean" or "bool" or "checkbox" => YesNo,
            "date" => Date,
            _ => null
        };
    }
}

/// <summary>Entries a client's lists start with, so the Add Item form works before anyone fills the tabs.</summary>
public static class ItemMasterDefaults
{
    /// <summary>The Item Category screen's eight starting categories.</summary>
    public static readonly (string Code, string Name, string Description, string Color, string Icon)[] Categories =
    [
        ("CAT-MEC", "Mechanical", "Mechanical components, parts and accessories.", "#6366F1", "settings"),
        ("CAT-ELE", "Electrical", "Electrical items, cables, fittings and accessories.", "#F59E0B", "zap"),
        ("CAT-HVAC", "HVAC", "Heating, ventilation and air conditioning items.", "#0EA5E9", "fan"),
        ("CAT-PPE", "Safety (PPE)", "Personal protective equipment and safety items.", "#F59E0B", "hard-hat"),
        ("CAT-CON", "Consumables", "General consumables and operational supplies.", "#6366F1", "flask"),
        ("CAT-CLN", "Cleaning", "Cleaning chemicals, sprays and janitorial supplies.", "#8B5CF6", "spray-can"),
        ("CAT-UTL", "Utilities", "Water treatment and utility consumables.", "#10B981", "droplet"),
        ("CAT-CHM", "Chemicals", "Coolants, solvents and treatment chemicals.", "#6366F1", "flask"),
    ];

    public static readonly (string Code, string Name, string Type, int Decimals)[] Units =
    [
        ("Nos", "Numbers", "Count", 0),
        ("Pcs", "Pieces", "Count", 0),
        ("Set", "Set", "Count", 0),
        ("Pair", "Pair", "Count", 0),
        ("Box", "Box", "Pack", 0),
        ("Pkt", "Packet", "Pack", 0),
        ("Roll", "Roll", "Pack", 0),
        ("Kg", "Kilogram", "Weight", 3),
        ("Ltr", "Litre", "Volume", 3),
        ("Mtr", "Metre", "Length", 2),
    ];

    public static readonly string[] UomTypes = ["Count", "Pack", "Weight", "Volume", "Length", "Area", "Time"];
}
