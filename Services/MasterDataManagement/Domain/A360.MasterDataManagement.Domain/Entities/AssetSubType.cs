using MongoDB.Bson.Serialization.Attributes;
using A360.Domain.Entities;
using A360.MasterDataManagement.Domain.ValueObjects;

namespace A360.MasterDataManagement.Domain.Entities;

/// <summary>
/// A refinement of an asset type (e.g. Standby Diesel Generator under Diesel Generator), with its own specifications,
/// tagging, lifecycle and defaults. Registered assets name it in classification.asset_sub_type.
/// </summary>
public class AssetSubType : BaseEntity
{
    [BsonElement("sub_type_name")]
    public string SubTypeName { get; set; } = null!;

    [BsonElement("code")]
    public string Code { get; set; } = null!;

    // Points at an asset type in this service (master_asset_types).
    [BsonElement("asset_type")]
    public MasterDataReference AssetType { get; set; } = null!;

    // Follows the asset type: copied from it on save and when the asset type changes category.
    [BsonElement("category")]
    public MasterDataReference? Category { get; set; }

    // A sub-category of that category (a child of it in the Asset service's categories).
    [BsonElement("sub_category")]
    public MasterDataReference? SubCategory { get; set; }

    // Asset tag pattern, e.g. "DGS-{YY}-{0000}": {YYYY}/{YY} year, {MM} month, {0000} running number padded to its width.
    [BsonElement("tagging_format")]
    public string TaggingFormat { get; set; } = null!;

    [BsonElement("description")]
    public string? Description { get; set; }

    // Picture uploaded through /api/media/upload (PNG / JPG); shown instead of the icon when set.
    [BsonElement("image_url")]
    public string? ImageUrl { get; set; }

    // Name of the icon picked on the form, used when there is no image.
    [BsonElement("icon")]
    public string? Icon { get; set; }

    [BsonElement("specifications")]
    public List<AssetSpecification> Specifications { get; set; } = [];

    [BsonElement("lifecycle")]
    public AssetLifecycleSettings? Lifecycle { get; set; }

    [BsonElement("defaults")]
    public AssetDefaultSettings? Defaults { get; set; }

    [BsonElement("custom_fields")]
    public List<AssetCustomField> CustomFields { get; set; } = [];

    // The screen's other settings (tracking method, serial required, ...), kept as a JSON object.
    [BsonElement("settings_json")]
    public string? SettingsJson { get; set; }
}
