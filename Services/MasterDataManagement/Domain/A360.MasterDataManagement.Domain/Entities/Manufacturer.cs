using A360.MasterDataManagement.Domain.ValueObjects;
using MongoDB.Bson.Serialization.Attributes;
using A360.Domain.Entities;

namespace A360.MasterDataManagement.Domain.Entities;

// A manufacturer's models are not stored here: each asset model points at its manufacturer.
public class Manufacturer : BaseEntity
{
    [BsonElement("manufacturer_name")]
    public string ManufacturerName { get; set; } = null!;

    [BsonElement("code")]
    public string Code { get; set; } = null!;

    [BsonElement("country")]
    public string? Country { get; set; }

    [BsonElement("website")]
    public string? Website { get; set; }

    [BsonElement("description")]
    public string? Description { get; set; }

    [BsonElement("contact_person")]
    public string? ContactPerson { get; set; }

    [BsonElement("email")]
    public string? Email { get; set; }

    [BsonElement("phone_number")]
    public string? PhoneNumber { get; set; }

    // Logo uploaded through /api/media/upload (PNG / JPG).
    [BsonElement("logo_url")]
    public string? LogoUrl { get; set; }

    // Colour of the initials badge shown when there is no logo, e.g. #2563EB.
    [BsonElement("badge_color")]
    public string? BadgeColor { get; set; }

    [BsonElement("address")]
    public ManufacturerAddress? Address { get; set; }

    [BsonElement("support")]
    public ManufacturerSupport? Support { get; set; }

    [BsonElement("default_settings")]
    public ManufacturerDefaultSettings? DefaultSettings { get; set; }

    [BsonElement("secondary_contact")]
    public string? SecondaryContact { get; set; }

    [BsonElement("secondary_email")]
    public string? SecondaryEmail { get; set; }

    [BsonElement("secondary_phone")]
    public string? SecondaryPhone { get; set; }

    [BsonElement("payment_terms")]
    public string? PaymentTerms { get; set; }

    [BsonElement("warranty_registration")]
    public bool WarrantyRegistration { get; set; }

    [BsonElement("auto_create_warranty")]
    public bool AutoCreateWarranty { get; set; }
}

/// <summary>Contact &amp; Address tab (contact person, email and phone stay on the manufacturer itself).</summary>
public class ManufacturerAddress
{
    [BsonElement("contact_designation")]
    public string? ContactDesignation { get; set; }

    [BsonElement("alternate_phone")]
    public string? AlternatePhone { get; set; }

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

    [BsonElement("country")]
    public string? Country { get; set; }
}

/// <summary>Support &amp; Warranty tab.</summary>
public class ManufacturerSupport
{
    [BsonElement("support_email")]
    public string? SupportEmail { get; set; }

    [BsonElement("support_phone")]
    public string? SupportPhone { get; set; }

    // e.g. "24x7" or "Mon-Fri 09:00-18:00".
    [BsonElement("support_hours")]
    public string? SupportHours { get; set; }

    [BsonElement("support_portal_url")]
    public string? SupportPortalUrl { get; set; }

    [BsonElement("default_warranty_months")]
    public int? DefaultWarrantyMonths { get; set; }

    [BsonElement("warranty_terms")]
    public string? WarrantyTerms { get; set; }

    // Promised response time for service calls, in hours.
    [BsonElement("service_response_hours")]
    public int? ServiceResponseHours { get; set; }

    [BsonElement("authorized_service_centers")]
    public string? AuthorizedServiceCenters { get; set; }
}

/// <summary>Default Settings tab: values offered when assets or models of this manufacturer are added.</summary>
public class ManufacturerDefaultSettings
{
    // Asset types this manufacturer supplies (master_asset_types); also used by the Asset Type filter.
    [BsonElement("asset_types")]
    public List<MasterDataReference> AssetTypes { get; set; } = [];

    [BsonElement("default_currency")]
    public string? DefaultCurrency { get; set; }

    [BsonElement("default_lead_time_days")]
    public int? DefaultLeadTimeDays { get; set; }

    [BsonElement("preferred")]
    public bool Preferred { get; set; }

    [BsonElement("show_in_mobile")]
    public bool ShowInMobile { get; set; }
}
