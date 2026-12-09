using MongoDB.Bson.Serialization.Attributes;
using A360.Domain.Entities;

namespace A360.Maintenance.Domain.Entities;

/// <summary>
/// One reading of an asset's meter (hours, odometer, cycles), the basis of usage-based maintenance. Recorded by hand,
/// or sent by other modules (e.g. Movement &amp; Custody at check-in) with a source reference, which is unique per source.
/// </summary>
[BsonIgnoreExtraElements]
public class MeterReading : BaseEntity
{
    /// <summary>The asset as Maintenance names it (asset tag), like work orders.</summary>
    [BsonElement("asset_id")]
    public string AssetId { get; set; } = null!;

    [BsonElement("asset_name")]
    public string? AssetName { get; set; }

    /// <summary>Running Hours, Odometer, Cycles, ...</summary>
    [BsonElement("meter")]
    public string Meter { get; set; } = null!;

    [BsonElement("value")]
    public double Value { get; set; }

    [BsonElement("unit")]
    public string? Unit { get; set; }

    [BsonElement("read_at")]
    public DateTime ReadAt { get; set; }

    [BsonElement("recorded_by")]
    public string? RecordedBy { get; set; }

    /// <summary>Manual, Movement &amp; Custody, IoT, ...</summary>
    [BsonElement("source")]
    public string Source { get; set; } = "Manual";

    /// <summary>The sender's record (e.g. a check-in number); with <see cref="Source"/> it identifies the reading, so a resend is not stored twice.</summary>
    [BsonElement("source_reference")]
    public string? SourceReference { get; set; }

    [BsonElement("remarks")]
    public string? Remarks { get; set; }
}
