using A360.MovementCustody.Repository.Repositories;

namespace A360.MovementCustody.Api.Contracts;

/// <summary>Movement Type column of the Location Timeline.</summary>
public static class LocationMovementTypes
{
    // Observed by tracking: a stay in one place.
    public const string Stationary = "Stationary";
    // Observed by tracking: a change from one place to the next. The path between them is not known.
    public const string Movement = "Movement";
    // Asset Movement request received at its destination / dispatched from its source.
    public const string TransferIn = "Transfer In";
    public const string TransferOut = "Transfer Out";
    public const string CheckOut = "Check-Out";
    public const string CheckIn = "Check-In";

    public static readonly string[] All = [Stationary, Movement, TransferIn, TransferOut, CheckOut, CheckIn];
}

/// <summary>Event filter: where an entry comes from.</summary>
public static class LocationEventSources
{
    public const string Tracking = "Tracking";
    public const string AssetMovement = "Asset Movement";
    public const string CheckOutCheckIn = "Check-Out / Check-In";

    public static readonly string[] All = [Tracking, AssetMovement, CheckOutCheckIn];
}

/// <summary>
/// Filters of the Location History screen. Every filter is optional; a value starting with "All" counts as no filter.
/// </summary>
/// <param name="From">Start of the period; default 30 days before To.</param>
/// <param name="To">End of the period; default now. At most 93 days after From.</param>
/// <param name="Location">Matches the entry's location, or its from / to location.</param>
/// <param name="Custodian">Custodian name.</param>
/// <param name="Event">Tracking, Asset Movement or Check-Out / Check-In.</param>
/// <param name="Sort">desc (default, newest first) or asc.</param>
public sealed record LocationHistoryQuery(
    DateTime? From,
    DateTime? To,
    string? Location,
    string? MovementType,
    string? Custodian,
    string? Event,
    string? Search,
    string? Sort,
    string? ClientId);

/// <summary>One row of the Location Timeline.</summary>
/// <param name="Number">The # column, after filters and sorting.</param>
/// <param name="EventId">Stable id of the entry, e.g. trk:AC233FC28E11:638681...; mov:{id}:in; co:{id}:out.</param>
/// <param name="Location">The Location (From → To) column: a path for a stay, "From → To" for a movement.</param>
/// <param name="Event">Short description, e.g. "Entered Line-02" or "Received (MR-2026-0118)".</param>
/// <param name="Custodian">Who had custody at that time (Custody Management), else who it was assigned to.</param>
/// <param name="DwellSeconds">Stay: time in the place. Movement: time between leaving and arriving. Other: time until the next entry.</param>
/// <param name="ReferenceNumber">MR-… or CO-… for business events.</param>
/// <param name="Inferred">True for tracking movements: only the two places are known, not the path.</param>
public sealed record LocationHistoryEntry(
    int Number,
    string EventId,
    DateTime Timestamp,
    string Location,
    string? FromLocation,
    string? ToLocation,
    string MovementType,
    string EventSource,
    string Event,
    string? Custodian,
    DateTime? ArrivedAt,
    DateTime? DepartedAt,
    long? DwellSeconds,
    string? Dwell,
    string? ReferenceNumber,
    string? ReferenceId,
    string? FloorPlanId,
    IReadOnlyList<string> GatewayIds,
    int? ReadingCount,
    bool Inferred);

/// <summary>The cards at the top of the screen, for the period and filters.</summary>
/// <param name="TotalMovements">Movement and Transfer In entries: each is one change of place.</param>
/// <param name="TotalDurationSeconds">From First Seen to Last Seen.</param>
/// <param name="Tracked">The asset has a tag mapped in Tag Management.</param>
/// <param name="Truncated">The period held more readings than are read at once; shorten the period.</param>
public sealed record LocationHistorySummary(
    string AssetId,
    string AssetCode,
    string? AssetName,
    int TotalLocations,
    int TotalMovements,
    long TotalDurationSeconds,
    string TotalDuration,
    DateTime? FirstSeen,
    DateTime? LastSeen,
    DateTime From,
    DateTime To,
    bool Tracked,
    bool Truncated);

