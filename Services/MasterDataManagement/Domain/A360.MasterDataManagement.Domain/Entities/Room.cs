using MongoDB.Bson.Serialization.Attributes;
using A360.Domain.Entities;
using A360.MasterDataManagement.Domain.ValueObjects;

namespace A360.MasterDataManagement.Domain.Entities;

/// <summary>
/// The lowest location level: a room on a floor, optionally inside a zone. Site → Building → Floor → (Zone) → Room.
/// Parent names are copied so the room can be shown without lookups; they are refreshed on every save.
/// </summary>
public class Room : BaseEntity
{
    [BsonElement("name")]
    public string Name { get; set; } = null!;

    [BsonElement("code")]
    public string Code { get; set; } = null!;

    [BsonElement("site")]
    public MasterDataReference? Site { get; set; }

    [BsonElement("building_id")]
    public string BuildingId { get; set; } = null!;

    [BsonElement("building_name")]
    public string BuildingName { get; set; } = null!;

    [BsonElement("floor_id")]
    public string FloorId { get; set; } = null!;

    [BsonElement("floor_name")]
    public string FloorName { get; set; } = null!;

    // Optional: the zone of the floor the room is in.
    [BsonElement("zone_id")]
    public string? ZoneId { get; set; }

    [BsonElement("zone_name")]
    public string? ZoneName { get; set; }

    // e.g. Office, Store Room, Lab, Workshop.
    [BsonElement("room_type")]
    public string? RoomType { get; set; }

    [BsonElement("description")]
    public string? Description { get; set; }

    [BsonElement("capacity")]
    public int? Capacity { get; set; }

    [BsonElement("area")]
    public double? Area { get; set; }
}
