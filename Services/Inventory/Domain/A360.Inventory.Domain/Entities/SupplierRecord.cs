using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;
using A360.Domain.Entities;

namespace A360.Inventory.Domain.Entities;

/// <summary>
/// A supplier, on the Master Data Management supplier record (collection master_suppliers): one supplier list for
/// both services. The first fields are MDM's; Inventory adds the address, contract and contacts. Fields neither
/// side knows are carried through unchanged.
/// </summary>
public class SupplierRecord : BaseEntity
{
    public const string CollectionName = "master_suppliers";

    // ---- Master Data Management's fields
    [BsonElement("supplier_name")]
    public string SupplierName { get; set; } = null!;

    [BsonElement("code")]
    public string Code { get; set; } = null!;

    [BsonElement("website")]
    public string? Website { get; set; }

    [BsonElement("supplier_logo")]
    public string? SupplierLogo { get; set; }

    /// <summary>The Contact Person.</summary>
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

    // ---- Inventory's fields
    [BsonElement("address")]
    public string? Address { get; set; }

    [BsonElement("contract_no")]
    public string? ContractNo { get; set; }

    [BsonElement("payment_terms")]
    public string? PaymentTerms { get; set; }

    [BsonElement("contract_start")]
    public DateTime? ContractStart { get; set; }

    [BsonElement("contract_end")]
    public DateTime? ContractEnd { get; set; }

    [BsonElement("currency")]
    public string? Currency { get; set; }

    [BsonElement("contacts")]
    public List<SupplierContact> Contacts { get; set; } = [];

    [BsonElement("notes")]
    public string? Notes { get; set; }

    [BsonExtraElements]
    public BsonDocument? ExtraElements { get; set; }
}

// Master Data Management writes the same contacts list with an "id" on each contact: skip fields this side does not use.
[BsonIgnoreExtraElements]
public class SupplierContact
{
    [BsonElement("name")]
    public string Name { get; set; } = null!;

    [BsonElement("designation")]
    public string? Designation { get; set; }

    [BsonElement("phone")]
    public string? Phone { get; set; }

    [BsonElement("email")]
    public string? Email { get; set; }

    [BsonElement("is_primary")]
    public bool IsPrimary { get; set; }
}

public static class SupplierStatuses
{
    public const string Active = "Active";
    public const string OnHold = "On Hold";
    public const string Inactive = "Inactive";
    public const string Blacklisted = "Blacklisted";

    public static readonly string[] All = [Active, OnHold, Inactive, Blacklisted];

    /// <summary>Can be ordered from (purchase requests, receipts).</summary>
    public static bool CanSupply(string? status) => status is null or Active;
}

public static class SupplierLists
{
    public static readonly string[] Categories =
        ["Mechanical Spares", "Electrical Spares", "HVAC Spares", "Tools & Equipment", "Chemicals & Fluids", "Consumables", "Safety (PPE)", "Services"];

    public static readonly string[] PaymentTerms = ["Advance", "Immediate", "15 Days", "30 Days", "45 Days", "60 Days", "90 Days"];

    public static readonly string[] Currencies = ["INR", "USD", "EUR", "GBP", "AED", "SAR"];

    /// <summary>No Contract, Active, Expiring Soon (30 days), Expired or Not Started.</summary>
    public static string ContractState(SupplierRecord s, DateTime today) =>
        s.ContractNo is null && s.ContractEnd is null ? "No Contract"
        : s.ContractStart is { } start && start.Date > today ? "Not Started"
        : s.ContractEnd is not { } end ? "Active"
        : end.Date < today ? "Expired"
        : end.Date <= today.AddDays(30) ? "Expiring Soon"
        : "Active";
}
