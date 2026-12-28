using MongoDB.Bson.Serialization.Attributes;
using A360.Domain.Entities;

namespace A360.Asset.Domain.Entities;

/// <summary>A model of an asset type (e.g. "C250 D6E" by Caterpillar for "Generator").</summary>
/// <remarks>Status (Active/Inactive) is kept in BaseEntity.Status.</remarks>
[BsonIgnoreExtraElements]
public sealed class AssetModel : BaseEntity
{
    [BsonElement("asset_type_id")]
    public string AssetTypeId { get; set; } = string.Empty;

    [BsonElement("model_name")]
    public string ModelName { get; set; } = string.Empty;

    [BsonElement("model_code")]
    public string ModelCode { get; set; } = string.Empty;

    // Manufacturers are kept in the Master Management service; the id links to it and the name is kept as selected.
    [BsonElement("manufacturer_id")]
    public string? ManufacturerId { get; set; }

    [BsonElement("manufacturer_name")]
    public string ManufacturerName { get; set; } = string.Empty;

    // Key specifications shown on the model card, e.g. "Rated Power" = "250 kVA".
    [BsonElement("specs")]
    public List<AssetModelSpec> Specs { get; set; } = [];

    // Defaults copied to an asset registered with this model; each can be overridden on the asset.
    [BsonElement("warranty_months")]
    public int? WarrantyMonths { get; set; }

    [BsonElement("useful_life_years")]
    public int? UsefulLifeYears { get; set; }

    // Date the manufacturer stops supporting the model.
    [BsonElement("end_of_support")]
    public DateTime? EndOfSupport { get; set; }

    [BsonElement("component_template")]
    public string? ComponentTemplate { get; set; }

    [BsonElement("maintenance_template")]
    public string? MaintenanceTemplate { get; set; }

    [BsonElement("inspection_template")]
    public string? InspectionTemplate { get; set; }

    // Meters an asset of this model tracks (run hours, energy, ...).
    [BsonElement("meters")]
    public List<AssetModelMeter> Meters { get; set; } = [];

    // Sensor types the model supports, e.g. "Temperature", "Vibration".
    [BsonElement("sensors")]
    public List<string> Sensors { get; set; } = [];
}

[BsonIgnoreExtraElements]
public sealed class AssetModelSpec
{
    [BsonElement("label")]
    public string Label { get; set; } = string.Empty;

    [BsonElement("value")]
    public string? Value { get; set; }
}

[BsonIgnoreExtraElements]
public sealed class AssetModelMeter
{
    [BsonElement("name")]
    public string Name { get; set; } = string.Empty;

    [BsonElement("unit")]
    public string? Unit { get; set; }
}
