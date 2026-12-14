using MongoDB.Bson.Serialization.Attributes;
using A360.Domain.Entities;

namespace A360.MovementCustody.Domain.Entities;

/// <summary>
/// A movement plan (Movement Planning): a planned site relocation or transfer with its route, dates, vehicle,
/// driver, crew, estimated cost and assets. Saved as a Draft or as Planned, then converted to a Movement Request
/// (Asset Movement) once the resources are confirmed; after that it follows the request. The status is
/// BaseEntity.Status (see <see cref="MovementPlanStatus"/>).
/// </summary>
[BsonIgnoreExtraElements]
public sealed class MovementPlan : BaseEntity
{
    // e.g. "MP-2026-0039": the count restarts every year.
    [BsonElement("plan_number")]
    public string PlanNumber { get; set; } = string.Empty;

    [BsonElement("title")]
    public string Title { get; set; } = string.Empty;

    // Site Relocation, Inter-Site Transfer, Intra-Site Move... (see MovementPlanTypes).
    [BsonElement("plan_type")]
    public string PlanType { get; set; } = string.Empty;

    // Truck, Van, Forklift... (see TransportModes).
    [BsonElement("transport_mode")]
    public string TransportMode { get; set; } = string.Empty;

    [BsonElement("from_location")]
    public PlanLocation FromLocation { get; set; } = new();

    [BsonElement("to_location")]
    public PlanLocation ToLocation { get; set; } = new();

    // Dates only (midnight UTC); the plan runs to the end of PlannedEnd.
    [BsonElement("planned_start")]
    public DateTime PlannedStart { get; set; }

    [BsonElement("planned_end")]
    public DateTime PlannedEnd { get; set; }

    // A registered vehicle (an asset of a vehicle category in Assets).
    [BsonElement("vehicle")]
    public PlanVehicle? Vehicle { get; set; }

    // A user in User Management.
    [BsonElement("driver")]
    public PlanPerson? Driver { get; set; }

    // "Sanjay Patil, Riggers ×2": one entry per name; a user id when the name matched a user.
    [BsonElement("crew")]
    public List<PlanPerson> Crew { get; set; } = [];

    [BsonElement("estimated_cost")]
    public decimal EstimatedCost { get; set; }

    [BsonElement("currency")]
    public string Currency { get; set; } = "INR";

    // The assets to move (optional while planning; required to convert).
    [BsonElement("assets")]
    public List<MovementAsset> Assets { get; set; } = [];

    [BsonElement("notes")]
    public string? Notes { get; set; }

    [BsonElement("planned_by")]
    public string? PlannedBy { get; set; }

    [BsonElement("planned_at")]
    public DateTime? PlannedAt { get; set; }

    // The Movement Request made from this plan.
    [BsonElement("movement_id")]
    public string? MovementId { get; set; }

    [BsonElement("movement_number")]
    public string? MovementNumber { get; set; }

    [BsonElement("movement_type")]
    public string? MovementType { get; set; }

    [BsonElement("converted_by")]
    public string? ConvertedBy { get; set; }

    [BsonElement("converted_at")]
    public DateTime? ConvertedAt { get; set; }

    [BsonElement("completed_at")]
    public DateTime? CompletedAt { get; set; }

    [BsonElement("cancelled_by")]
    public string? CancelledBy { get; set; }

    [BsonElement("cancelled_at")]
    public DateTime? CancelledAt { get; set; }

    [BsonElement("cancel_reason")]
    public string? CancelReason { get; set; }
}

/// <summary>A site and a place in it ("Site › Building › Zone"), checked against Master Data.</summary>
public sealed class PlanLocation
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

    [BsonElement("location_path")]
    public string LocationPath { get; set; } = string.Empty;
}

public sealed class PlanVehicle
{
    // AssetRegistration _id.
    [BsonElement("asset_id")]
    public string AssetId { get; set; } = string.Empty;

    [BsonElement("asset_code")]
    public string? AssetCode { get; set; }

    [BsonElement("name")]
    public string? Name { get; set; }

    [BsonElement("registration")]
    public string? Registration { get; set; }

    [BsonElement("asset_type")]
    public string? AssetType { get; set; }
}

public sealed class PlanPerson
{
    [BsonElement("user_id")]
    public string? UserId { get; set; }

    [BsonElement("name")]
    public string Name { get; set; } = string.Empty;

    [BsonElement("count")]
    public int Count { get; set; } = 1;
}

public static class MovementPlanStatus
{
    public const string Draft = "Draft";
    public const string Planned = "Planned";
    public const string Converted = "Converted";
    public const string Completed = "Completed";
    public const string Rejected = "Rejected";
    public const string Cancelled = "Cancelled";

    public static readonly IReadOnlyList<string> All = [Draft, Planned, Converted, Completed, Rejected, Cancelled];

    /// <summary>Plans that book their assets, vehicle, driver and crew.</summary>
    public static readonly IReadOnlyList<string> Booking = [Planned, Converted];

    /// <summary>Plans counted in "Est. Cost (active plans)".</summary>
    public static readonly IReadOnlyList<string> Active = [Draft, Planned, Converted];
}

public static class MovementPlanTypes
{
    public const string SiteRelocation = "Site Relocation";
    public const string InterSiteTransfer = "Inter-Site Transfer";
    public const string IntraSiteMove = "Intra-Site Move";
    public const string ProjectDeployment = "Project Deployment";
    public const string MaintenanceTransfer = "Maintenance Transfer";
    public const string DisposalRemoval = "Disposal Removal";

    public static readonly IReadOnlyList<string> All =
        [SiteRelocation, InterSiteTransfer, IntraSiteMove, ProjectDeployment, MaintenanceTransfer, DisposalRemoval];
}

public static class TransportModes
{
    public const string Truck = "Truck";
    public const string Van = "Van";
    public const string Trailer = "Trailer";
    public const string Forklift = "Forklift";
    public const string Crane = "Crane";
    public const string HandCarry = "Hand Carry";
    public const string Courier = "Courier";
    public const string ThirdPartyLogistics = "Third-party Logistics";

    public static readonly IReadOnlyList<string> All = [Truck, Van, Trailer, Forklift, Crane, HandCarry, Courier, ThirdPartyLogistics];

    /// <summary>Modes that use one of our vehicles and a driver.</summary>
    public static readonly IReadOnlyList<string> NeedVehicle = [Truck, Van, Trailer, Forklift, Crane];
}
