using MongoDB.Bson.Serialization.Attributes;
using A360.Domain.Entities;
using A360.MasterDataManagement.Domain.ValueObjects;

namespace A360.MasterDataManagement.Domain.Entities;

public class ServiceProvider : BaseEntity
{
    [BsonElement("service_provider_name")]
    public string ServiceProviderName { get; set; } = null!;

    [BsonElement("code")]
    public string Code { get; set; } = null!;

    [BsonElement("website")]
    public string? Website { get; set; }

    // Name of the main contact person.
    [BsonElement("primary_contact")]
    public string? PrimaryContact { get; set; }

    [BsonElement("service_type")]
    public string? ServiceType { get; set; }

    [BsonElement("email")]
    public string? Email { get; set; }

    [BsonElement("country")]
    public string? Country { get; set; }

    [BsonElement("phone")]
    public string? Phone { get; set; }

    [BsonElement("description")]
    public string? Description { get; set; }

    // URL of an image uploaded through /api/media/upload.
    [BsonElement("logo")]
    public string? Logo { get; set; }

    // Hex colour of the initials badge shown when there is no logo, e.g. "#1E88E5".
    [BsonElement("badge_color")]
    public string? BadgeColor { get; set; }

    // 0 to 5, one decimal (the list's Rating column).
    [BsonElement("rating")]
    public double? Rating { get; set; }

    [BsonElement("capabilities")]
    public ServiceProviderCapabilities? Capabilities { get; set; }

    [BsonElement("address")]
    public VendorAddress? Address { get; set; }

    [BsonElement("contacts")]
    public List<VendorContact> Contacts { get; set; } = [];

    [BsonElement("compliance")]
    public ServiceProviderCompliance? Compliance { get; set; }

    [BsonElement("documents")]
    public List<VendorDocument> Documents { get; set; } = [];

    [BsonElement("settings")]
    public ServiceProviderSettings? Settings { get; set; }

    [BsonElement("alternate_contact")]
    public string? AlternateContact { get; set; }

    [BsonElement("alternate_email")]
    public string? AlternateEmail { get; set; }

    [BsonElement("licence_expiry")]
    public DateTime? LicenceExpiry { get; set; }

    [BsonElement("iso_certified")]
    public bool IsoCertified { get; set; }

    [BsonElement("portal_access")]
    public bool PortalAccess { get; set; }
}