public sealed record LocationHistoryPageResponse(
    LocationHistorySummary Summary,
    IReadOnlyList<LocationHistoryEntry> Entries,
    int Page,
    int PageSize,
    int TotalCount,
    int TotalPages);

public sealed record LocationHistoryFiltersResponse(
    IReadOnlyList<string> Locations,
    IReadOnlyList<string> MovementTypes,
    IReadOnlyList<string> Custodians,
    IReadOnlyList<string> Events);

/// <summary>An entry of the Asset dropdown.</summary>
public sealed record LocationHistoryAssetOption(string AssetId, string AssetCode, string? AssetName, string? Category, bool Tracked);

/// <summary>Map &amp; Route tab and the Movement Route (Map) panel.</summary>
/// <param name="FloorPlans">Floor plans the asset was seen on in the period (the floor dropdown).</param>
/// <param name="Map">The chosen floor plan with its zones; null when the asset was not seen on a plotted floor.</param>
/// <param name="Points">Where the asset stayed on that floor, in time order. Each point is the middle of the gateways that heard it.</param>
/// <param name="Inferred">Always true: the route joins the places the asset was seen, not the path it took.</param>
public sealed record LocationRouteResponse(
    IReadOnlyList<RouteFloorOption> FloorPlans,
    string? FloorPlanId,
    FloorPlanMap? Map,
    IReadOnlyList<RoutePoint> Points,
    bool Inferred);

public sealed record RouteFloorOption(string FloorPlanId, string? Name, string? LocationPath, int VisitCount);

/// <param name="Kind">start, intermediate or end.</param>
public sealed record RoutePoint(
    int Order,
    string Kind,
    double X,
    double Y,
    string Location,
    string? ZoneId,
    DateTime ArrivedAt,
    DateTime LastSeenAt,
    long DwellSeconds);

/// <summary>Analytics tab.</summary>
/// <param name="CoveragePercent">Share of the observed span (first to last reading) covered by visits; the rest are gaps.</param>
/// <param name="DataGaps">Periods of an hour or more with no reading while the asset was being tracked.</param>
public sealed record LocationAnalyticsResponse(
    LocationHistorySummary Summary,
    IReadOnlyList<LocationTimeShare> TimeByLocation,
    IReadOnlyList<DailyMovementCount> MovementsPerDay,
    IReadOnlyList<MovementTypeCount> ByMovementType,
    long AverageDwellSeconds,
    string AverageDwell,
    IReadOnlyList<DataGap> DataGaps,
    decimal CoveragePercent);

public sealed record LocationTimeShare(string Location, int Visits, long DwellSeconds, string Dwell, decimal Percent);

/// <param name="Date">UTC day (or the user's day with utcOffsetMinutes).</param>
public sealed record DailyMovementCount(DateOnly Date, int Movements, int Locations);

public sealed record MovementTypeCount(string MovementType, int Count);

public sealed record DataGap(DateTime From, DateTime To, long Seconds, string Duration);

/// <summary>Asset Details panel.</summary>
/// <param name="CurrentLocation">Where tracking last heard the asset, else its registered location.</param>
/// <param name="CurrentLocationSource">Tracking or Registered.</param>
/// <param name="CustodyStatus">In Custody, Checked-Out or Not In Custody.</param>
/// <param name="Status">Lifecycle status from the asset registration, e.g. Active.</param>
public sealed record LocationHistoryAssetResponse(
    string AssetId,
    string AssetCode,
    string? AssetTag,
    string? AssetName,
    string? Category,
    string? AssetType,
    string? Model,
    string? SerialNumber,
    string? ImageUrl,
    IReadOnlyList<string> TagIds,
    string? CurrentLocation,
    string CurrentLocationSource,
    DateTime? LastSeenAt,
    string? Custodian,
    string CustodyStatus,
    string? AssignedTo,
    string? Status,
    string? Condition);
