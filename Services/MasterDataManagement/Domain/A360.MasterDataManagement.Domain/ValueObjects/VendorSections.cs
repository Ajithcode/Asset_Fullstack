using MongoDB.Bson.Serialization.Attributes;

namespace A360.MasterDataManagement.Domain.ValueObjects;

// Tabs shared by the vendor masters (Supplier, Service Provider, AMC Vendor): each keeps its own copy.

/// <summary>Address &amp; Contact tab: the vendor's address.</summary>
public class VendorAddress
{
    [BsonElement("address_line1")]
    public string? AddressLine1 { get; set; }

    [BsonElement("address_line2")]
    public string? AddressLine2 { get; set; }

    [BsonElement("city")]
    public string? City { get; set; }

    [BsonElement("state")]
    public string? State { get; set; }

    [BsonElement("postal_code")]
    public string? PostalCode { get; set; }

    // Only for vendors without a Country on Basic Information (AMC Vendor).
    [BsonElement("country")]
    public string? Country { get; set; }

    [BsonElement("alternate_phone")]
    public string? AlternatePhone { get; set; }

    [BsonElement("fax")]
    public string? Fax { get; set; }
}

/// <summary>Address &amp; Contact tab: another person at the vendor (the primary contact is on Basic Information).</summary>
/// <remarks>
/// A supplier's contacts are shared with Inventory's supplier screen, which writes contacts without an id and with
/// an is_primary flag; unknown fields Inventory may add later are skipped instead of failing the read.
/// </remarks>
[BsonIgnoreExtraElements]
public class VendorContact
{
    [BsonElement("id")]
    public string Id { get; set; } = string.Empty;

    [BsonElement("name")]
    public string Name { get; set; } = string.Empty;

    [BsonElement("designation")]
    public string? Designation { get; set; }

    [BsonElement("email")]
    public string? Email { get; set; }

    [BsonElement("phone")]
    public string? Phone { get; set; }

    // Set by Inventory's supplier screen; kept when this service rewrites the list.
    [BsonElement("is_primary")]
    [BsonIgnoreIfDefault]
    public bool IsPrimary { get; set; }
}

/// <summary>Documents tab: a licence, certificate or contract on file.</summary>
public class VendorDocument
{
    [BsonElement("id")]
    public string Id { get; set; } = string.Empty;

    // One of VendorOptions.DocumentTypes, e.g. Trade License, Insurance, Contract.
    [BsonElement("document_type")]
    public string DocumentType { get; set; } = string.Empty;

    [BsonElement("document_name")]
    public string DocumentName { get; set; } = string.Empty;

    [BsonElement("document_number")]
    public string? DocumentNumber { get; set; }

    // A link from /api/media/upload.
    [BsonElement("file_url")]
    public string? FileUrl { get; set; }

    [BsonElement("issue_date")]
    public DateTime? IssueDate { get; set; }

    [BsonElement("expiry_date")]
    public DateTime? ExpiryDate { get; set; }
}
