using A360.MovementCustody.Domain.Entities;
using A360.MovementCustody.Repository.Repositories;

namespace A360.MovementCustody.Api.Contracts;

/// <summary>
/// Status column. Located, Stale, Not Located and Not Tracked do not overlap and add up to all assets;
/// In Movement is a Located asset whose place changed in the last few minutes.
/// </summary>
public static class CurrentLocationStatus
{
    public const string Located = "Located";
    public const string InMovement = "In Movement";
    // Shown as "Last Seen > 24h" (the asset type's freshness).
    public const string Stale = "Stale";
    // Has a tag but was never heard and never verified.
    public const string NotLocated = "Not Located";
    // No tag mapped and never verified: only the registered location is known.
    public const string NotTracked = "Not Tracked";

    public static readonly string[] All = [Located, InMovement, Stale, NotLocated, NotTracked];
}

public static class MovementStatuses
{
    public const string Moving = "Moving";
    public const string Stationary = "Stationary";
    public const string Unknown = "Unknown";
}

/// <summary>Filters of the screen. Every filter is optional; a value starting with "All" counts as no filter.</summary>
/// <param name="Location">A location or the start of one: "Plant A" matches "Plant A › Shop Floor › Line-02".</param>
/// <param name="Custodian">Custodian name.</param>
/// <param name="Status">Located, In Movement, Stale (or "Last Seen &gt; 24h"), Not Located or Not Tracked.</param>
/// <param name="Search">Asset ID, name, serial number or tag.</param>
/// <param name="Sort">lastSeen (default, newest first), asset or location.</param>
public sealed record CurrentLocationQuery(
    string? AssetType,
    string? Category,
    string? Location,
    string? Custodian,
    string? Status,
    string? Search,
    string? Sort,
    string? ClientId);

/// <summary>The cards. Located + Stale + NotLocated + NotTracked = TotalAssets; InMovement and UnderCustody overlap them.</summary>
/// <param name="LocatedPercent">Located out of all assets.</param>
/// <param name="TrackedAssets">Assets with a tag mapped or a location verified by a person.</param>
/// <param name="LocatedOfTrackedPercent">Located out of tracked assets.</param>
/// <param name="LocationMismatches">Located assets seen at another site than the one they are registered at.</param>
public sealed record CurrentLocationSummaryResponse(
    int TotalAssets,
    int Located,
    decimal LocatedPercent,
    int Stale,
    int NotLocated,
    int NotTracked,
    int InMovement,
    int UnderCustody,
    int TrackedAssets,
    decimal LocatedOfTrackedPercent,
    int LocationMismatches,
    int FreshnessHours);

public sealed record CurrentLocationFiltersResponse(
    IReadOnlyList<string> AssetTypes,
    IReadOnlyList<string> Categories,
    IReadOnlyList<string> Locations,
    IReadOnlyList<string> Custodians,
    IReadOnlyList<string> Statuses);

/// <summary>One table row.</summary>
/// <param name="CurrentLocation">Where the asset was last seen or verified; its registered location when neither.</param>
/// <param name="LocationSource">The tag technology (BLE, RFID…), the verification method (Manual, Barcode…), or Registered.</param>
/// <param name="RegisteredLocation">Where the asset is registered (Asset Registration), i.e. where it is expected.</param>
/// <param name="LocationMismatch">Seen at another site than the registered one.</param>
/// <param name="StatusLabel">Status as shown, e.g. "Last Seen &gt; 24h".</param>
public sealed record CurrentLocationRow(
    string AssetId,
    string AssetCode,
    string? AssetTag,
    string? AssetName,
    string? Category,
    string? AssetType,
    string? Model,
    string? SerialNumber,
    IReadOnlyList<string> TagIds,
    string? CurrentLocation,
    string LocationSource,
    string? RegisteredLocation,
    bool LocationMismatch,
    string? Custodian,
    string? CustodyId,
    DateTime? LastSeenAt,
    string Status,
    string StatusLabel,
    string MovementStatus,
    DateTime? PlaceSince,
    string? FloorPlanId,
    string? ZoneName,
    // Tracking & IoT device health and GPS: Online / Idle / Offline / Unknown, battery OK / Low / Critical
    string? Connectivity = null,
    double? Battery = null,
    string? BatteryState = null,
    double? Latitude = null,
    double? Longitude = null,
    double? SpeedKmh = null);

public sealed record CurrentLocationPageResponse(
    IReadOnlyList<CurrentLocationRow> Rows,
    int Page,
    int PageSize,
    int TotalCount,
    int TotalPages);

/// <summary>Map View / Floor Plan tabs: one floor plan with the located assets on it.</summary>
/// <param name="FloorPlans">Floor plans that have located assets (the floor dropdown), most assets first.</param>
/// <param name="Markers">Assets on the chosen floor, at the position of the gateway that heard them (zone level).</param>
public sealed record CurrentLocationMapResponse(
    IReadOnlyList<RouteFloorOption> FloorPlans,
    string? FloorPlanId,
    FloorPlanMap? Map,
    IReadOnlyList<CurrentLocationMarker> Markers);

public sealed record CurrentLocationMarker(
    string AssetId,
    string AssetCode,
    string? AssetName,
    double X,
    double Y,
    string? ZoneName,
    string Status,
    DateTime? LastSeenAt);

/// <summary>Asset Details panel.</summary>
/// <param name="CustodyStatus">In Custody, Checked-Out or Not In Custody.</param>
/// <param name="Movement">e.g. "Stationary (since 30d)" or "Moving".</param>
/// <param name="Tracking">The latest tag reading, when the asset was heard.</param>
/// <param name="Verification">The latest location verified by a person, if any.</param>
/// <param name="Actions">Move Asset, Transfer Custody, Location History and Verify Location, with the endpoint each calls.</param>
public sealed record CurrentLocationDetailsResponse(
    CurrentLocationRow Location,
    string? ImageUrl,
    string? Condition,
    string? LifecycleStatus,
    string CustodyStatus,
    string Movement,
    string? PreviousLocation,
    DateTime? PreviousLeftAt,
    CurrentLocationTracking? Tracking,
    CurrentLocationVerification? Verification,
    IReadOnlyList<CustodyActionInfo> Actions);

public sealed record CurrentLocationTracking(
    string? TagId,
    string? Technology,
    string? GatewayId,
    string? GatewayName,
    string? LocationPath,
    DateTime? FirstSeenAt,
    DateTime? LastSeenAt,
    double? Rssi,
    double? Battery);

public sealed record CurrentLocationVerification(
    string? Location,
    string? LocationId,
    string? Method,
    string? VerifiedBy,
    DateTime? VerifiedAt,
    string? Remarks);

/// <summary>
/// Manual Location Update: a person confirms where the asset is (typed, or scanned with a handheld). It is shown
/// until a newer tag reading arrives.
/// </summary>
/// <param name="Method">Manual (default), Barcode, QR Code, RFID Handheld or NFC.</param>
/// <param name="VerifiedAt">Defaults to now.</param>
public sealed record VerifyLocationRequest(CheckOutLocation? Location, string? Method, DateTime? VerifiedAt, string? Remarks);
