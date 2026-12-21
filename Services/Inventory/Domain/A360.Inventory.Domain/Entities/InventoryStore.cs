using MongoDB.Bson.Serialization.Attributes;
using A360.Domain.Entities;

namespace A360.Inventory.Domain.Entities;

/// <summary>A store inside a warehouse (Spare Parts Store, Consumables Store …), the level between a warehouse and its bins.</summary>
public class InventoryStore : BaseEntity
{
    [BsonElement("warehouse_id")]
    public string WarehouseId { get; set; } = null!;

    [BsonElement("warehouse_code")]
    public string? WarehouseCode { get; set; }

    /// <summary>ST-01, ST-02 …, unique per client.</summary>
    [BsonElement("code")]
    public string Code { get; set; } = null!;

    [BsonElement("name")]
    public string Name { get; set; } = null!;

    /// <summary>General Store, Spare Parts Store, Consumables Store, Tool Crib, Hazardous Store, Cold Store, Quarantine Store.</summary>
    [BsonElement("store_type")]
    public string? StoreType { get; set; }

    [BsonElement("in_charge")]
    public string? InCharge { get; set; }

    [BsonElement("description")]
    public string? Description { get; set; }
}
