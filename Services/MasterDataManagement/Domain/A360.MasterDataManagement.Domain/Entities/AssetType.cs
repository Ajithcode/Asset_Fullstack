using MongoDB.Bson.Serialization.Attributes;
using A360.Domain.Entities;
using A360.MasterDataManagement.Domain.ValueObjects;

namespace A360.MasterDataManagement.Domain.Entities;

public class AssetType : BaseEntity
{
    [BsonElement("asset_type_name")]
    public string AssetTypeName { get; set; } = null!;

    [BsonElement("code")]
    public string Code { get; set; } = null!;

    // Points at an asset category in this service.
    [BsonElement("category")]
    public MasterDataReference? Category { get; set; }

    [BsonElement("asset_class")]
    public string? AssetClass { get; set; }

    [BsonElement("description")]
    public string? Description { get; set; }

    [BsonElement("depreciation_method")]
    public string? DepreciationMethod { get; set; }

    // Useful life in years.
    [BsonElement("default_lifetime")]
    public int? DefaultLifetime { get; set; }

    // Picture uploaded through /api/media/upload (PNG / JPG); shown instead of the icon when set.
    [BsonElement("image_url")]
    public string? ImageUrl { get; set; }

    // Name of the icon picked on the form, used when there is no image.
    [BsonElement("icon")]
    public string? Icon { get; set; }

    [BsonElement("classification")]
    public AssetTypeClassification? Classification { get; set; }

    // Tabs; default lifetime and depreciation method above stay the source for those two values.
    [BsonElement("lifecycle")]
    public AssetLifecycleSettings? Lifecycle { get; set; }

    [BsonElement("financial")]
    public AssetFinancialSettings? Financial { get; set; }

    [BsonElement("defaults")]
    public AssetDefaultSettings? Defaults { get; set; }

    [BsonElement("custom_fields")]
    public List<AssetCustomField> CustomFields { get; set; } = [];
}

/// <summary>Classification tab (category and asset class are kept on the asset type itself).</summary>
public class AssetTypeClassification
{
    // A sub-category (a child of the asset type's category in the Asset service's categories).
    [BsonElement("sub_category")]
    public MasterDataReference? SubCategory { get; set; }

    [BsonElement("criticality")]
    public string? Criticality { get; set; }

    // e.g. Serialized, Bulk / Quantity, RFID, Barcode.
    [BsonElement("tracking_method")]
    public string? TrackingMethod { get; set; }

    [BsonElement("is_movable")]
    public bool IsMovable { get; set; }

    [BsonElement("is_critical_asset")]
    public bool IsCriticalAsset { get; set; }

    // Numbering for assets of this type, e.g. prefix "GEN" and format "{PREFIX}-{YYYY}-{SEQ:4}".
    [BsonElement("tag_prefix")]
    public string? TagPrefix { get; set; }

    [BsonElement("numbering_format")]
    public string? NumberingFormat { get; set; }
}
