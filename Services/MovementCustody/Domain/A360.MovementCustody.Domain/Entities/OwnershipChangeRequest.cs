using MongoDB.Bson.Serialization.Attributes;
using A360.Domain.Entities;

namespace A360.MovementCustody.Domain.Entities;

/// <summary>
/// A request to change who owns an asset (the owning department or party) and/or how it is held
/// (Company Owned, Leased, Rented, ...). It waits for approval; once Approved it becomes the asset's
/// current ownership on the Assignment / Ownership board. Before any approved change, the board shows the
/// owner and ownership type entered when the asset was registered.
/// The status is BaseEntity.Status (see <see cref="OwnershipChangeStatus"/>).
/// </summary>
[BsonIgnoreExtraElements]
public sealed class OwnershipChangeRequest : BaseEntity
{
    // e.g. "OWC-000007".
    [BsonElement("request_number")]
    public string RequestNumber { get; set; } = string.Empty;

    [BsonElement("asset_id")]
    public string AssetId { get; set; } = string.Empty;

    [BsonElement("asset_tag")]
    public string? AssetTag { get; set; }

    [BsonElement("asset_name")]
    public string? AssetName { get; set; }

    // Ownership when the request was made, copied so the request reads the same later.
    [BsonElement("from_owner")]
    public string? FromOwner { get; set; }

    [BsonElement("from_ownership_type")]
    public string? FromOwnershipType { get; set; }

    [BsonElement("to_owner")]
    public string? ToOwner { get; set; }

    [BsonElement("to_owner_id")]
    public string? ToOwnerId { get; set; }

    [BsonElement("to_ownership_type")]
    public string? ToOwnershipType { get; set; }

    [BsonElement("effective_date")]
    public DateTime EffectiveDate { get; set; }

    [BsonElement("reason")]
    public string? Reason { get; set; }

    [BsonElement("requested_by")]
    public string? RequestedBy { get; set; }

    [BsonElement("decided_by")]
    public string? DecidedBy { get; set; }

    [BsonElement("decided_at")]
    public DateTime? DecidedAt { get; set; }

    [BsonElement("decision_remarks")]
    public string? DecisionRemarks { get; set; }
}

public static class OwnershipChangeStatus
{
    public const string PendingApproval = "Pending Approval";
    public const string Approved = "Approved";
    public const string Rejected = "Rejected";
    public const string Cancelled = "Cancelled";

    public static readonly string[] All = [PendingApproval, Approved, Rejected, Cancelled];

    public static string? Normalize(string? status) =>
        All.FirstOrDefault(value => string.Equals(value, status?.Trim(), StringComparison.OrdinalIgnoreCase));
}

/// <summary>How an asset is held; same list as the Asset registration form.</summary>
public static class OwnershipTypes
{
    public static readonly string[] All = ["Company Owned", "Leased", "Rented", "Customer Owned", "Vendor Owned", "Financed"];

    public static string? Normalize(string? type) =>
        All.FirstOrDefault(value => string.Equals(value, type?.Trim(), StringComparison.OrdinalIgnoreCase));
}
