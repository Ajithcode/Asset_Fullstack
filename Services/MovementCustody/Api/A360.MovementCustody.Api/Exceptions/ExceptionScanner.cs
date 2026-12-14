using System.Text.RegularExpressions;
using A360.MovementCustody.Api.Integration;
using A360.MovementCustody.Domain.Entities;
using A360.MovementCustody.Integration.Assets;
using A360.MovementCustody.Integration.Compliance;
using A360.MovementCustody.Integration.Maintenance;
using A360.MovementCustody.Integration.Transfers;
using A360.MovementCustody.Integration.Verification;
using A360.MovementCustody.Repository.Repositories;
using A360.Repository.Activity;
using A360.Repository.Sequences;

namespace A360.MovementCustody.Api.Exceptions;

public sealed class MovementCustodyExceptionSettings
{
    public const string SectionName = "MovementCustodyExceptions";

    // Exception scan; 0 turns the schedule off (POST /scan still works).
    public int ScanEveryMinutes { get; set; } = 30;

    // Unaccepted Custody: hours a receiver has to acknowledge a handover.
    public int AcceptanceWindowHours { get; set; } = 24;

    // Stale Location: hours without a location update.
    public int StaleLocationHours { get; set; } = 24;

    // Transit Delay: days allowed in transit when the movement has no Required By date.
    public int DefaultTransitDays { get; set; } = 3;

    // Unauthorized Movement: minutes an asset may sit outside its registered zone before it counts.
    public int MovementGraceMinutes { get; set; } = 30;

    // Receipt Discrepancy / Asset Damage: how far back receipts and check-ins are looked at.
    public int LookBackDays { get; set; } = 7;

