using MongoDB.Bson.Serialization.Attributes;
using A360.Domain.Entities;

namespace A360.MovementCustody.Domain.Entities;

/// <summary>
/// A request to move one or more assets from one location to another, e.g. between rooms, sites, or out to a vendor
/// for repair. Moves through Requested -> Approved -> In Transit -> Received; it can be Rejected while Requested and
/// Cancelled before it is received. The lifecycle status is BaseEntity.Status (see <see cref="AssetMovementStatus"/>).
/// </summary>
[BsonIgnoreExtraElements]
public sealed class AssetMovement : BaseEntity
{
    // e.g. "MR-2026-0118" (older records: "MOV-000012").
    [BsonElement("movement_number")]
    public string MovementNumber { get; set; } = string.Empty;

    // See AssetMovementTypes, e.g. "Internal Transfer".
    [BsonElement("movement_type")]
    public string MovementType { get; set; } = string.Empty;

    [BsonElement("assets")]
    public List<MovementAsset> Assets { get; set; } = [];

    [BsonElement("from_location")]
    public MovementLocation FromLocation { get; set; } = new();

    [BsonElement("to_location")]
    public MovementLocation ToLocation { get; set; } = new();

    [BsonElement("reason")]
    public string? Reason { get; set; }

    // "Low", "Normal", "High" or "Urgent".
    [BsonElement("priority")]
    public string? Priority { get; set; }

    [BsonElement("requested_by")]
    public string? RequestedBy { get; set; }

    [BsonElement("requested_at")]
    public DateTime? RequestedAt { get; set; }

    // Display name entered in "Requested By"; RequestedBy is the signed-in user name.
    [BsonElement("requested_by_name")]
    public string? RequestedByName { get; set; }

    // e.g. "Transfer CNC machines to Line-02".
    [BsonElement("title")]
    public string? Title { get; set; }

    [BsonElement("business_unit")]
    public MovementBusinessUnit? BusinessUnit { get; set; }

    // The date the assets are needed at the destination.
    [BsonElement("required_by")]
    public DateTime? RequiredBy { get; set; }

    // Approval levels in order, e.g. Operations Head then Asset Manager; made when the request is submitted.
    // Empty on requests made before levels existed: one approval then decides.
    [BsonElement("approval_steps")]
    public List<MovementApprovalStep> ApprovalSteps { get; set; } = [];

    [BsonElement("scheduled_date")]
    public DateTime? ScheduledDate { get; set; }

    [BsonElement("approved_by")]
    public string? ApprovedBy { get; set; }

    [BsonElement("approved_at")]
    public DateTime? ApprovedAt { get; set; }

    [BsonElement("rejection_reason")]
    public string? RejectionReason { get; set; }

    [BsonElement("dispatched_by")]
    public string? DispatchedBy { get; set; }

    [BsonElement("dispatched_at")]
    public DateTime? DispatchedAt { get; set; }

    // Courier, vehicle or person carrying the assets.
    [BsonElement("carrier")]
    public string? Carrier { get; set; }

    [BsonElement("tracking_reference")]
    public string? TrackingReference { get; set; }

    [BsonElement("received_by")]
    public string? ReceivedBy { get; set; }

    [BsonElement("received_at")]
    public DateTime? ReceivedAt { get; set; }

    // Condition noted on arrival, e.g. "Good", "Damaged".
    [BsonElement("received_condition")]
    public string? ReceivedCondition { get; set; }

    [BsonElement("cancellation_reason")]
    public string? CancellationReason { get; set; }

    [BsonElement("remarks")]
    public string? Remarks { get; set; }

    [BsonElement("attachments")]
    public List<MovementAttachment> Attachments { get; set; } = [];
}

/// <summary>An asset being moved, copied when the movement is saved so it can be shown without loading the asset.</summary>
public sealed class MovementAsset
{
    [BsonElement("asset_id")]
    public string AssetId { get; set; } = string.Empty;

    [BsonElement("asset_tag")]
    public string? AssetTag { get; set; }

    [BsonElement("asset_name")]
    public string? AssetName { get; set; }

