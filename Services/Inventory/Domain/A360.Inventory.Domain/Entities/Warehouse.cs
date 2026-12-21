using MongoDB.Bson.Serialization.Attributes;
using A360.Domain.Entities;

namespace A360.Inventory.Domain.Entities;

/// <summary>A store that holds stock: main store, site store, satellite crib, transit or quarantine area.</summary>
public class Warehouse : BaseEntity
{
    [BsonElement("code")]
    public string Code { get; set; } = null!;

    [BsonElement("name")]
    public string Name { get; set; } = null!;

    /// <summary>Central Warehouse, Regional Warehouse, Main Store, Site Store, Satellite Store, Transit, Quarantine.</summary>
    [BsonElement("warehouse_type")]
    public string? WarehouseType { get; set; }

    [BsonElement("site")]
    public string? Site { get; set; }

    [BsonElement("location_id")]
    public string? LocationId { get; set; }

    [BsonElement("location_name")]
    public string? LocationName { get; set; }

    [BsonElement("address")]
    public string? Address { get; set; }

    [BsonElement("manager_name")]
    public string? ManagerName { get; set; }

    [BsonElement("contact_phone")]
    public string? ContactPhone { get; set; }

    [BsonElement("description")]
    public string? Description { get; set; }

    /// <summary>Storage volume the warehouse can hold, in m³.</summary>
    [BsonElement("capacity_volume")]
    public double? CapacityVolume { get; set; }

    /// <summary>Number of item units the warehouse can hold.</summary>
    [BsonElement("capacity_items")]
    public double? CapacityItems { get; set; }

    [BsonElement("image_url")]
    public string? ImageUrl { get; set; }
}
