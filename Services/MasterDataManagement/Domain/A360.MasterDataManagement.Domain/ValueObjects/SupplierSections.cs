using MongoDB.Bson.Serialization.Attributes;

namespace A360.MasterDataManagement.Domain.ValueObjects;

// Tabs of the Supplier form (Master Data > Vendor > Supplier).

/// <summary>Products &amp; Categories tab: something the supplier sells.</summary>
public class SupplierProduct
{
    [BsonElement("id")]
    public string Id { get; set; } = string.Empty;

    // Points at an item in this service when picked from the item list; otherwise typed.
    [BsonElement("item")]
    public MasterDataReference? Item { get; set; }

    [BsonElement("product_name")]
    public string ProductName { get; set; } = string.Empty;

    // The supplier's own part / catalogue number.
    [BsonElement("supplier_part_number")]
    public string? SupplierPartNumber { get; set; }

    // In the supplier's currency (Financial tab).
    [BsonElement("unit_price")]
    public decimal? UnitPrice { get; set; }

    [BsonElement("lead_time_days")]
    public int? LeadTimeDays { get; set; }

    [BsonElement("minimum_order_quantity")]
    public decimal? MinimumOrderQuantity { get; set; }
}

/// <summary>Financial tab.</summary>
public class SupplierFinancial
{
    // VAT / GST / TRN number.
    [BsonElement("tax_number")]
    public string? TaxNumber { get; set; }

    // Company / trade licence registration number.
    [BsonElement("registration_number")]
    public string? RegistrationNumber { get; set; }

    [BsonElement("currency")]
    public string? Currency { get; set; }

    // e.g. Net 30, Advance, Cash on Delivery.
    [BsonElement("payment_terms")]
    public string? PaymentTerms { get; set; }

    [BsonElement("credit_limit")]
    public decimal? CreditLimit { get; set; }

    [BsonElement("bank_name")]
    public string? BankName { get; set; }

    [BsonElement("account_name")]
    public string? AccountName { get; set; }

    [BsonElement("account_number")]
    public string? AccountNumber { get; set; }

    [BsonElement("iban")]
    public string? Iban { get; set; }

    [BsonElement("swift_code")]
    public string? SwiftCode { get; set; }
}

/// <summary>Settings tab.</summary>
public class SupplierSettings
{
    // Pending, Approved, Suspended, Blacklisted.
    [BsonElement("approval_status")]
    public string ApprovalStatus { get; set; } = "Approved";

    [BsonElement("is_preferred")]
    public bool IsPreferred { get; set; }

    [BsonElement("default_lead_time_days")]
    public int? DefaultLeadTimeDays { get; set; }

    // Purchases from this supplier need a purchase order.
    [BsonElement("requires_purchase_order")]
    public bool RequiresPurchaseOrder { get; set; } = true;

    // Warn this many days before a document expires; null = no warning.
    [BsonElement("document_expiry_reminder_days")]
    public int? DocumentExpiryReminderDays { get; set; } = 30;

    [BsonElement("notes")]
    public string? Notes { get; set; }
}
