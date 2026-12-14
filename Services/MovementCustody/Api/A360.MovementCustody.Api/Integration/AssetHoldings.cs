using A360.MovementCustody.Domain.Entities;
using A360.MovementCustody.Integration.Assets;
using A360.MovementCustody.Integration.Availability;
using A360.MovementCustody.Repository.Repositories;

namespace A360.MovementCustody.Api.Integration;

/// <summary>
/// What else holds an asset over some days: an open check-out, a held reservation (Approved, Booked, In Use) or a
/// temporary transfer. Used where a whole-day plan needs the asset (temporary transfers, movement plans); the
/// availability guard covers the source-module rules.
/// </summary>
public sealed class AssetHoldings(
    IAssetCheckOutRepository checkOuts,
    IAssetReservationRepository reservations,
    ITemporaryTransferRepository transfers)
{
    /// <param name="startDate">First day (date part used).</param>
    /// <param name="endDate">Last day, included.</param>
    public async Task<List<AvailabilityBlock>> BlocksAsync(
        AssetSnapshot asset, DateTime startDate, DateTime endDate, string? excludeTransferId, CancellationToken cancellationToken)
    {
        var from = startDate.Date;
        var to = endDate.Date.AddDays(1);
        var blocks = new List<AvailabilityBlock>();
        if (await checkOuts.GetOpenForAssetAsync(asset.Id, cancellationToken) is { } checkOut)
        {
            blocks.Add(new AvailabilityBlock(asset.Id, "Check-Out", $"{asset.Code} is checked out", checkOut.TransactionNumber));
        }

        foreach (var reservation in await reservations.GetOverlappingAsync(asset.Keys, from, to, ReservationStatus.Holding, cancellationToken))
        {
            blocks.Add(new AvailabilityBlock(asset.Id, "Reservation",
                $"{asset.Code} is reserved {reservation.StartAt:dd MMM}–{reservation.EndAt:dd MMM yyyy}", reservation.ReservationNumber));
        }

        foreach (var other in await transfers.GetHoldingAsync([asset.Id], from, to, excludeTransferId, cancellationToken))
        {
            blocks.Add(new AvailabilityBlock(asset.Id, "Temporary Transfer",
                $"{asset.Code} is on temporary transfer to {other.Destination.Label} ({other.StartDate:dd MMM}–{other.ExpectedReturnDate:dd MMM yyyy})",
                other.TransferNumber));
        }

        return blocks;
    }
}
