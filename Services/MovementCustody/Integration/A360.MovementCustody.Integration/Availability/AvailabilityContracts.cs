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
public sealed record AvailabilityRequest(
    AvailabilityOperation Operation,
    IReadOnlyCollection<string> AssetIds,
    DateTime FromUtc,
    DateTime ToUtc,
    string? ExcludeReservationId = null,
    string? ExcludeCheckOutId = null,
    string? ExcludeMovementId = null);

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
