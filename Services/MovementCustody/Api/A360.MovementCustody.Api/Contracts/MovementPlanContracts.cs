using A360.MovementCustody.Domain.Entities;

namespace A360.MovementCustody.Api.Contracts;

/// <summary>New Movement Plan (POST) and edit (PUT): "Save as Draft" or "Save as Planned".</summary>
/// <param name="FromSiteId">Site _id or code (Master Data); optional when From Location starts with the site.</param>
/// <param name="FromLocation">"Site › Building › Zone": each part must be a building, floor or zone of the site.</param>
/// <param name="VehicleId">A vehicle: asset _id, registration id or tag of a vehicle category (Assets).</param>
/// <param name="DriverId">User id, username or email (User Management).</param>
/// <param name="Crew">Comma separated, e.g. "Sanjay Patil, Riggers ×2".</param>
/// <param name="AssetIds">Assets to move: _id, registration id or tag. Optional while planning, required to convert.</param>
/// <param name="SaveAs">Draft or Planned (default). Planned refuses plans with conflicts.</param>
public sealed record MovementPlanRequest(
    string? Title,
    string? PlanType,
    string? TransportMode,
    string? FromSiteId,
    string? FromLocation,
    string? ToSiteId,
    string? ToLocation,
    DateTime? PlannedStart,
    DateTime? PlannedEnd,
    string? VehicleId = null,
    string? DriverId = null,
    string? Crew = null,
    decimal? EstimatedCost = null,
    List<string>? AssetIds = null,
    string? Notes = null,
    string? SaveAs = null,
    string? ClientId = null);

public sealed record CancelPlanRequest(string? Reason);

/// <param name="Kind">Asset, Vehicle, Driver or Crew.</param>
/// <param name="Reference">The plan, movement, check-out, reservation or transfer that clashes, when there is one.</param>
public sealed record PlanConflict(string Kind, string Subject, string Message, string? Reference);

public sealed record PlanConflictsResponse(bool HasConflicts, IReadOnlyList<PlanConflict> Conflicts);

public sealed record MovementPlanResponse(
    string Id,
    string PlanNumber,
    string Title,
    string Status,
    string PlanType,
    string TransportMode,
    PlanLocation FromLocation,
    PlanLocation ToLocation,
    DateTime PlannedStart,
    DateTime PlannedEnd,
    int DurationDays,
    PlanVehicle? Vehicle,
    PlanPerson? Driver,
    List<PlanPerson> Crew,
    int CrewSize,
    decimal EstimatedCost,
    string Currency,
    List<MovementAsset> Assets,
    string? Notes,
    bool ReadyToConvert,
    IReadOnlyList<string> MissingForConversion,
    string? MovementId,
    string? MovementNumber,
    string? MovementType,
    string? MovementStatus,
    string? PlannedBy,
    DateTime? PlannedAt,
    string? ConvertedBy,
    DateTime? ConvertedAt,
    DateTime? CompletedAt,
    DateTime? CancelledAt,
    string? CancelReason,
    string? CreatedBy,
    DateTime? CreatedAt,
    DateTime? UpdatedAt);

public sealed record MovementPlanOptionsResponse(
    IReadOnlyList<string> PlanTypes,
    IReadOnlyList<string> TransportModes,
    IReadOnlyList<string> ModesNeedingVehicle,
    IReadOnlyList<string> Statuses,
    IReadOnlyDictionary<string, string> MovementTypeByPlanType,
    IReadOnlyList<string> VehicleCategories,
    string Currency,
    int MaxDurationDays);

/// <param name="PlannedNext">Planned or converted plans starting in the next <paramref name="Days"/> days.</param>
/// <param name="EstimatedCostActive">Draft, planned and converted plans.</param>
public sealed record MovementPlanSummaryResponse(
    int Days,
    int PlannedNext,
    decimal EstimatedCostActive,
    string Currency,
    int ConvertedToRequests,
    int Completed,
    IReadOnlyDictionary<string, int> ByStatus);

/// <summary>A plan on the Week / Month calendar.</summary>
public sealed record PlanCalendarEvent(
    string Id, string PlanNumber, string Title, string Status, string PlanType, DateTime Start, DateTime End,
    string FromLabel, string ToLabel, int AssetCount, string? VehicleName, string? DriverName);

/// <summary>An entry of the From / To Location list: "Site › Building › Zone".</summary>
public sealed record PlanLocationOption(string Kind, string Id, string? Code, string Path, string? BuildingName, string? FloorName);

/// <summary>A vehicle for the Vehicle list, with whether it is free for the dates.</summary>
public sealed record PlanVehicleOption(
    string Id, string Code, string? Name, string? Tag, string? AssetType, string? Status, bool Available, IReadOnlyList<string> Conflicts);

/// <summary>A user for the Driver list, with whether they are free for the dates.</summary>
public sealed record PlanDriverOption(string UserId, string Name, string? Department, string? JobTitle, bool Available, string? BookedOn);