    [BsonElement("serial_number")]
    public string? SerialNumber { get; set; }

    [BsonElement("category")]
    public string? Category { get; set; }

    // Condition when the movement was requested.
    [BsonElement("condition")]
    public string? Condition { get; set; }
}

public sealed class MovementLocation
{
    [BsonElement("site_id")]
    public string? SiteId { get; set; }

    [BsonElement("site_name")]
    public string? SiteName { get; set; }

    [BsonElement("building_id")]
    public string? BuildingId { get; set; }

    [BsonElement("building_name")]
    public string? BuildingName { get; set; }

    [BsonElement("floor_id")]
    public string? FloorId { get; set; }

    [BsonElement("floor_name")]
    public string? FloorName { get; set; }

    [BsonElement("zone_id")]
    public string? ZoneId { get; set; }

    [BsonElement("zone_name")]
    public string? ZoneName { get; set; }

    [BsonElement("room_id")]
    public string? RoomId { get; set; }

    [BsonElement("room_name")]
    public string? RoomName { get; set; }

    // Free text for places outside the location hierarchy, e.g. a vendor's workshop address.
    [BsonElement("address")]
    public string? Address { get; set; }

    // Built on the server from the level names, e.g. "Head Office > Block A > Floor 2 > IT-204".
    [BsonElement("location_path")]
    public string? LocationPath { get; set; }
}

/// <summary>The business unit picked from Master Data; the name is copied when saved.</summary>
public sealed class MovementBusinessUnit
{
    [BsonElement("id")]
    public string? Id { get; set; }

    [BsonElement("code")]
    public string? Code { get; set; }

    [BsonElement("name")]
    public string Name { get; set; } = string.Empty;
}

/// <summary>One approval level. Only the level whose Status is Pending can be acted on.</summary>
public sealed class MovementApprovalStep
{
    [BsonElement("level")]
    public int Level { get; set; }

    // e.g. "Operations Head".
    [BsonElement("role")]
    public string Role { get; set; } = string.Empty;

    // When set, only this user (user name as in the sign-in token) may act on the level.
    [BsonElement("user_name")]
    public string? UserName { get; set; }

    [BsonElement("name")]
    public string? Name { get; set; }

    // See MovementApprovalStepStatus.
    [BsonElement("status")]
    public string Status { get; set; } = MovementApprovalStepStatus.Waiting;

    [BsonElement("acted_by")]
    public string? ActedBy { get; set; }

    [BsonElement("acted_at")]
    public DateTime? ActedAt { get; set; }

    [BsonElement("remarks")]
    public string? Remarks { get; set; }
}

public static class MovementApprovalStepStatus
{
    // Not this level's turn yet.
    public const string Waiting = "Waiting";
    public const string Pending = "Pending";
    public const string Approved = "Approved";
    public const string Rejected = "Rejected";
    // Never reached, because the request was rejected or cancelled first.
    public const string Skipped = "Skipped";
}

/// <summary>A file uploaded through the Media service: gate pass, delivery note, photos.</summary>
public sealed class MovementAttachment
{
    [BsonElement("file_name")]
    public string FileName { get; set; } = string.Empty;

    [BsonElement("file_url")]
    public string FileUrl { get; set; } = string.Empty;

    [BsonElement("content_type")]
    public string? ContentType { get; set; }

    [BsonElement("file_size")]
    public long? FileSize { get; set; }
}

public static class AssetMovementStatus
{
    // Being filled in through the Create Movement Request steps; not yet submitted. Seen only by its creator.
    public const string Draft = "Draft";
    public const string Requested = "Requested";
    public const string Approved = "Approved";
    public const string Rejected = "Rejected";
    public const string InTransit = "In Transit";
    public const string Received = "Received";
    public const string Cancelled = "Cancelled";

    public static readonly string[] All = [Draft, Requested, Approved, Rejected, InTransit, Received, Cancelled];
}

public static class AssetMovementTypes
{
    public static readonly string[] All =
    [
        "Transfer",
        "Relocation",
        "Deployment",
        "Inter-Site Transfer",
        "Repair / Service",
        "Loan",
        "Return",
        "Disposal"
    ];
}
