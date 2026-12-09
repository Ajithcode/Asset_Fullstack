using A360.Domain.Policies;
using A360.MovementCustody.Integration.Assets;
using A360.MovementCustody.Integration.Availability;

namespace A360.MovementCustody.Integration.Administration;

/// <summary>
/// Enforces Administration's Movement &amp; Custody policies when saving: a scope where the transaction is not allowed,
/// a check-out or reservation longer than its maximum, a reservation booked too far ahead, a custodian type or
/// movement type the policy does not permit. Resolved per asset (company → site → category → asset).
/// </summary>
public sealed class PolicyRule(IPolicyProvider policies, IAssetCatalog assets, TimeProvider? clock = null) : IAvailabilityRule
{
    public int Order => 5;

    public async Task<IReadOnlyList<AvailabilityBlock>> CheckAsync(AvailabilityRequest request, CancellationToken cancellationToken)
    {
        var type = request.Operation switch
        {
            AvailabilityOperation.CheckOut => MovementCustodyPolicyTypes.CheckOut,
            AvailabilityOperation.Reservation => MovementCustodyPolicyTypes.Reservation,
            _ => MovementCustodyPolicyTypes.Movement
        };

        var set = await policies.LoadAsync(type, request.ClientId, cancellationToken);
        if (set.IsEmpty)
        {
            return [];
        }

        var found = await assets.GetManyAsync(request.AssetIds, cancellationToken);
        var now = (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;
        var hours = (request.ToUtc - request.FromUtc).TotalHours;
        var blocks = new List<AvailabilityBlock>();

        foreach (var assetId in request.AssetIds)
        {
            if (!found.TryGetValue(assetId, out var asset))
            {
                continue; // reported by the lifecycle rule
            }

            var policy = set.For(asset);
            var rules = policy.Rules;
            string Source(string field) => policy.Sources.TryGetValue(field, out var source) ? source.PolicyName : "policy";
            void Block(string reason, string field) =>
                blocks.Add(new AvailabilityBlock(asset.Id, SourceModules.Administration, reason, Source(field)));

            if (rules.Allowed == false)
            {
                Block($"{Verb(request.Operation)} of {asset.Code} is not allowed", nameof(rules.Allowed));
                continue;
            }

            if (request.Operation != AvailabilityOperation.Movement && rules.MaxDurationHours is { } max && hours > max + 1e-6)
            {
                Block($"{Verb(request.Operation)} of {asset.Code} is limited to {max:0.#} h; {hours:0.#} h was asked", nameof(rules.MaxDurationHours));
            }

            if (request.Operation == AvailabilityOperation.Reservation && rules.MaxAdvanceDays is { } days && request.FromUtc > now.AddDays(days))
            {
                Block($"{asset.Code} can be reserved at most {days} days ahead", nameof(rules.MaxAdvanceDays));
            }

            if (request.Operation == AvailabilityOperation.CheckOut && request.CustodianType is { } custodian
                && rules.AllowedCustodianTypes is { Count: > 0 } custodians
                && !custodians.Contains(custodian, StringComparer.OrdinalIgnoreCase))
            {
                Block($"{asset.Code} cannot be checked out to a {custodian} (allowed: {string.Join(", ", custodians)})", nameof(rules.AllowedCustodianTypes));
            }

            if (request.Operation == AvailabilityOperation.Movement && request.MovementTypeOf(assetId) is { } movementType
                && rules.AllowedMovementTypes is { Count: > 0 } movementTypes
                && !movementTypes.Contains(movementType, StringComparer.OrdinalIgnoreCase))
            {
                Block($"{asset.Code} cannot have a {movementType} movement (allowed: {string.Join(", ", movementTypes)})", nameof(rules.AllowedMovementTypes));
            }
        }

        return blocks;
    }

    private static string Verb(AvailabilityOperation operation) => operation switch
    {
        AvailabilityOperation.CheckOut => "Check-out",
        AvailabilityOperation.Reservation => "Reservation",
        _ => "Movement"
    };
}