    // Resolution SLA per type in hours, overriding the catalogue.
    public Dictionary<string, int> SlaHours { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed record ExceptionScanResult(DateTime At, int Raised, int Resolved, int Enriched, IReadOnlyDictionary<string, int> RaisedByType);

/// <summary>
/// Raises the exceptions the backend detects from the other modules' data and resolves those whose condition has
/// cleared: Overdue Return (Check-Out, Temporary Transfer), Unaccepted Custody, Invalid Custodian (User Management),
/// Transit Delay and Receipt Discrepancy (Asset Movement), Asset Damage (check-in / custody return), Stale Location,
/// Unauthorized Movement, Location Mismatch and Tag Mapping Issue (Tracking &amp; IoT, asset register), Maintenance
/// Violation (Maintenance) and Reservation Conflict. Restricted Zone Entry, Unexpected Site Exit and Missing Asset
/// come from the Tracking and Audit monitors. It also fills in site, custodian and SLA on exceptions that lack them.
/// </summary>
public sealed class ExceptionScanner(
    IMovementCustodyExceptionRepository exceptions,
    IAssetCheckOutRepository checkOuts,
    ICustodyRecordRepository custodyRecords,
    ITemporaryTransferRepository transfers,
    IAssetMovementRepository movements,
    IAssetReservationRepository reservations,
    IAssetCurrentLocationRepository currentLocations,
    IAssetCatalog assets,
    IComplianceSourceReader users,
    ITransferSourceReader registered,
    IVerificationSourceReader places,
    IMaintenanceWindowReader maintenance,
    INumberingService numbering,
    MovementCustodyExceptionSettings settings,
    IEventLogger? eventLogger = null,
    NotificationPublisher? notifications = null)
{
    public const string Actor = "system (Exception scan)";
    private const string KeyPrefix = "scan:";

    private static readonly Regex Damage = new("damag|broken|defect|crack|faulty|missing part|not working", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex Discrepancy = new("damag|missing|short|mismatch|discrepan|wrong|partial|excess", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // Types raised for a lasting condition: resolved when it clears. The others are events, raised once.
    private static readonly HashSet<string> ConditionTypes =
    [
        MovementCustodyExceptionType.OverdueReturn, MovementCustodyExceptionType.UnacceptedCustody, MovementCustodyExceptionType.InvalidCustodian,
        MovementCustodyExceptionType.TransitDelay, MovementCustodyExceptionType.StaleLocation, MovementCustodyExceptionType.UnauthorizedMovement,
        MovementCustodyExceptionType.LocationMismatch, MovementCustodyExceptionType.MaintenanceViolation,
        MovementCustodyExceptionType.ReservationConflict, MovementCustodyExceptionType.TagMappingIssue
    ];

    private sealed record Candidate(MovementCustodyException Exception, string Key);

    public async Task<ExceptionScanResult> ScanAsync(CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;
        var open = await exceptions.SearchAsync(new MovementCustodyExceptionFilter("open", null, null, null, Limit: 5000), cancellationToken);
        var openByAsset = open.Select(item => (Type: MovementCustodyExceptionType.Normalize(item.ExceptionType) ?? item.ExceptionType, item.AssetId, item.DedupeKey))
            .ToList();

        var activeCustody = (await custodyRecords.SearchAsync(new CustodyRecordFilter(null, CustodyStatus.CheckedOut, null, null, false, null), cancellationToken)).ToList();
        var openCheckOuts = (await checkOuts.GetAllAsync(null, cancellationToken)).Where(item => item.Status == CheckOutStatus.CheckedOut).ToList();
        var loans = (await transfers.SearchAsync(new TemporaryTransferFilter(null, null, null, null, null, null), cancellationToken))
            .Where(item => item.Status is TemporaryTransferStatus.Active or TemporaryTransferStatus.ReturnInitiated).ToList();
        var moving = (await movements.GetByStatusesAsync([AssetMovementStatus.Approved, AssetMovementStatus.InTransit], cancellationToken)).ToList();
        var received = (await movements.GetByStatusesAsync([AssetMovementStatus.Received], cancellationToken))
            .Where(item => item.ReceivedAt >= now.AddDays(-settings.LookBackDays)).ToList();
        var tracked = await currentLocations.GetAllAsync(cancellationToken);

        var candidates = new List<Candidate>();
        candidates.AddRange(OverdueReturns(openCheckOuts, loans, now));
        candidates.AddRange(UnacceptedCustody(activeCustody, now));
        candidates.AddRange(await InvalidCustodiansAsync(activeCustody, cancellationToken));
        candidates.AddRange(TransitDelays(moving, now));
        candidates.AddRange(ReceiptDiscrepancies(received));
        candidates.AddRange(await DamageAsync(now, cancellationToken));
        candidates.AddRange(Stale(tracked, now));
        candidates.AddRange(await LocationAsync(tracked, activeCustody, openCheckOuts, loans, moving, now, cancellationToken));
        candidates.AddRange(await MaintenanceAsync(activeCustody, openCheckOuts, moving, now, cancellationToken));
        candidates.AddRange(await ReservationConflictsAsync(openCheckOuts, now, cancellationToken));
        candidates.AddRange(await TagIssuesAsync(tracked, cancellationToken));

        // Site and custodian of every asset involved, then raise.
        var assetIds = candidates.Select(item => item.Exception.AssetId).Concat(open.Select(item => item.AssetId))
            .Where(id => !string.IsNullOrWhiteSpace(id)).Distinct().ToList();
        var snapshots = assetIds.Count == 0 ? new Dictionary<string, AssetSnapshot>() : await assets.GetManyAsync(assetIds, cancellationToken);
        var sites = (await places.GetSitesAsync(null, null, 2000, cancellationToken)).GroupBy(site => site.Id).ToDictionary(group => group.Key, group => group.First().Name);
        var custodianOf = activeCustody.GroupBy(record => record.AssetId).ToDictionary(group => group.Key, group => group.OrderByDescending(record => record.CheckedOutAt).First().Custodian);

        var raised = new Dictionary<string, int>();
        var foundKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var candidate in candidates)
        {
            var exception = candidate.Exception;
            exception.DedupeKey = KeyPrefix + candidate.Key;
            foundKeys.Add(exception.DedupeKey);
            if (openByAsset.Any(item => item.DedupeKey == exception.DedupeKey))
            {
                continue;
            }

            // Already open for the same asset from another source (Tracking / Audit monitors, a person).
            if (openByAsset.Any(item => item.Type == exception.ExceptionType && item.AssetId == exception.AssetId))
            {
                continue;
            }

            if (!ConditionTypes.Contains(exception.ExceptionType) && await exceptions.ExistsAsync(exception.DedupeKey, cancellationToken))
            {
                continue;
            }

            Enrich(exception, snapshots, sites, custodianOf);
            if (settings.SlaHours.TryGetValue(exception.ExceptionType, out var sla))
            {
                exception.SlaHours = sla;
            }

            exception.DetectedAt = exception.DetectedAt == default ? now : exception.DetectedAt;
            exception.LastDetectedAt = now;
            exception.CreatedBy = Actor;
            exception.Active = true;
            var id = await exceptions.RaiseAsync(exception,
                token => numbering.NextAsync(MovementCustodyIntegration.Module, "Exception",
                    new NumberingDefault("movement_custody_exception_number", next => $"EXC-{next:D6}"), exception.ClientId, token),
                cancellationToken);
            if (id is null)
            {
                continue;
            }

            openByAsset.Add((exception.ExceptionType, exception.AssetId, exception.DedupeKey));
            raised[exception.ExceptionType] = raised.GetValueOrDefault(exception.ExceptionType) + 1;
            if (eventLogger is not null)
            {
                await eventLogger.LogAsync("MovementCustodyException", id, exception.Title, "Created", cancellationToken);
            }

            if (notifications is not null)
            {
                await notifications.ExceptionRaisedAsync(id, exception, cancellationToken);
            }
        }

        // Conditions that cleared.
        var resolved = 0;
        foreach (var item in open.Where(item => item.DedupeKey.StartsWith(KeyPrefix, StringComparison.Ordinal)
                                                && ConditionTypes.Contains(MovementCustodyExceptionType.Normalize(item.ExceptionType) ?? item.ExceptionType)
                                                && !foundKeys.Contains(item.DedupeKey)))
        {
            resolved += (await exceptions.ResolveActiveAsync(item.DedupeKey, Actor, "Condition cleared at the exception scan", now, cancellationToken)).Count;
        }

        // Exceptions raised elsewhere without site, custodian or SLA.
        var enriched = 0;
        foreach (var item in open.Where(item => !foundKeys.Contains(item.DedupeKey) && (item.SiteId is null || item.CurrentCustodian is null || item.SlaHours is null)))
        {
            var before = (item.SiteId, item.CurrentCustodian, item.SlaHours);
            Enrich(item, snapshots, sites, custodianOf);
            if (before != (item.SiteId, item.CurrentCustodian, item.SlaHours))
            {
                await exceptions.UpdateAsync(item.Id, item, cancellationToken);
                enriched++;
            }
        }

        return new ExceptionScanResult(now, raised.Values.Sum(), resolved, enriched, raised);
    }

    private void Enrich(MovementCustodyException exception, IReadOnlyDictionary<string, AssetSnapshot> snapshots,
        IReadOnlyDictionary<string, string> sites, IReadOnlyDictionary<string, Custodian> custodianOf)
    {
        if (snapshots.TryGetValue(exception.AssetId, out var asset))
        {
            exception.AssetCode ??= asset.Code;
            exception.AssetName ??= asset.Name;
            exception.ClientId ??= asset.ClientId;
            if (exception.SiteId is null && asset.SiteId is not null)
            {
                exception.SiteId = asset.SiteId;
                exception.SiteName = sites.GetValueOrDefault(asset.SiteId);
            }

            exception.CurrentCustodian ??= custodianOf.GetValueOrDefault(asset.Id) ?? custodianOf.GetValueOrDefault(exception.AssetId);
        }
        else
        {
            exception.CurrentCustodian ??= custodianOf.GetValueOrDefault(exception.AssetId);
        }

        var definition = ExceptionTypeCatalogue.Find(exception.ExceptionType);
        if (exception.SlaHours is null && definition is not null)
        {
            exception.SlaHours = settings.SlaHours.TryGetValue(definition.Type, out var sla) ? sla : definition.SlaHours;
            exception.DueAt ??= exception.DetectedAt.AddHours(exception.SlaHours.Value);
        }

        if (exception.Sources.Count == 0 && definition is not null)
        {
            exception.Sources = definition.DetectedFrom.ToList();
        }
    }

    private static MovementCustodyException New(string type, string assetId, string? code, string? name, string title, string sourceModule, string detectedBy) =>
        new()
        {
            ExceptionType = type,
            Severity = ExceptionTypeCatalogue.Find(type)!.DefaultSeverity,
            AssetId = assetId,
            AssetCode = code,
            AssetName = name,
            Title = title,
            SourceModule = sourceModule,
            DetectedBy = detectedBy
        };

    private static IEnumerable<Candidate> OverdueReturns(IEnumerable<AssetCheckOut> openCheckOuts, IEnumerable<TemporaryTransfer> loans, DateTime now)
    {
        foreach (var checkOut in openCheckOuts.Where(item => item.ExpectedReturnAt < now))
        {
            var exception = New(MovementCustodyExceptionType.OverdueReturn, checkOut.AssetId, checkOut.AssetCode, checkOut.AssetName,
                $"{checkOut.AssetCode ?? checkOut.AssetTag} overdue from {checkOut.TransactionNumber}", "Check-Out", "Check-Out service");
            exception.Details = $"Expected back {checkOut.ExpectedReturnAt:dd MMM yyyy HH:mm} UTC from {checkOut.CheckedOutTo.CustodianName}.";
            exception.ClientId = checkOut.ClientId;
            exception.CurrentCustodian = checkOut.CheckedOutTo;
            exception.ExpectedLocation = checkOut.CheckOutLocation?.Name;
            (exception.LinkedType, exception.LinkedId, exception.LinkedNumber) = ("Check-Out", checkOut.Id, checkOut.TransactionNumber);
            exception.DetectedAt = checkOut.ExpectedReturnAt;
            yield return new Candidate(exception, $"overdue:checkout:{checkOut.Id}");
        }

        foreach (var loan in loans.Where(item => item.ExpectedReturnDate < now))
        {
            var exception = New(MovementCustodyExceptionType.OverdueReturn, loan.Asset.AssetId, loan.Asset.AssetCode, loan.Asset.AssetName,
                $"{loan.Asset.AssetCode ?? loan.Asset.AssetTag} overdue from {loan.TransferNumber}", "Temporary Transfer", "Temporary Transfer service");
            exception.Details = $"{loan.TransferType} to {loan.Borrower.Name} was due back {loan.ExpectedReturnDate:dd MMM yyyy}.";
            exception.ClientId = loan.ClientId;
            exception.CurrentCustodian = new Custodian { CustodianType = loan.Borrower.Type, CustodianId = loan.Borrower.UserId, CustodianName = loan.Borrower.Name, DepartmentName = loan.Borrower.Department };
            (exception.LinkedType, exception.LinkedId, exception.LinkedNumber) = ("Temporary Transfer", loan.Id, loan.TransferNumber);
            exception.DetectedAt = loan.ExpectedReturnDate;
            yield return new Candidate(exception, $"overdue:transfer:{loan.Id}");
        }
    }

    private IEnumerable<Candidate> UnacceptedCustody(IEnumerable<CustodyRecord> records, DateTime now)
    {
        foreach (var record in records.Where(item => !item.Acknowledged && item.CheckedOutAt.AddHours(settings.AcceptanceWindowHours) < now))
        {
            var exception = New(MovementCustodyExceptionType.UnacceptedCustody, record.AssetId, record.AssetTag, record.AssetName,
                $"{record.CustodyNumber} not accepted by {record.Custodian.CustodianName}", "Custody Management", "Custody service");
            exception.Details = $"Handed over {record.CheckedOutAt:dd MMM yyyy HH:mm} UTC; acceptance window is {settings.AcceptanceWindowHours}h.";
            exception.ClientId = record.ClientId;
            exception.CurrentCustodian = record.Custodian;
            exception.RelatedCustodyId = record.Id;
            (exception.LinkedType, exception.LinkedId, exception.LinkedNumber) = ("Custody Record", record.Id, record.CustodyNumber);
            exception.DetectedAt = record.CheckedOutAt.AddHours(settings.AcceptanceWindowHours);
            yield return new Candidate(exception, $"unaccepted:{record.Id}");
        }
    }

    private async Task<IEnumerable<Candidate>> InvalidCustodiansAsync(IReadOnlyList<CustodyRecord> records, CancellationToken cancellationToken)
    {
        static IEnumerable<string> Keys(Custodian custodian) =>
            new[] { custodian.CustodianId, custodian.CustodianCode, custodian.Email }.Where(key => !string.IsNullOrWhiteSpace(key)).Select(key => key!.Trim());
        var people = records.Where(record => record.Custodian.CustodianType is "Employee" or "User" && Keys(record.Custodian).Any()).ToList();
        if (people.Count == 0)
        {
            return [];
        }

        var found = await users.GetUsersAsync(people.SelectMany(record => Keys(record.Custodian)).ToList(), cancellationToken);
        var result = new List<Candidate>();
        foreach (var record in people)
        {
            var user = Keys(record.Custodian).Select(key => found.GetValueOrDefault(key)).FirstOrDefault(item => item is not null);
            if (user is { IsActive: true })
            {
                continue;
            }

            var exception = New(MovementCustodyExceptionType.InvalidCustodian, record.AssetId, record.AssetTag, record.AssetName,
                $"{record.Custodian.CustodianName} holds {record.AssetTag ?? record.AssetId} but is {(user is null ? "not in User Management" : user.Status)}",
                "User Management", "User Management sync");
            exception.ClientId = record.ClientId;
            exception.CurrentCustodian = record.Custodian;
            exception.RelatedCustodyId = record.Id;
            (exception.LinkedType, exception.LinkedId, exception.LinkedNumber) = ("Custody Record", record.Id, record.CustodyNumber);
            result.Add(new Candidate(exception, $"custodian:{record.Id}"));
        }

        return result;
    }

    private IEnumerable<Candidate> TransitDelays(IEnumerable<AssetMovement> moving, DateTime now)
    {
        foreach (var movement in moving.Where(item => item.Status == AssetMovementStatus.InTransit))
        {
            var due = movement.RequiredBy ?? (movement.DispatchedAt ?? movement.ApprovedAt ?? now).AddDays(settings.DefaultTransitDays);
            if (due >= now)
            {
                continue;
            }

            foreach (var asset in movement.Assets)
            {
                var exception = New(MovementCustodyExceptionType.TransitDelay, asset.AssetId, asset.AssetTag, asset.AssetName,
                    $"{movement.MovementNumber} still in transit", "Asset Movement", movement.Carrier is { Length: > 0 } carrier ? $"Dispatch ({carrier})" : "Dispatch tracking");
                exception.Details = $"Dispatched {movement.DispatchedAt:dd MMM yyyy HH:mm} UTC; expected by {due:dd MMM yyyy HH:mm} UTC.";
                exception.ClientId = movement.ClientId;
                exception.ExpectedLocation = movement.ToLocation.LocationPath ?? movement.ToLocation.SiteName;
                exception.ObservedLocation = "In transit";
                exception.RelatedMovementId = movement.Id;
                (exception.LinkedType, exception.LinkedId, exception.LinkedNumber) = ("Asset Movement", movement.Id, movement.MovementNumber);
                exception.DetectedAt = due;
                yield return new Candidate(exception, $"transit:{movement.Id}:{asset.AssetId}");
            }
        }
    }

    private static IEnumerable<Candidate> ReceiptDiscrepancies(IEnumerable<AssetMovement> received)
    {
        foreach (var movement in received.Where(item => item.ReceivedCondition is { } condition && Discrepancy.IsMatch(condition)))
        {
            var asset = movement.Assets.FirstOrDefault();
            if (asset is null)
            {
                continue;
            }

            var exception = New(MovementCustodyExceptionType.ReceiptDiscrepancy, asset.AssetId, asset.AssetTag, asset.AssetName,
                $"{movement.MovementNumber} received with a discrepancy", "Asset Movement", $"Receipt by {movement.ReceivedBy ?? "receiver"}");
            exception.Details = $"Received condition: {movement.ReceivedCondition}. {movement.Assets.Count} asset(s) dispatched.";
            exception.ClientId = movement.ClientId;
            exception.ExpectedLocation = movement.ToLocation.LocationPath ?? movement.ToLocation.SiteName;
            exception.RelatedMovementId = movement.Id;
            (exception.LinkedType, exception.LinkedId, exception.LinkedNumber) = ("Asset Movement", movement.Id, movement.MovementNumber);
            exception.DetectedAt = movement.ReceivedAt ?? DateTime.UtcNow;
            yield return new Candidate(exception, $"receipt:{movement.Id}");
        }
    }

    private async Task<IEnumerable<Candidate>> DamageAsync(DateTime now, CancellationToken cancellationToken)
    {
        var since = now.AddDays(-settings.LookBackDays);
        var result = new List<Candidate>();
        foreach (var checkOut in (await checkOuts.GetAllAsync(null, cancellationToken))
                 .Where(item => item.CheckedInAt >= since && item.ConditionIn is { } condition && Damage.IsMatch(condition)))
        {
            var exception = New(MovementCustodyExceptionType.AssetDamage, checkOut.AssetId, checkOut.AssetCode, checkOut.AssetName,
                $"{checkOut.AssetCode ?? checkOut.AssetTag} returned damaged", "Check-Out", $"Check-in by {checkOut.CheckedInBy ?? "receiver"}");
            exception.Details = $"Condition out: {checkOut.ConditionOut ?? "—"}; condition in: {checkOut.ConditionIn}. {checkOut.CheckInRemarks}".Trim();
            exception.ClientId = checkOut.ClientId;
            exception.CurrentCustodian = checkOut.CheckedOutTo;
            exception.Sources = ["FE"];
            (exception.LinkedType, exception.LinkedId, exception.LinkedNumber) = ("Check-Out", checkOut.Id, checkOut.TransactionNumber);
            exception.DetectedAt = checkOut.CheckedInAt!.Value;
            result.Add(new Candidate(exception, $"damage:checkout:{checkOut.Id}"));
        }

        foreach (var record in (await custodyRecords.GetForComplianceAsync(since, null, cancellationToken))
                 .Where(item => item.ReturnedAt >= since && item.ConditionIn is { } condition && Damage.IsMatch(condition)))
        {
            var exception = New(MovementCustodyExceptionType.AssetDamage, record.AssetId, record.AssetTag, record.AssetName,
                $"{record.AssetTag ?? record.AssetId} returned damaged ({record.CustodyNumber})", "Custody Management", $"Custody return to {record.ReturnedTo ?? "store"}");
            exception.Details = $"Condition out: {record.ConditionOut ?? "—"}; condition in: {record.ConditionIn}. {record.ReturnRemarks}".Trim();
            exception.ClientId = record.ClientId;
            exception.CurrentCustodian = record.Custodian;
            exception.Sources = ["FE"];
            exception.RelatedCustodyId = record.Id;
            (exception.LinkedType, exception.LinkedId, exception.LinkedNumber) = ("Custody Record", record.Id, record.CustodyNumber);
            exception.DetectedAt = record.ReturnedAt!.Value;
            result.Add(new Candidate(exception, $"damage:custody:{record.Id}"));
        }

        return result;
    }

    private IEnumerable<Candidate> Stale(IEnumerable<AssetCurrentLocation> tracked, DateTime now)
    {
        foreach (var location in tracked.Where(item => item.LastSeenAt is { } seen && seen.AddHours(settings.StaleLocationHours) < now))
        {
            var exception = New(MovementCustodyExceptionType.StaleLocation, location.AssetId, null, null,
                $"No location update since {location.LastSeenAt:dd MMM yyyy HH:mm} UTC", "Tracking & IoT", DeviceOf(location));
            exception.Details = $"Freshness period is {settings.StaleLocationHours}h. Last device status: {location.DeviceStatus ?? "unknown"}, battery {location.Battery?.ToString("0") ?? "—"}%.";
            exception.ExpectedLocation = PlaceOf(location);
            exception.ObservedLocation = "No recent reading";
            exception.DetectedAt = location.LastSeenAt!.Value.AddHours(settings.StaleLocationHours);
            yield return new Candidate(exception, $"stale:{location.AssetId}");
        }
    }

    private async Task<IEnumerable<Candidate>> LocationAsync(
        IReadOnlyList<AssetCurrentLocation> tracked, IReadOnlyList<CustodyRecord> custody, IReadOnlyList<AssetCheckOut> openCheckOuts,
        IReadOnlyList<TemporaryTransfer> loans, IReadOnlyList<AssetMovement> moving, DateTime now, CancellationToken cancellationToken)
    {
        var result = new List<Candidate>();
        var inCustody = custody.Select(record => record.AssetId).ToHashSet();
        var onLoan = loans.Select(loan => loan.Asset.AssetId).ToHashSet();
        var authorized = moving.SelectMany(movement => movement.Assets.Select(asset => asset.AssetId)).ToHashSet();
        var checkOutOf = openCheckOuts.GroupBy(item => item.AssetId).ToDictionary(group => group.Key, group => group.First());

        foreach (var location in tracked.Where(item => !string.IsNullOrWhiteSpace(item.ZoneId) && item.LastSeenAt >= now.AddHours(-settings.StaleLocationHours)))
        {
            // Location Mismatch: checked out to a place, seen elsewhere.
            if (checkOutOf.TryGetValue(location.AssetId, out var checkOut))
            {
                var place = checkOut.CheckOutLocation;
                if (place is not null && (place.Id is not null || !string.IsNullOrWhiteSpace(place.Name))
                    && place.Id != location.ZoneId && place.Id != location.FloorPlanId
                    && !(location.LocationPath ?? location.ZoneName ?? "").Contains(place.Name, StringComparison.OrdinalIgnoreCase))
                {
                    var exception = New(MovementCustodyExceptionType.LocationMismatch, location.AssetId, checkOut.AssetCode, checkOut.AssetName,
                        $"{checkOut.AssetCode ?? checkOut.AssetTag} seen outside its check-out location", "Tracking & IoT", DeviceOf(location));
                    exception.ClientId = checkOut.ClientId;
                    exception.ExpectedLocation = place.Name;
                    exception.ObservedLocation = PlaceOf(location);
                    exception.CurrentCustodian = checkOut.CheckedOutTo;
                    (exception.LinkedType, exception.LinkedId, exception.LinkedNumber) = ("Check-Out", checkOut.Id, checkOut.TransactionNumber);
                    exception.DetectedAt = location.PlaceSince ?? location.LastSeenAt ?? now;
                    result.Add(new Candidate(exception, $"mismatch:checkout:{checkOut.Id}:{location.ZoneId}"));
                }

                continue;
            }

            // Unauthorized Movement: outside the registered zone with nothing that allows it.
            if (inCustody.Contains(location.AssetId) || onLoan.Contains(location.AssetId) || authorized.Contains(location.AssetId)
                || (location.PlaceSince ?? location.FirstSeenAt ?? now) > now.AddMinutes(-settings.MovementGraceMinutes))
            {
                continue;
            }

            var home = await registered.GetRegisteredLocationAsync(location.AssetId, cancellationToken);
            if (home?.ZoneId is null || home.ZoneId == location.ZoneId)
            {
                continue;
            }

            var moved = New(MovementCustodyExceptionType.UnauthorizedMovement, location.AssetId, null, null,
                "Asset moved without an approved movement request", "Tracking & IoT", DeviceOf(location));
            moved.Details = $"Registered at {home.LocationPath ?? home.ZoneName}; seen at {PlaceOf(location)} since {location.PlaceSince:dd MMM yyyy HH:mm} UTC.";
            moved.ExpectedLocation = home.LocationPath ?? string.Join(" › ", new[] { home.SiteName, home.BuildingName, home.ZoneName }.Where(part => part is not null));
            moved.ObservedLocation = PlaceOf(location);
            moved.DetectedAt = location.PlaceSince ?? now;
            result.Add(new Candidate(moved, $"unauthorized:{location.AssetId}:{location.ZoneId}"));
        }

        return result;
    }

    private async Task<IEnumerable<Candidate>> MaintenanceAsync(
        IReadOnlyList<CustodyRecord> custody, IReadOnlyList<AssetCheckOut> openCheckOuts, IReadOnlyList<AssetMovement> moving, DateTime now,
        CancellationToken cancellationToken)
    {
        var windows = (await maintenance.GetAsync(null, now, now.AddMinutes(1), cancellationToken)).Where(window => window.Start <= now).ToList();
        var result = new List<Candidate>();
        foreach (var window in windows)
        {
            var checkOut = openCheckOuts.FirstOrDefault(item => item.AssetId == window.AssetReference || item.AssetCode == window.AssetReference);
            var movement = moving.FirstOrDefault(item => item.Status == AssetMovementStatus.InTransit && item.Assets.Any(asset => asset.AssetId == window.AssetReference || asset.AssetTag == window.AssetReference));
            if (checkOut is null && movement is null)
            {
                continue;
            }

            var assetId = checkOut?.AssetId ?? movement!.Assets.First(asset => asset.AssetId == window.AssetReference || asset.AssetTag == window.AssetReference).AssetId;
            var exception = New(MovementCustodyExceptionType.MaintenanceViolation, assetId, checkOut?.AssetCode, checkOut?.AssetName,
                $"Asset under {window.Source} {window.Reference} is {(checkOut is not null ? "checked out" : "in transit")}", "Maintenance",
                checkOut is not null ? "Check-Out service" : "Asset Movement");
            exception.Details = $"{window.Title ?? window.Source} {window.Start:dd MMM HH:mm}–{window.End:dd MMM HH:mm} UTC (locked out).";
            exception.ClientId = checkOut?.ClientId ?? movement?.ClientId;
            exception.ExpectedLocation = $"{window.Source} (locked out)";
            exception.ObservedLocation = checkOut?.CheckOutLocation?.Name ?? movement?.ToLocation.LocationPath;
            exception.CurrentCustodian = checkOut?.CheckedOutTo ?? custody.FirstOrDefault(record => record.AssetId == assetId)?.Custodian;
            (exception.LinkedType, exception.LinkedId, exception.LinkedNumber) = checkOut is not null
                ? ("Check-Out", checkOut.Id, checkOut.TransactionNumber)
                : ("Asset Movement", movement!.Id, movement.MovementNumber);
            exception.DetectedAt = window.Start > (checkOut?.CheckedOutAt ?? movement?.DispatchedAt ?? window.Start) ? window.Start : checkOut?.CheckedOutAt ?? movement?.DispatchedAt ?? now;
            result.Add(new Candidate(exception, $"maintenance:{assetId}:{window.Reference ?? window.Source}"));
        }

        return result;
    }

    private async Task<IEnumerable<Candidate>> ReservationConflictsAsync(IReadOnlyList<AssetCheckOut> openCheckOuts, DateTime now, CancellationToken cancellationToken)
    {
        var result = new List<Candidate>();
        foreach (var reservation in (await reservations.GetByStatusesAsync([ReservationStatus.Approved, ReservationStatus.Booked], cancellationToken))
                 .Where(item => item.StartAt <= now && (item.EndAt ?? item.StartAt) >= now))
        {
            foreach (var item in reservation.Items)
            {
                var busy = openCheckOuts.FirstOrDefault(checkOut => checkOut.AssetId == item.AssetId && checkOut.ReservationId != reservation.Id);
                if (busy is null)
                {
                    continue;
                }

                var exception = New(MovementCustodyExceptionType.ReservationConflict, item.AssetId, item.AssetCode, item.AssetName,
                    $"{reservation.ReservationNumber} started but the asset is in use", "Reservation", "Reservation service");
                exception.Details = $"Reserved from {reservation.StartAt:dd MMM yyyy HH:mm} UTC; still checked out on {busy.TransactionNumber} to {busy.CheckedOutTo.CustodianName}.";
                exception.ClientId = reservation.ClientId;
                exception.ExpectedLocation = reservation.Location?.Name;
                exception.CurrentCustodian = busy.CheckedOutTo;
                (exception.LinkedType, exception.LinkedId, exception.LinkedNumber) = ("Reservation", reservation.Id, reservation.ReservationNumber);
                exception.DetectedAt = reservation.StartAt ?? now;
                result.Add(new Candidate(exception, $"reservation:{reservation.Id}:{item.AssetId}"));
            }
        }

        return result;
    }

    private async Task<IEnumerable<Candidate>> TagIssuesAsync(IReadOnlyList<AssetCurrentLocation> tracked, CancellationToken cancellationToken)
    {
        var result = new List<Candidate>();
        var withTags = tracked.Where(item => !string.IsNullOrWhiteSpace(item.TagId)).ToList();
        foreach (var group in withTags.GroupBy(item => item.TagId!, StringComparer.OrdinalIgnoreCase).Where(group => group.Select(item => item.AssetId).Distinct().Count() > 1))
        {
            foreach (var location in group)
            {
                var exception = New(MovementCustodyExceptionType.TagMappingIssue, location.AssetId, null, null,
                    $"Tag {group.Key} is mapped to {group.Count()} assets", "Tracking & IoT", DeviceOf(location));
                exception.Details = $"Assets sharing the tag: {string.Join(", ", group.Select(item => item.AssetId))}.";
                exception.ObservedLocation = PlaceOf(location);
                result.Add(new Candidate(exception, $"tag:shared:{group.Key}:{location.AssetId}"));
            }
        }

        var snapshots = withTags.Count == 0 ? new Dictionary<string, AssetSnapshot>()
            : await assets.GetManyAsync(withTags.Select(item => item.AssetId).Distinct().ToList(), cancellationToken);
        foreach (var location in withTags.Where(item => !snapshots.ContainsKey(item.AssetId)
                                                        || snapshots[item.AssetId].Lifecycle is AssetLifecycle.Disposed or AssetLifecycle.Retired))
        {
            var known = snapshots.GetValueOrDefault(location.AssetId);
            var exception = New(MovementCustodyExceptionType.TagMappingIssue, location.AssetId, known?.Code, known?.Name,
                known is null ? $"Tag {location.TagId} reports an asset not in the register" : $"Tag {location.TagId} is on a {known.Lifecycle} asset",
                "Tracking & IoT", DeviceOf(location));
            exception.ObservedLocation = PlaceOf(location);
            result.Add(new Candidate(exception, $"tag:asset:{location.TagId}:{location.AssetId}"));
        }

        return result;
    }

    private static string DeviceOf(AssetCurrentLocation location) =>
        string.Join(" ", new[] { location.Technology, location.GatewayName ?? location.GatewayId ?? location.TagId }.Where(part => !string.IsNullOrWhiteSpace(part)))
            is { Length: > 0 } device ? device : "Tracking & IoT";

    private static string PlaceOf(AssetCurrentLocation location) =>
        location.LocationPath ?? (string.Join(" › ", new[] { location.FloorName, location.ZoneName }.Where(part => !string.IsNullOrWhiteSpace(part)))
            is { Length: > 0 } place ? place : "Unknown");
}
