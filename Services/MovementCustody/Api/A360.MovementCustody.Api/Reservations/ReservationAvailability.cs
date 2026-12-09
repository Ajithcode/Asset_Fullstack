using A360.MovementCustody.Integration.Maintenance;
using A360.MovementCustody.Api.Contracts;
using A360.MovementCustody.Domain.Entities;
using A360.MovementCustody.Repository.Repositories;

namespace A360.MovementCustody.Api.Reservations;

/// <summary>
/// Whether assets are free for some periods. An asset is not free when, at an overlapping time, it is held by another
/// approved, booked or in-use reservation, is checked out and not due back before, is in someone's custody, or is under
/// maintenance; or when the period is longer than its category allows. Pending requests for the same time are warnings.
/// </summary>
public sealed class ReservationAvailability(
    IAssetReservationRepository reservationRepository,
    IAssetCheckOutRepository checkOutRepository,
    ICustodyRecordRepository custodyRepository,
    IMaintenanceWindowReader maintenanceReader,
    ReservationSettings settings)
{
    private static readonly string[] Retired = ["Disposed", "Retired", "Lost", "Stolen", "Scrapped", "Written Off", "Inactive"];

    public async Task<List<AssetAvailabilityResult>> CheckAsync(
        IReadOnlyList<RegisteredAsset> assets,
        IReadOnlyList<ReservationPeriod> periods,
        string? excludeReservationId,
        CancellationToken cancellationToken)
    {
        if (assets.Count == 0 || periods.Count == 0)
        {
            return [];
        }

        var now = DateTime.UtcNow;
        var from = periods.Min(period => period.Start);
        var to = periods.Max(period => period.End);
        var references = assets.SelectMany(References).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        var reservations = (await reservationRepository.GetOverlappingAsync(
                assets.Select(asset => asset.Id).ToList(), from, to,
                [ReservationStatus.PendingApproval, .. ReservationStatus.Holding], cancellationToken))
            .Where(reservation => reservation.Id != excludeReservationId)
            .ToList();
        var checkOuts = await checkOutRepository.GetOpenForAssetsAsync(references, cancellationToken);
        var maintenance = await maintenanceReader.GetAsync(references, from, to, cancellationToken);

        var results = new List<AssetAvailabilityResult>();
        foreach (var asset in assets)
        {
            var ids = References(asset).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var conflicts = new List<AvailabilityConflict>();
            var warnings = new List<AvailabilityConflict>();

            if (!settings.IsReservable(asset.Category))
            {
                conflicts.Add(new AvailabilityConflict("Asset", true, null, null, null, null, null,
                    $"{asset.Category ?? "This category"} assets cannot be reserved"));
            }

            if (asset.LifecycleStatus is { } lifecycle && Retired.Contains(lifecycle, StringComparer.OrdinalIgnoreCase))
            {
                conflicts.Add(new AvailabilityConflict("Asset", true, null, null, null, null, null, $"The asset is {lifecycle}"));
            }

            var maxHours = settings.MaxDurationFor(asset.Category);
            if (periods.Any(period => (period.End - period.Start).TotalHours > maxHours))
            {
                conflicts.Add(new AvailabilityConflict("Policy", true, null, null, null, null, null,
                    $"{asset.Category ?? "This asset"} can be reserved for at most {ReservationPlanner.DurationLabel(TimeSpan.FromHours(maxHours))}"));
            }

            foreach (var other in reservations.Where(item => item.Items.Any(reserved => ids.Contains(reserved.AssetId))))
            {
                var overlap = other.Periods.FirstOrDefault(taken =>
                    periods.Any(period => ReservationPlanner.Overlaps(period.Start, period.End, taken.Start, taken.End)));
                if (overlap is null)
                {
                    continue;
                }

                var holder = other.ReserveFor?.CustodianName ?? other.Requestor?.CustodianName;
                var holding = ReservationStatus.Holding.Contains(other.Status);
                var conflict = new AvailabilityConflict(
                    holding ? "Reservation" : "Pending Request", holding, other.ReservationNumber, other.Id, holder,
                    overlap.Start, overlap.End,
                    holding
                        ? $"Reserved for {holder} ({other.ReservationNumber}) {overlap.Start:dd MMM yyyy HH:mm} – {overlap.End:dd MMM yyyy HH:mm} UTC"
                        : $"A pending request ({other.ReservationNumber}) by {holder} asks for the same time");
                (holding ? conflicts : warnings).Add(conflict);
            }

            foreach (var checkOut in checkOuts.Where(item => ids.Contains(item.AssetId)))
            {
                if (excludeReservationId is not null && checkOut.ReservationId == excludeReservationId)
                {
                    continue;
                }

                var holder = checkOut.CheckedOutTo.CustodianName;
                if (periods.Any(period => checkOut.ExpectedReturnAt > period.Start && checkOut.CheckedOutAt < period.End))
                {
                    conflicts.Add(new AvailabilityConflict("Check-Out", true, checkOut.TransactionNumber, checkOut.Id, holder,
                        checkOut.CheckedOutAt, checkOut.ExpectedReturnAt,
                        $"Checked out to {holder} ({checkOut.TransactionNumber}) until {checkOut.ExpectedReturnAt:dd MMM yyyy HH:mm} UTC"));
                }
                else if (checkOut.ExpectedReturnAt <= now)
                {
                    warnings.Add(new AvailabilityConflict("Check-Out", false, checkOut.TransactionNumber, checkOut.Id, holder,
                        checkOut.CheckedOutAt, checkOut.ExpectedReturnAt,
                        $"Overdue: still with {holder} ({checkOut.TransactionNumber}), due back {checkOut.ExpectedReturnAt:dd MMM yyyy HH:mm} UTC"));
                }
            }

            foreach (var id in ids)
            {
                var custody = await custodyRepository.GetCurrentForAssetAsync(id, cancellationToken);
                // Custody opened by a check-out is covered by the check-out above.
                if (custody is null || custody.CheckOutId is not null)
                {
                    continue;
                }

                if (custody.ExpectedReturnDate is not { } due || periods.Any(period => due > period.Start))
                {
                    conflicts.Add(new AvailabilityConflict("Custody", true, custody.CustodyNumber, custody.Id,
                        custody.Custodian.CustodianName, custody.CheckedOutAt, custody.ExpectedReturnDate,
                        custody.ExpectedReturnDate is null
                            ? $"In the custody of {custody.Custodian.CustodianName} ({custody.CustodyNumber}) with no return date"
                            : $"In the custody of {custody.Custodian.CustodianName} ({custody.CustodyNumber}) until {custody.ExpectedReturnDate:dd MMM yyyy}"));
                }

                break;
            }

            foreach (var window in maintenance.Where(item => ids.Contains(item.AssetReference)))
            {
                if (periods.Any(period => ReservationPlanner.Overlaps(period.Start, period.End, window.Start, window.End)))
                {
                    conflicts.Add(new AvailabilityConflict("Maintenance", true, window.Reference, null, null, window.Start, window.End,
                        $"Under maintenance{(window.Reference is null ? "" : $" ({window.Reference})")} {window.Start:dd MMM yyyy HH:mm} – {window.End:dd MMM yyyy HH:mm} UTC"));
                }
            }

            results.Add(new AssetAvailabilityResult(
                asset.Id, asset.Code, asset.AssetName, asset.Category, conflicts.Count == 0, StatusOf(conflicts), conflicts, warnings));
        }

        return results;
    }

    public static string Message(IReadOnlyCollection<AssetAvailabilityResult> results)
    {
        var blocked = results.Where(result => !result.Available).ToList();
        if (results.Count == 0)
        {
            return "Select assets and a period to check availability.";
        }

        return blocked.Count == 0
            ? results.Count == 1
                ? "The selected asset is available for the requested period."
                : "All selected assets are available for the requested period."
            : $"{blocked.Count} of {results.Count} selected assets are not available: {string.Join(", ", blocked.Select(result => result.AssetCode))}";
    }

    private static string StatusOf(IReadOnlyList<AvailabilityConflict> conflicts) =>
        conflicts.Count == 0 ? "Available"
        : conflicts.Any(conflict => conflict.Type == "Check-Out") ? "In Use"
        : conflicts.Any(conflict => conflict.Type == "Maintenance") ? "Maintenance"
        : conflicts.Any(conflict => conflict.Type == "Reservation") ? "Reserved"
        : "Unavailable";

    /// <summary>The ids other records may use for the asset: _id, registration id and tag.</summary>
    public static IEnumerable<string> References(RegisteredAsset asset)
    {
        yield return asset.Id;
        if (asset.RegistrationId is { } registrationId && registrationId != asset.Id)
        {
            yield return registrationId;
        }

        if (asset.AssetTag is { } tag && tag != asset.Id && tag != asset.RegistrationId)
        {
            yield return tag;
        }
    }
}
