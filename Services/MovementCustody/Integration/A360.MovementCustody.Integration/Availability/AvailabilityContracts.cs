namespace A360.MovementCustody.Integration.Availability;

/// <summary>The kind of transaction being saved; rules may treat them differently (e.g. a movement ignores bookings).</summary>
public enum AvailabilityOperation
{
    CheckOut,
    Reservation,
    Movement
}

/// <summary>What is about to be saved: which assets, for which period, and which own records to ignore.</summary>
/// <param name="ExcludeReservationId">The reservation being fulfilled or edited: it does not conflict with itself.</param>
/// <param name="ClientId">Whose policies apply.</param>
/// <param name="CustodianType">Check-out / custody: Employee, Department, Vendor or Other.</param>
/// <param name="MovementTypeByAsset">Movement type per asset id (a bulk request may mix types).</param>
/// <param name="DestinationSiteByAsset">Movement: destination site id per asset id.</param>
public sealed record AvailabilityRequest(
    AvailabilityOperation Operation,
    IReadOnlyCollection<string> AssetIds,
    DateTime FromUtc,
    DateTime ToUtc,
    string? ExcludeReservationId = null,
    string? ExcludeCheckOutId = null,
    string? ExcludeMovementId = null,
    string? ClientId = null,
    string? CustodianType = null,
    IReadOnlyDictionary<string, string>? MovementTypeByAsset = null,
    IReadOnlyDictionary<string, string>? DestinationSiteByAsset = null)
{
    public string? MovementTypeOf(string assetId) =>
        MovementTypeByAsset is not null && MovementTypeByAsset.TryGetValue(assetId, out var type) ? type : null;

    /// <summary>Movement: the site the asset is going to, when known.</summary>
    public string? DestinationSiteOf(string assetId) =>
        DestinationSiteByAsset is not null && DestinationSiteByAsset.TryGetValue(assetId, out var site) ? site : null;
}

/// <summary>Why one asset cannot be used.</summary>
/// <param name="Source">The module that blocks it, e.g. Assets, Maintenance, Inspection.</param>
/// <param name="Reference">The blocking record, e.g. WO-2026-014 or RSV-2026-0003.</param>
public sealed record AvailabilityBlock(string AssetId, string Source, string Reason, string? Reference = null)
{
    public override string ToString() => Reference is null ? $"{Source}: {Reason}" : $"{Source}: {Reason} ({Reference})";
}

/// <summary>One availability check. Rules read inside the save transaction, so they see what the save will commit against.</summary>
public interface IAvailabilityRule
{
    /// <summary>Lower runs first (Assets lifecycle before the rest, so a disposed asset reports that alone).</summary>
    int Order { get; }

    Task<IReadOnlyList<AvailabilityBlock>> CheckAsync(AvailabilityRequest request, CancellationToken cancellationToken);
}

/// <summary>Thrown inside the save transaction when a rule blocks; the transaction is aborted and nothing is written.</summary>
public sealed class AvailabilityBlockedException(IReadOnlyList<AvailabilityBlock> blocks)
    : Exception("Not available: " + string.Join("; ", blocks))
{
    public IReadOnlyList<AvailabilityBlock> Blocks { get; } = blocks;
}
