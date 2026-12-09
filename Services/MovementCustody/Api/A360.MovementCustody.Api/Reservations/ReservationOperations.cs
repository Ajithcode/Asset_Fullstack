using A360.MovementCustody.Api.Contracts;
using A360.MovementCustody.Api.Endpoints;
using A360.MovementCustody.Api.Validation;
using A360.MovementCustody.Domain.Entities;
using A360.MovementCustody.Api.Integration;
using A360.MovementCustody.Repository.Repositories;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Repository.Repositories;
using A360.Repository.Sequences;
using A360.Security;

namespace A360.MovementCustody.Api.Reservations;

/// <summary>
/// What turns a booking into use: checking its assets out and in through Check-Out / Check-In (by a user or
/// automatically), keeping its usages in step with the check-outs, and moving its status as time passes.
/// </summary>
public sealed class ReservationOperations(
    IAssetReservationRepository reservationRepository,
    IAssetCheckOutRepository checkOutRepository,
    ICustodyRecordRepository custodyRepository,
    IRegisteredAssetReader assetReader,
    MovementCustodyIntegration integration,
    INumberingService numbering,
    ICurrentUserAccessor currentUser,
    IEventLogger eventLogger,
    ReservationSettings settings,
    ILogger<ReservationOperations> logger)
{
    public const string EntityName = "AssetReservation";
    private const int SaveAttempts = 3;
    private static readonly TimeSpan RetryAfter = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Checks out the reservation's assets (those named, else all not yet out) for the period that may be checked out
    /// now, to the person it is reserved for. Manual: all or nothing. Automatic: asset by asset, and an asset that
    /// cannot be checked out gets an error on its usage instead.
    /// </summary>
    public async Task<(AssetReservation? Reservation, IResult? Problem)> CheckOutAsync(
        AssetReservation reservation,
        IReadOnlyCollection<string>? assetIds,
        string? conditionOut,
        string? remarks,
        bool automatic,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        if (reservation.Status is not (ReservationStatus.Booked or ReservationStatus.InUse))
        {
            return (null, EndpointSupport.Conflict("Status", reservation.Status == ReservationStatus.Approved
                ? "Confirm the booking before checking the assets out"
                : $"A reservation that is {reservation.Status} cannot be checked out"));
        }

        var period = ReservationPlanner.CheckOutPeriod(reservation, now, settings);
        if (period is null)
        {
            var next = ReservationPlanner.CurrentOrNext(reservation, now);
            return (null, EndpointSupport.Conflict("Period", next is null
                ? "Every period of this reservation has ended"
                : $"The assets can be checked out from {next.Start.AddMinutes(-Math.Max(0, settings.EarlyCheckOutMinutes)):dd MMM yyyy HH:mm} UTC"));
        }

        var items = Select(reservation, assetIds, out var unknown);
        if (unknown.Count > 0)
        {
            return (null, Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["AssetIds"] = unknown.Select(id => $"{id} is not part of this reservation").ToArray()
            }));
        }

        var pending = items
            .Where(item => !reservation.Usages.Any(usage =>
                usage.AssetId == item.AssetId && usage.PeriodStart == period.Start && usage.CheckOutId is not null))
            .ToList();
        if (pending.Count == 0)
        {
            return (null, EndpointSupport.Conflict("AssetIds", "These assets are already checked out for the current period"));
        }

        var usages = new List<ReservationUsage>();

        // A check-out made earlier for this reservation whose usage was not saved (e.g. the service stopped) is reused.
        foreach (var item in pending.ToList())
        {
            if (await checkOutRepository.GetOpenForAssetAsync(item.AssetId, cancellationToken) is { } open && open.ReservationId == reservation.Id)
            {
                usages.Add(Usage(item.AssetId, period, open));
                pending.Remove(item);
            }
        }

        if (pending.Count > 0)
        {
            if (reservation.ReserveFor is null)
            {
                return (null, EndpointSupport.Conflict("ReserveFor", "The reservation has no person to check the assets out to"));
            }

            var groups = automatic ? pending.Select(item => new List<ReservationItem> { item }).ToList() : [pending];
            foreach (var group in groups)
            {
                var request = new CheckOutAssetsRequest(
                    group.Select(item => item.AssetId).ToList(),
                    reservation.ReserveFor,
                    period.End,
                    reservation.Location,
                    reservation.Purpose ?? reservation.RequestType,
                    Text.Clean(remarks) ?? $"Reservation {reservation.ReservationNumber}",
                    null,
                    conditionOut);

                var (created, problem) = await CheckOutEndpoints.CreateCheckOutsAsync(
                    request, reservation, checkOutRepository, custodyRepository, assetReader, reservationRepository,
                    integration, numbering, currentUser, eventLogger, cancellationToken);

                if (problem is null)
                {
                    usages.AddRange(created.Select(checkOut => Usage(checkOut.AssetId, period, checkOut)));
                }
                else if (!automatic)
                {
                    return (null, problem);
                }
                else
                {
                    usages.Add(new ReservationUsage
                    {
                        AssetId = group[0].AssetId,
                        PeriodStart = period.Start,
                        ExpectedReturnAt = period.End,
                        Error = Describe(problem),
                        ErrorAt = now
                    });
                }
            }
        }

        var saved = await SaveAsync(reservation.Id, current =>
        {
            foreach (var usage in usages)
            {
                var existing = current.Usages.FirstOrDefault(other =>
                    other.AssetId == usage.AssetId && other.PeriodStart == usage.PeriodStart);
                if (existing is null)
                {
                    current.Usages.Add(usage);
                }
                else if (existing.CheckOutId is null)
                {
                    current.Usages[current.Usages.IndexOf(existing)] = usage;
                }
            }

            return true;
        }, cancellationToken);

        foreach (var usage in usages.Where(usage => usage.CheckOutId is not null))
        {
            await eventLogger.LogAsync(EntityName, reservation.Id,
                $"{reservation.ReservationNumber}: {Code(reservation, usage.AssetId)} checked out ({usage.CheckOutNumber}){(automatic ? " automatically" : "")}",
                EventAction.Updated, cancellationToken);
        }

        return (saved, null);
    }

    /// <summary>Checks in the reservation's assets that are out (those named, else all).</summary>
    public async Task<(AssetReservation? Reservation, IResult? Problem)> CheckInAsync(
        AssetReservation reservation,
        ReservationCheckInRequest request,
        bool automatic,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        await ReconcileAsync(reservation, cancellationToken);

        var items = Select(reservation, request.AssetIds, out var unknown);
        if (unknown.Count > 0)
        {
            return (null, Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["AssetIds"] = unknown.Select(id => $"{id} is not part of this reservation").ToArray()
            }));
        }

        var open = reservation.Usages
            .Where(usage => ReservationPlanner.IsOpen(usage) && items.Any(item => item.AssetId == usage.AssetId))
            .ToList();
        if (open.Count == 0)
        {
            return (null, EndpointSupport.Conflict("AssetIds", "None of these assets is checked out"));
        }

        var checkedIn = new List<(ReservationUsage Usage, DateTime At)>();
        foreach (var usage in open)
        {
            var checkOut = await checkOutRepository.GetByIdAsync(usage.CheckOutId!, cancellationToken);
            if (checkOut is null || checkOut.IsDeleted || checkOut.Status != CheckOutStatus.CheckedOut)
            {
                continue;
            }

            // Automatic check-in happens at the end of the period, even if the worker runs a little later.
            var at = automatic ? ReservationPlanner.Min(checkOut.ExpectedReturnAt, now) : request.CheckedInAt ?? now;
            var errors = MovementCustodyValidationExtensions.ValidateCheckIn(
                at, request.ReturnedBy, request.ReturnLocation, request.Remarks, checkOut.CheckedOutAt, now);
            MovementCustodyValidationExtensions.ValidateMeterReadings(request.MeterReadings, open.Count, errors);
            if (errors.Count > 0)
            {
                return (null, Results.ValidationProblem(errors));
            }

            await CheckOutEndpoints.CompleteCheckInAsync(
                checkOut, at, request.ReturnedBy, request.ConditionIn, request.ReturnLocation,
                Text.Clean(request.Remarks) ?? (automatic ? $"Checked in automatically at the end of {reservation.ReservationNumber}" : null),
                checkOutRepository, custodyRepository, currentUser, eventLogger, cancellationToken,
                request.MeterReadings, integration.Maintenance);
            checkedIn.Add((usage, at));
        }

        var saved = await SaveAsync(reservation.Id, current =>
        {
            foreach (var (usage, at) in checkedIn)
            {
                if (current.Usages.FirstOrDefault(other => other.CheckOutId == usage.CheckOutId) is { } target)
                {
                    target.CheckedInAt ??= at;
                }
            }

            return true;
        }, cancellationToken);

        return (saved, null);
    }

    /// <summary>
    /// Brings the usages in step with their check-outs (checked in, extended or deleted in Check-Out / Check-In).
    /// Changes the reservation in memory only; returns true when something changed.
    /// </summary>
    public async Task<bool> ReconcileAsync(AssetReservation reservation, CancellationToken cancellationToken)
    {
        var changed = false;
        foreach (var usage in reservation.Usages.Where(ReservationPlanner.IsOpen).ToList())
        {
            var checkOut = await checkOutRepository.GetByIdAsync(usage.CheckOutId!, cancellationToken);
            if (checkOut is null || checkOut.IsDeleted)
            {
                // Deleted as entered by mistake: the asset was never really out.
                reservation.Usages.Remove(usage);
                changed = true;
            }
            else if (checkOut.Status == CheckOutStatus.CheckedIn)
            {
                usage.CheckedInAt = checkOut.CheckedInAt ?? DateTime.UtcNow;
                changed = true;
            }
            else if (usage.ExpectedReturnAt != checkOut.ExpectedReturnAt)
            {
                usage.ExpectedReturnAt = checkOut.ExpectedReturnAt;
                changed = true;
            }
        }

        return ReservationPlanner.RefreshStatus(reservation, DateTime.UtcNow) | changed;
    }

    /// <summary>The worker's run: keeps usages in step, makes automatic check-outs and check-ins, closes ended reservations.</summary>
    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var reservations = await reservationRepository.GetStartedAsync(
            now, [ReservationStatus.PendingApproval, .. ReservationStatus.Holding], cancellationToken);
        var updated = 0;

        foreach (var reservation in reservations)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                break;
            }

            try
            {
                updated += await RunOneAsync(reservation, now, cancellationToken) ? 1 : 0;
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                logger.LogWarning(exception, "Reservation {Number}: automatic update failed", reservation.ReservationNumber);
            }
        }

        return updated;
    }

    private async Task<bool> RunOneAsync(AssetReservation reservation, DateTime now, CancellationToken cancellationToken)
    {
        var changed = await ReconcileAsync(reservation, cancellationToken);
        if (changed && !await reservationRepository.SaveAsync(reservation, cancellationToken))
        {
            return false;
        }

        if (reservation.AutoCheckIn && reservation.Usages.Any(usage => ReservationPlanner.IsOpen(usage) && usage.ExpectedReturnAt <= now))
        {
            var due = reservation.Usages
                .Where(usage => ReservationPlanner.IsOpen(usage) && usage.ExpectedReturnAt <= now)
                .Select(usage => usage.AssetId)
                .ToList();
            var (saved, _) = await CheckInAsync(reservation, new ReservationCheckInRequest(due, null, null, null, null, null), true, cancellationToken);
            reservation = saved ?? reservation;
            changed = true;
        }

        if (reservation.AutoCheckOut
            && reservation.Status is ReservationStatus.Booked or ReservationStatus.InUse
            && reservation.Periods.FirstOrDefault(period => period.Start <= now && now < period.End) is { } period)
        {
            // Assets not yet out for this period; one whose check-out failed is tried again every few minutes.
            var missing = reservation.Items
                .Where(item => !reservation.Usages.Any(usage =>
                    usage.AssetId == item.AssetId && usage.PeriodStart == period.Start
                    && (usage.CheckOutId is not null || usage.ErrorAt > now.Add(-RetryAfter))))
                .Select(item => item.AssetId)
                .ToList();
            if (missing.Count > 0)
            {
                await CheckOutAsync(reservation, missing, null, null, true, cancellationToken);
                changed = true;
            }
        }

        return changed;
    }

    /// <summary>
    /// Applies a change to the stored reservation and saves it, reading it again and reapplying the change when someone
    /// else saved it meanwhile. The status is refreshed before each save. Returns the saved reservation.
    /// </summary>
    public async Task<AssetReservation?> SaveAsync(string id, Func<AssetReservation, bool> change, CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < SaveAttempts; attempt++)
        {
            var current = await reservationRepository.GetByIdAsync(id, cancellationToken);
            if (current is null)
            {
                return null;
            }

            if (!change(current))
            {
                return current;
            }

            ReservationPlanner.RefreshStatus(current, DateTime.UtcNow);
            EndpointSupport.Stamp(current, currentUser);
            if (await reservationRepository.SaveAsync(current, cancellationToken))
            {
                return current;
            }
        }

        logger.LogWarning("Reservation {Id}: not saved after {Attempts} attempts (changed by others meanwhile)", id, SaveAttempts);
        return null;
    }

    /// <summary>The items named by the ids (asset _id, code or tag), else all; unknown ids are returned apart.</summary>
    private static List<ReservationItem> Select(AssetReservation reservation, IReadOnlyCollection<string>? assetIds, out List<string> unknown)
    {
        unknown = [];
        var ids = assetIds?.Where(id => !string.IsNullOrWhiteSpace(id)).Select(id => id.Trim()).Distinct().ToList();
        if (ids is not { Count: > 0 })
        {
            return reservation.Items.ToList();
        }

        var items = new List<ReservationItem>();
        foreach (var id in ids)
        {
            var item = reservation.Items.FirstOrDefault(item => new[] { item.AssetId, item.AssetCode, item.AssetTag }
                .Any(value => string.Equals(value, id, StringComparison.OrdinalIgnoreCase)));
            if (item is null)
            {
                unknown.Add(id);
            }
            else if (!items.Contains(item))
            {
                items.Add(item);
            }
        }

        return items;
    }

    private static ReservationUsage Usage(string assetId, ReservationPeriod period, AssetCheckOut checkOut) => new()
    {
        AssetId = assetId,
        PeriodStart = period.Start,
        CheckOutId = checkOut.Id,
        CheckOutNumber = checkOut.TransactionNumber,
        CheckedOutAt = checkOut.CheckedOutAt,
        ExpectedReturnAt = checkOut.ExpectedReturnAt
    };

    private static string? Code(AssetReservation reservation, string assetId) =>
        reservation.Items.FirstOrDefault(item => item.AssetId == assetId)?.AssetCode ?? assetId;

    /// <summary>The message of a refused check-out, for the usage's error.</summary>
    private static string Describe(IResult problem) => problem switch
    {
        IValueHttpResult { Value: HttpValidationProblemDetails details } =>
            string.Join("; ", details.Errors.SelectMany(error => error.Value)),
        IValueHttpResult { Value: Microsoft.AspNetCore.Mvc.ProblemDetails details } => details.Detail ?? details.Title ?? "Check-out refused",
        _ => "Check-out refused"
    };
}
