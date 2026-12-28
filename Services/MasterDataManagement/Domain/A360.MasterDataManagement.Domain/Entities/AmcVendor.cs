using MongoDB.Bson.Serialization.Attributes;
using A360.Domain.Entities;
using A360.MasterDataManagement.Domain.ValueObjects;

namespace A360.MasterDataManagement.Domain.Entities;

// A vendor holding an annual maintenance contract (AMC).
public class AmcVendor : BaseEntity
{
    [BsonElement("amc_vendor_name")]
    public string AmcVendorName { get; set; } = null!;

    [BsonElement("code")]
    public string Code { get; set; } = null!;

    // Contract period; both days are included.
    [BsonElement("start_date")]
    public DateOnly StartDate { get; set; }

    [BsonElement("end_date")]
    public DateOnly EndDate { get; set; }

    // Name of the main contact person.
    [BsonElement("primary_contact")]
    public string? PrimaryContact { get; set; }

    // Points at an asset type in this service: the kind of asset the contract covers.
    [BsonElement("asset_type")]
    public MasterDataReference? AssetType { get; set; }

    [BsonElement("email")]
    public string? Email { get; set; }

    [BsonElement("contract_type")]
    public string? ContractType { get; set; }

    // URL of an image uploaded through /api/media/upload.
    [BsonElement("logo")]
    public string? Logo { get; set; }

    // Hex colour of the initials badge shown when there is no logo, e.g. "#1E88E5".
    [BsonElement("badge_color")]
    public string? BadgeColor { get; set; }

    [BsonElement("website")]
    public string? Website { get; set; }

    [BsonElement("phone")]
    public string? Phone { get; set; }

    [BsonElement("contract_details")]
    public AmcContractDetails? ContractDetails { get; set; }

    [BsonElement("asset_coverage")]
    public AmcAssetCoverage? AssetCoverage { get; set; }

    [BsonElement("service_level")]
    public AmcServiceLevel? ServiceLevel { get; set; }

    [BsonElement("address")]
    public VendorAddress? Address { get; set; }

    [BsonElement("contacts")]
    public List<VendorContact> Contacts { get; set; } = [];

    [BsonElement("documents")]
    public List<VendorDocument> Documents { get; set; } = [];

    [BsonElement("settings")]
    public AmcVendorSettings? Settings { get; set; }

    [BsonElement("alternate_contact")]
    public string? AlternateContact { get; set; }

    [BsonElement("alternate_email")]
    public string? AlternateEmail { get; set; }

    [BsonElement("covered_models")]
    public List<string> CoveredModels { get; set; } = [];

    [BsonElement("penalty_per_hour")]
    public decimal? PenaltyPerHour { get; set; }

    [BsonElement("notify_before_expiry")]
    public bool NotifyBeforeExpiry { get; set; }

    [BsonElement("service_report_required")]
    public bool ServiceReportRequired { get; set; }
}
