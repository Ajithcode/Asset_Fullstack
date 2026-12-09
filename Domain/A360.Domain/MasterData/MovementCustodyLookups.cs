using MongoDB.Bson.Serialization.Attributes;
using A360.Domain.Entities;

namespace A360.Domain.MasterData;

/// <summary>
/// Shared contract for the Movement &amp; Custody pick lists owned by Master Data Management: movement types, custody
/// types and reason codes. One shape, one collection per list. Movement &amp; Custody reads them and stores the code
/// (plus the name as a snapshot on history records).
/// </summary>
public static class MovementCustodyLookupLists
{
    public const string MovementTypes = "master_movement_types";
    public const string CustodyTypes = "master_custody_types";
    public const string ReasonCodes = "master_reason_codes";

    /// <summary>What a reason code can be used for (ReasonCode.AppliesTo).</summary>
    public static readonly string[] ReasonUses =
    [
        "Movement", "Check-Out", "Check-In", "Reservation", "Custody", "Extension", "Release",
        "Cancellation", "Rejection", "Ownership Change", "Exception"
    ];
}

/// <summary>One entry of a Movement &amp; Custody pick list. Status (Active / Inactive) is in BaseEntity.Status.</summary>
[BsonIgnoreExtraElements]
public class MovementCustodyLookup : BaseEntity
{
    [BsonElement("name")]
    public string Name { get; set; } = string.Empty;

    // Unique per client, upper case, e.g. MT-TRANSFER.
    [BsonElement("code")]
    public string Code { get; set; } = string.Empty;

    [BsonElement("description")]
    public string? Description { get; set; }

    [BsonElement("sort_order")]
    public int SortOrder { get; set; }

    // Reason codes only: the uses of MovementCustodyLookupLists.ReasonUses this reason is offered for; empty = all.
    [BsonElement("applies_to")]
    public List<string> AppliesTo { get; set; } = [];

    // Reason codes: free-text remarks must be added when this reason is chosen (e.g. "Other").
    [BsonElement("requires_remarks")]
    public bool RequiresRemarks { get; set; }

    // Movement types: assets leave the site, so a gate pass applies.
    [BsonElement("off_site")]
    public bool OffSite { get; set; }

    // Pre-selected in forms; at most one per list and client.
    [BsonElement("is_default")]
    public bool IsDefault { get; set; }
}
