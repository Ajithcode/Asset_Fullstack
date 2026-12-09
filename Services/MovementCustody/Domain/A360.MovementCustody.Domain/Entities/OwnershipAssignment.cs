using MongoDB.Bson.Serialization.Attributes;
using A360.Domain.Entities;

namespace A360.MovementCustody.Domain.Entities;

/// <summary>
/// Who an asset is assigned to (its owner) for a period: a user, a department, a location or a vendor.
/// One record per asset; assigning several assets at once creates one record for each. An asset has at most
/// one Active assignment at a time. The status is BaseEntity.Status (see <see cref="OwnershipAssignmentStatus"/>);
/// "Expired" is worked out when read, from EffectiveTo.
/// </summary>
[BsonIgnoreExtraElements]
public sealed class OwnershipAssignment : BaseEntity
{
    // e.g. "ASN-000021".
    [BsonElement("assignment_number")]
    public string AssignmentNumber { get; set; } = string.Empty;

    [BsonElement("asset_id")]
    public string AssetId { get; set; } = string.Empty;

    [BsonElement("asset_tag")]
    public string? AssetTag { get; set; }

    [BsonElement("asset_name")]
    public string? AssetName { get; set; }

    // See OwnershipAssignmentTypes, e.g. "User".
    [BsonElement("assignment_type")]
    public string AssignmentType { get; set; } = string.Empty;

    [BsonElement("assigned_to")]
    public OwnershipAssignee AssignedTo { get; set; } = new();

    [BsonElement("effective_from")]
    public DateTime EffectiveFrom { get; set; }

    // Null when open ended.
    [BsonElement("effective_to")]
    public DateTime? EffectiveTo { get; set; }

    [BsonElement("remarks")]
    public string? Remarks { get; set; }

    [BsonElement("assigned_by")]
    public string? AssignedBy { get; set; }

    [BsonElement("released_by")]
    public string? ReleasedBy { get; set; }

    [BsonElement("released_at")]
    public DateTime? ReleasedAt { get; set; }

    [BsonElement("release_remarks")]
    public string? ReleaseRemarks { get; set; }

    // Set when this assignment replaced another one through Reassign; that one was released at the same time.
    [BsonElement("previous_assignment_id")]
    public string? PreviousAssignmentId { get; set; }

    [BsonElement("is_reassignment")]
    public bool IsReassignment { get; set; }
}

/// <summary>The user, department, location or vendor the asset is assigned to; the name is copied when saved.</summary>
public sealed class OwnershipAssignee
{
    [BsonElement("id")]
    public string? Id { get; set; }

    [BsonElement("code")]
    public string? Code { get; set; }

    [BsonElement("name")]
    public string Name { get; set; } = string.Empty;
}

public static class OwnershipAssignmentStatus
{
    public const string Active = "Active";
    public const string Released = "Released";

    // Not stored: an Active assignment past its EffectiveTo date.
    public const string Expired = "Expired";

    public static readonly string[] All = [Active, Released, Expired];
}

public static class OwnershipAssignmentTypes
{
    public static readonly string[] All = ["User", "Department", "Location", "Vendor"];

    /// <summary>Standard spelling, e.g. "user" as "User"; null when not recognised.</summary>
    public static string? Normalize(string? type) =>
        All.FirstOrDefault(value => string.Equals(value, type?.Trim(), StringComparison.OrdinalIgnoreCase));
}
