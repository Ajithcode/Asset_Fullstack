using A360.MovementCustody.Domain.Entities;
using A360.MovementCustody.Integration.Availability;
using A360.MovementCustody.Repository.Repositories;

namespace A360.MovementCustody.Api.Integration;

/// <summary>
/// An asset promised or out on a temporary transfer cannot be checked out or reserved for the same days. Movements
/// are already blocked by the transfer's open Movement Request (<see cref="OpenMovementRule"/>).
/// </summary>
public sealed class TemporaryTransferRule(ITemporaryTransferRepository transfers) : IAvailabilityRule
{
    public int Order => 25;

    public async Task<IReadOnlyList<AvailabilityBlock>> CheckAsync(AvailabilityRequest request, CancellationToken cancellationToken)
    {
        if (request.Operation == AvailabilityOperation.Movement || request.AssetIds.Count == 0)
        {
            return [];
        }

        var holding = await transfers.GetHoldingAsync(request.AssetIds, request.FromUtc, request.ToUtc, null, cancellationToken);
        return holding
            .Select(transfer => new AvailabilityBlock(transfer.Asset.AssetId, "Temporary Transfer",
                TemporaryTransferStatus.Out.Contains(transfer.Status!)
                    ? $"{transfer.Asset.AssetCode ?? transfer.Asset.AssetId} is on loan to {transfer.Destination.Label} until {transfer.ExpectedReturnDate:dd MMM yyyy}"
                    : $"{transfer.Asset.AssetCode ?? transfer.Asset.AssetId} is booked for a temporary transfer {transfer.StartDate:dd MMM}–{transfer.ExpectedReturnDate:dd MMM yyyy}",
                transfer.TransferNumber))
            .DistinctBy(block => (block.AssetId, block.Reference))
            .ToList();
    }
}
