using System.Text.Json.Serialization;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;
using A360.Domain.Entities;
using A360.MasterDataManagement.Domain.ValueObjects;

namespace A360.MasterDataManagement.Domain.Entities;

public class Supplier : BaseEntity
{
    [BsonElement("supplier_name")]
    public string SupplierName { get; set; } = null!;

    [BsonElement("code")]
    public string Code { get; set; } = null!;

    [BsonElement("website")]
    public string? Website { get; set; }

    // URL of an image uploaded through /api/media/upload.
    [BsonElement("supplier_logo")]
    public string? SupplierLogo { get; set; }

    // Name of the main contact person.
    [BsonElement("primary_contact")]
    public string? PrimaryContact { get; set; }

    [BsonElement("category")]
    public string? Category { get; set; }

    [BsonElement("email")]
    public string? Email { get; set; }

    [BsonElement("country")]
    public string? Country { get; set; }

    [BsonElement("phone")]
    public string? Phone { get; set; }

    // Hex colour of the initials badge shown when there is no logo, e.g. "#1E88E5".
    [BsonElement("badge_color")]
    public string? BadgeColor { get; set; }

    // 0 to 5, one decimal (the list's Rating column).
    [BsonElement("rating")]
    public double? Rating { get; set; }

    // Not "address": Inventory keeps its own plain-text address there on the same record.
    [BsonElement("address_details")]
    public VendorAddress? Address { get; set; }

    // Shared with Inventory's supplier screen (same field, same list).
    [BsonElement("contacts")]
    public List<VendorContact> Contacts { get; set; } = [];

    // Further categories beyond the main Category, e.g. "Consumables".
    [BsonElement("additional_categories")]
    public List<string> AdditionalCategories { get; set; } = [];

    // Points at item categories in this service.
    [BsonElement("item_categories")]
    public List<MasterDataReference> ItemCategories { get; set; } = [];

    [BsonElement("products")]
    public List<SupplierProduct> Products { get; set; } = [];

    [BsonElement("financial")]
    public SupplierFinancial? Financial { get; set; }

    [BsonElement("documents")]
    public List<VendorDocument> Documents { get; set; } = [];

    [BsonElement("settings")]
    public SupplierSettings? Settings { get; set; }

    [BsonElement("alternate_contact")]
    public string? AlternateContact { get; set; }

    [BsonElement("alternate_email")]
    public string? AlternateEmail { get; set; }

    [BsonElement("asset_categories")]
    public List<string> AssetCategories { get; set; } = [];

    [BsonElement("brands")]
    public List<string> Brands { get; set; } = [];

    [BsonElement("portal_access")]
    public bool PortalAccess { get; set; }

    [BsonElement("email_purchase_orders")]
    public bool EmailPurchaseOrders { get; set; }

    // Fields other services keep on the same record (Inventory: address, contract, contacts), carried through
    // unchanged when this service rewrites the record.
    [BsonExtraElements]
    [JsonIgnore]
    public BsonDocument? ExtraElements { get; set; }
}
