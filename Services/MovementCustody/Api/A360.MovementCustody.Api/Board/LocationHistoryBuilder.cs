using System.Globalization;
using A360.Domain.Entities;
using A360.MovementCustody.Api.Contracts;
using A360.MovementCustody.Domain.Entities;
using A360.MovementCustody.Repository.Repositories;

namespace A360.MovementCustody.Api.Board;

/// <summary>Everything the Location History screen shows for one asset and period, loaded once per request.</summary>
public sealed record LocationHistoryData(
    RegisteredAsset Asset,
    IReadOnlyList<TrackedTag> Tags,
    ObservedHistory Observed,
    IReadOnlyList<AssetMovement> Movements,
    IReadOnlyList<AssetCheckOut> CheckOuts,
    IReadOnlyList<CustodyRecord> Custody,
    IReadOnlyList<OwnershipAssignment> Assignments,
    DateTime From,
    DateTime To);

/// <summary>
/// Builds the Location History screen. Tracking readings (Tracking &amp; IoT) give the places the asset stayed in and
/// the moves between them; this service adds the business events at known places: Asset Movement dispatch (Transfer
/// Out) and receipt (Transfer In), Check-Out and Check-In. Custody and assignment records give the custodian at the time.
/// </summary>
public sealed class LocationHistoryBuilder(
    ITrackedLocationReader trackingReader,
    IAssetMovementRepository movementRepository,
    IAssetCheckOutRepository checkOutRepository,
    ICustodyRecordRepository custodyRepository,
    IOwnershipAssignmentRepository assignmentRepository)
{
    public static readonly TimeSpan DefaultPeriod = TimeSpan.FromDays(30);
    public static readonly TimeSpan MaxPeriod = TimeSpan.FromDays(93);
    private static readonly TimeSpan MinDataGap = TimeSpan.FromHours(1);
    private const string AllValue = "All";

    public async Task<LocationHistoryData> LoadAsync(
        RegisteredAsset asset, DateTime from, DateTime to, string? clientScope, CancellationToken cancellationToken)
    {
        var ids = asset.RegistrationId is { } registrationId && registrationId != asset.Id ? new[] { asset.Id, registrationId } : [asset.Id];
        bool Visible(BaseEntity entity) =>
            !entity.IsDeleted && (clientScope is null || entity.ClientId is null || entity.ClientId == clientScope);

        var tags = await trackingReader.GetTagsAsync(asset, cancellationToken);
        var observed = await trackingReader.GetVisitsAsync(tags, from, to, cancellationToken);

        var movements = new List<AssetMovement>();
        var checkOuts = new List<AssetCheckOut>();
        var custody = new List<CustodyRecord>();
        var assignments = new List<OwnershipAssignment>();
        foreach (var id in ids)
        {
            movements.AddRange(await movementRepository.SearchAsync(
                new AssetMovementFilter(null, null, null, id, null, null, null), cancellationToken));
            checkOuts.AddRange(await checkOutRepository.GetHistoryForAssetAsync(id, cancellationToken));
            custody.AddRange(await custodyRepository.GetHistoryForAssetAsync(id, cancellationToken));
            assignments.AddRange(await assignmentRepository.GetHistoryForAssetAsync(id, cancellationToken));
        }

        return new LocationHistoryData(
            asset,
            tags,
            observed,
            movements.Where(Visible).DistinctBy(item => item.Id).ToList(),
            checkOuts.Where(Visible).DistinctBy(item => item.Id).ToList(),
            custody.Where(Visible).DistinctBy(item => item.Id).ToList(),
            assignments.Where(Visible).DistinctBy(item => item.Id).ToList(),
            from,
            to);
    }

    /// <summary>The period of the query: default the last 30 days; null with a message when invalid.</summary>
    public static (DateTime From, DateTime To, string? Error) Period(DateTime? from, DateTime? to)
    {
        var end = Utc(to) ?? DateTime.UtcNow;
        var start = Utc(from) ?? end - DefaultPeriod;

        if (start >= end)
        {
            return (start, end, "from must be before to");
        }

        return end - start > MaxPeriod
            ? (start, end, $"The period cannot be longer than {MaxPeriod.TotalDays:0} days")
            : (start, end, null);
    }

    /// <summary>All entries of the period, oldest first, unfiltered and unnumbered.</summary>
    public static List<LocationHistoryEntry> Entries(LocationHistoryData data)
    {
        var entries = new List<LocationHistoryEntry>();
        var visits = data.Observed.Visits;

        for (var index = 0; index < visits.Count; index++)
        {
            var visit = visits[index];
            if (index > 0 && visits[index - 1] is { } previous && previous.PlaceKey != visit.PlaceKey)
            {
                var fromName = ShortName(previous);
                var toName = ShortName(visit);
                entries.Add(Entry(
                    $"trk:mv:{visit.ArrivedAt.Ticks}", previous.LastSeenAt, $"{fromName} → {toName}", previous.Location, visit.Location,
                    LocationMovementTypes.Movement, LocationEventSources.Tracking, $"Moved from {fromName} to {toName}",
                    previous.LastSeenAt, visit.ArrivedAt, visit.ArrivedAt - previous.LastSeenAt, null, null,
                    visit.FloorPlanId, [.. previous.GatewayIds.Concat(visit.GatewayIds).Distinct(StringComparer.OrdinalIgnoreCase)],
                    null, inferred: true));
            }

            entries.Add(Entry(
                $"trk:st:{visit.ArrivedAt.Ticks}", visit.ArrivedAt, visit.Location, null, visit.Location,
                LocationMovementTypes.Stationary, LocationEventSources.Tracking, $"Seen at {ShortName(visit)}",
                visit.ArrivedAt, visit.LastSeenAt, visit.LastSeenAt - visit.ArrivedAt, null, null,
                visit.FloorPlanId, visit.GatewayIds, visit.ReadingCount, inferred: false));
        }

        // Business events have a time but no stay: their dwell is the time until the next entry.
        var business = new List<LocationHistoryEntry>();
        foreach (var movement in data.Movements)
        {
            var fromPath = Path(movement.FromLocation);
            var toPath = Path(movement.ToLocation);

            if (movement.DispatchedAt is { } dispatched && InPeriod(dispatched, data))
            {
                business.Add(Entry(
                    $"mov:{movement.Id}:out", dispatched, fromPath ?? "-", fromPath, toPath,
                    LocationMovementTypes.TransferOut, LocationEventSources.AssetMovement,
                    $"Dispatched to {toPath ?? "destination"} ({movement.MovementNumber})",
                    null, dispatched, null, movement.MovementNumber, movement.Id, null, [], null, inferred: false));
            }

            if (movement.ReceivedAt is { } received && InPeriod(received, data))
            {
                business.Add(Entry(
                    $"mov:{movement.Id}:in", received, toPath ?? "-", fromPath, toPath,
                    LocationMovementTypes.TransferIn, LocationEventSources.AssetMovement,
                    $"Received from {fromPath ?? "source"} ({movement.MovementNumber})",
                    received, null, null, movement.MovementNumber, movement.Id, null, [], null, inferred: false));
            }
        }

        foreach (var checkOut in data.CheckOuts)
        {
            if (InPeriod(checkOut.CheckedOutAt, data))
            {
                var place = checkOut.CheckOutLocation?.Name;
                business.Add(Entry(
                    $"co:{checkOut.Id}:out", checkOut.CheckedOutAt, place ?? "-", null, place,
                    LocationMovementTypes.CheckOut, LocationEventSources.CheckOutCheckIn,
                    $"Checked out to {checkOut.CheckedOutTo.CustodianName} ({checkOut.TransactionNumber})",
                    null, checkOut.CheckedOutAt, null, checkOut.TransactionNumber, checkOut.Id, null, [], null, inferred: false));
            }

            if (checkOut.CheckedInAt is { } checkedIn && InPeriod(checkedIn, data))
            {
                var place = checkOut.ReturnLocation?.Name;
                business.Add(Entry(
                    $"co:{checkOut.Id}:in", checkedIn, place ?? "-", null, place,
                    LocationMovementTypes.CheckIn, LocationEventSources.CheckOutCheckIn,
                    $"Checked in ({checkOut.TransactionNumber})",
                    checkedIn, null, null, checkOut.TransactionNumber, checkOut.Id, null, [], null, inferred: false));
            }
        }

        entries.AddRange(business);
        var ordered = entries.OrderBy(entry => entry.Timestamp).ThenBy(entry => entry.EventId, StringComparer.Ordinal).ToList();

        for (var index = 0; index < ordered.Count; index++)
        {
            var entry = ordered[index];
            if (entry.DwellSeconds is null && entry.EventSource != LocationEventSources.Tracking && index + 1 < ordered.Count)
            {
                entry = entry with { DwellSeconds = Seconds(ordered[index + 1].Timestamp - entry.Timestamp) };
                entry = entry with { Dwell = Duration(entry.DwellSeconds!.Value) };
            }

            ordered[index] = entry with { Custodian = CustodianAt(data, entry.Timestamp) };
        }

        return ordered;
    }

    /// <summary>The query's filters, its sort, and the # column.</summary>
    public static List<LocationHistoryEntry> Filter(IEnumerable<LocationHistoryEntry> entries, LocationHistoryQuery query)
    {
        var location = IsAll(query.Location) ? null : query.Location!.Trim();
        var search = query.Search?.Trim();

        var filtered = entries
            .Where(entry => Matches(entry.MovementType, query.MovementType)
                && Matches(entry.EventSource, query.Event)
                && Matches(entry.Custodian, query.Custodian))
            .Where(entry => location is null
                || new[] { entry.Location, entry.FromLocation, entry.ToLocation }
                    .Any(value => string.Equals(value, location, StringComparison.OrdinalIgnoreCase)))
            .Where(entry => string.IsNullOrEmpty(search)
                || new[] { entry.Location, entry.Event, entry.Custodian, entry.ReferenceNumber }
                    .Any(value => value?.Contains(search, StringComparison.OrdinalIgnoreCase) == true));

        var sorted = string.Equals(query.Sort?.Trim(), "asc", StringComparison.OrdinalIgnoreCase)
            ? filtered.OrderBy(entry => entry.Timestamp)
            : filtered.OrderByDescending(entry => entry.Timestamp);

        return sorted.Select((entry, index) => entry with { Number = index + 1 }).ToList();
    }

    public static LocationHistorySummary Summary(LocationHistoryData data, IReadOnlyCollection<LocationHistoryEntry> entries)
    {
        var first = entries.Count == 0 ? (DateTime?)null : entries.Min(entry => entry.Timestamp);
        var last = entries.Count == 0 ? (DateTime?)null : entries.Max(entry => entry.DepartedAt ?? entry.Timestamp);
        var duration = first is null ? 0 : Seconds(last!.Value - first.Value);

        return new LocationHistorySummary(
            data.Asset.Id,
            data.Asset.Code,
            data.Asset.AssetName,
            entries.Where(entry => entry.MovementType != LocationMovementTypes.Movement && entry.Location != "-")
                .Select(entry => entry.Location)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Count(),
            entries.Count(entry => entry.MovementType is LocationMovementTypes.Movement or LocationMovementTypes.TransferIn),
            duration,
            Duration(duration),
            first,
            last,
            data.From,
            data.To,
            data.Tags.Count > 0,
            data.Observed.Truncated);
    }

    public static LocationHistoryFiltersResponse Filters(IReadOnlyCollection<LocationHistoryEntry> entries) => new(
        Distinct(entries.Where(entry => entry.MovementType != LocationMovementTypes.Movement).Select(entry => entry.Location)
            .Concat(entries.SelectMany(entry => new[] { entry.FromLocation, entry.ToLocation }))
            .Where(value => value != "-")),
        LocationMovementTypes.All,
        Distinct(entries.Select(entry => entry.Custodian)),
        LocationEventSources.All);

    /// <summary>The floor plans the asset was seen on, and its stays on the chosen one (default: the latest floor).</summary>
    public static (IReadOnlyList<RouteFloorOption> Floors, string? FloorPlanId, IReadOnlyList<RoutePoint> Points) Route(
        LocationHistoryData data, string? floorPlanId)
    {
        var onFloors = data.Observed.Visits.Where(visit => visit.FloorPlanId is not null).ToList();
        var floors = onFloors
            .GroupBy(visit => visit.FloorPlanId!, StringComparer.Ordinal)
            .Select(group => (Id: group.Key, Visits: group.Count(), Last: group.Max(visit => visit.LastSeenAt), Floor: group.First().FloorName))
            .OrderByDescending(floor => floor.Last)
            .ToList();

        var chosen = !string.IsNullOrWhiteSpace(floorPlanId) ? floorPlanId.Trim() : floors.FirstOrDefault().Id;
        var placed = onFloors
            .Where(visit => visit.FloorPlanId == chosen && visit.X is not null && visit.Y is not null)
            .OrderBy(visit => visit.ArrivedAt)
            .ToList();

        var points = placed
            .Select((visit, index) => new RoutePoint(
                index + 1,
                index == 0 ? "start" : index == placed.Count - 1 ? "end" : "intermediate",
                visit.X!.Value,
                visit.Y!.Value,
                visit.Location,
                visit.ZoneId,
                visit.ArrivedAt,
                visit.LastSeenAt,
                Seconds(visit.LastSeenAt - visit.ArrivedAt)))
            .ToList();

        return (floors.Select(floor => new RouteFloorOption(floor.Id, floor.Floor, null, floor.Visits)).ToList(), chosen, points);
    }

    public static LocationAnalyticsResponse Analytics(
        LocationHistoryData data, IReadOnlyCollection<LocationHistoryEntry> entries, int? utcOffsetMinutes)
    {
        var offset = TimeSpan.FromMinutes(Math.Clamp(utcOffsetMinutes ?? 0, -14 * 60, 14 * 60));
        var stays = entries.Where(entry => entry.MovementType == LocationMovementTypes.Stationary).ToList();
        var stayed = stays.Sum(entry => entry.DwellSeconds ?? 0);

        var byLocation = stays
            .GroupBy(entry => entry.Location, StringComparer.OrdinalIgnoreCase)
            .Select(group =>
            {
                var seconds = group.Sum(entry => entry.DwellSeconds ?? 0);
                return new LocationTimeShare(group.Key, group.Count(), seconds, Duration(seconds),
                    stayed == 0 ? 0 : Math.Round(seconds * 100m / stayed, 1));
            })
            .OrderByDescending(share => share.DwellSeconds)
            .ToList();

        var perDay = entries
            .GroupBy(entry => DateOnly.FromDateTime(entry.Timestamp + offset))
            .Select(group => new DailyMovementCount(
                group.Key,
                group.Count(entry => entry.MovementType is LocationMovementTypes.Movement or LocationMovementTypes.TransferIn),
                group.Where(entry => entry.MovementType != LocationMovementTypes.Movement && entry.Location != "-")
                    .Select(entry => entry.Location).Distinct(StringComparer.OrdinalIgnoreCase).Count()))
            .OrderBy(day => day.Date)
            .ToList();

        var byType = LocationMovementTypes.All
            .Select(type => new MovementTypeCount(type, entries.Count(entry => entry.MovementType == type)))
            .ToList();

        // Gaps between visits (and from the period's start / to its end are not counted: tracking may not have started).
        var visits = data.Observed.Visits;
        var gaps = new List<DataGap>();
        for (var index = 1; index < visits.Count; index++)
        {
            var gap = visits[index].ArrivedAt - visits[index - 1].LastSeenAt;
            if (gap >= MinDataGap)
            {
                gaps.Add(new DataGap(visits[index - 1].LastSeenAt, visits[index].ArrivedAt, Seconds(gap), Duration(Seconds(gap))));
            }
        }

        var span = visits.Count == 0 ? 0 : Seconds(visits[^1].LastSeenAt - visits[0].ArrivedAt);
        var covered = visits.Sum(visit => Seconds(visit.LastSeenAt - visit.ArrivedAt));
        var average = stays.Count == 0 ? 0 : stayed / stays.Count;

        return new LocationAnalyticsResponse(
            Summary(data, entries),
            byLocation,
            perDay,
            byType,
            average,
            Duration(average),
            gaps,
            span == 0 ? (visits.Count == 0 ? 0 : 100) : Math.Min(100, Math.Round(covered * 100m / span, 1)));
    }

    /// <summary>Who had custody at the time (open custody record), else who the asset was assigned to.</summary>
    private static string? CustodianAt(LocationHistoryData data, DateTime at)
    {
        var custody = data.Custody
            .Where(record => record.CheckedOutAt <= at && (record.ReturnedAt is null || record.ReturnedAt > at))
            .OrderByDescending(record => record.CheckedOutAt)
            .FirstOrDefault();
        if (custody is not null)
        {
            return custody.Custodian.CustodianName;
        }

        return data.Assignments
            .Where(assignment => assignment.EffectiveFrom <= at
                && (assignment.ReleasedAt is null || assignment.ReleasedAt > at)
                && (assignment.EffectiveTo is null || assignment.EffectiveTo > at))
            .OrderByDescending(assignment => assignment.EffectiveFrom)
            .FirstOrDefault()?.AssignedTo.Name;
    }

    private static LocationHistoryEntry Entry(
        string eventId, DateTime at, string location, string? from, string? to, string movementType, string source, string description,
        DateTime? arrived, DateTime? departed, TimeSpan? dwell, string? referenceNumber, string? referenceId, string? floorPlanId,
        IReadOnlyList<string> gateways, int? readings, bool inferred)
    {
        var seconds = dwell is null ? (long?)null : Seconds(dwell.Value);
        return new LocationHistoryEntry(
            0, eventId, at, location, from, to, movementType, source, description, null, arrived, departed,
            seconds, seconds is null ? null : Duration(seconds.Value), referenceNumber, referenceId, floorPlanId, gateways, readings, inferred);
    }

    /// <summary>"2d 6h 35m", "4h 12m", "12m"; "&lt;1m" under a minute.</summary>
    public static string Duration(long seconds)
    {
        var span = TimeSpan.FromSeconds(Math.Max(0, seconds));
        var parts = new List<string>();
        if (span.Days > 0) parts.Add($"{span.Days}d");
        if (span.Hours > 0) parts.Add($"{span.Hours}h");
        if (span.Minutes > 0) parts.Add($"{span.Minutes}m");
        return parts.Count == 0 ? "<1m" : string.Join(" ", parts);
    }

    /// <summary>The drawn zone's name, else the last level of the path ("Line-02").</summary>
    private static string ShortName(ObservedVisit visit) =>
        visit.ZoneName ?? visit.Location.Split('›').Last().Trim();

    private static string? Path(MovementLocation location)
    {
        if (!string.IsNullOrWhiteSpace(location.LocationPath))
        {
            return location.LocationPath;
        }

        var built = string.Join(" › ", new[] { location.SiteName, location.BuildingName, location.FloorName, location.ZoneName, location.RoomName }
            .Where(level => !string.IsNullOrWhiteSpace(level)));
        return built.Length > 0 ? built : Text.Clean(location.Address);
    }

    private static bool InPeriod(DateTime at, LocationHistoryData data) => at >= data.From && at < data.To;

    private static long Seconds(TimeSpan span) => (long)Math.Max(0, Math.Round(span.TotalSeconds));

    private static DateTime? Utc(DateTime? value) => value switch
    {
        null => null,
        { Kind: DateTimeKind.Utc } utc => utc,
        { Kind: DateTimeKind.Local } local => local.ToUniversalTime(),
        var unspecified => DateTime.SpecifyKind(unspecified.Value, DateTimeKind.Utc)
    };

    private static bool IsAll(string? wanted) =>
        string.IsNullOrWhiteSpace(wanted) || wanted.StartsWith(AllValue, StringComparison.OrdinalIgnoreCase);

    private static bool Matches(string? value, string? wanted) =>
        IsAll(wanted) || string.Equals(value, wanted!.Trim(), StringComparison.OrdinalIgnoreCase);

    private static List<string> Distinct(IEnumerable<string?> values) =>
        values.OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.Create(CultureInfo.InvariantCulture, true)).ToList();
}
