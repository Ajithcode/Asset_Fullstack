using MongoDB.Bson.Serialization.Attributes;
using A360.Domain.Entities;
using A360.MasterDataManagement.Domain.ValueObjects;

namespace A360.MasterDataManagement.Domain.Entities;

public class AssetModel : BaseEntity
{
    [BsonElement("model_name")]
    public string ModelName { get; set; } = null!;

    [BsonElement("model_code")]
    public string ModelCode { get; set; } = null!;

    // Manufacturer, asset type and category all point at records in this service.
    [BsonElement("manufacturer")]
    public MasterDataReference? Manufacturer { get; set; }

    [BsonElement("asset_type")]
    public MasterDataReference? AssetType { get; set; }

    [BsonElement("category")]
    public MasterDataReference? Category { get; set; }

    // Sub-category (a child of Category in the Asset service's categories), as on Asset Registration
    [BsonElement("sub_category")]
    public MasterDataReference? SubCategory { get; set; }

    [BsonElement("description")]
    public string? Description { get; set; }

    // Useful life in years, as text (the Lifecycle (Years) column).
    [BsonElement("lifecycle")]
    public string? Lifecycle { get; set; }

    // Picture uploaded through /api/media/upload (PNG / JPG).
    [BsonElement("image_url")]
    public string? ImageUrl { get; set; }

    [BsonElement("specifications")]
    public List<AssetSpecification> Specifications { get; set; } = [];

    [BsonElement("lifecycle_settings")]
    public AssetLifecycleSettings? LifecycleSettings { get; set; }

    [BsonElement("financial")]
    public AssetFinancialSettings? Financial { get; set; }

    [BsonElement("defaults")]
    public AssetDefaultSettings? Defaults { get; set; }

    [BsonElement("maintenance_strategy")]
    public string? MaintenanceStrategy { get; set; }

    [BsonElement("procurement_type")]
    public string? ProcurementType { get; set; }

    [BsonElement("subcategories")]
    public List<string> Subcategories { get; set; } = [];

    [BsonElement("tagging_format")]
    public string? TaggingFormat { get; set; }

    [BsonElement("tracking_method")]
    public string? TrackingMethod { get; set; }

    [BsonElement("serial_required")]
    public bool SerialRequired { get; set; }

    [BsonElement("assignable")]
    public bool Assignable { get; set; }
}
