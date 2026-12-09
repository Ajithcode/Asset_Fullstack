using A360.Domain.Policies;
using A360.MovementCustody.Api.Contracts;
using A360.MovementCustody.Integration.Administration;
using A360.MovementCustody.Integration.Assets;
using A360.MovementCustody.Integration.Availability;
using A360.Repository.Sequences;

namespace A360.MovementCustody.Api.Integration;

/// <summary>
/// What the Movement &amp; Custody endpoints need from the other modules, in one place: the availability guard,
/// Administration's policies and pick lists, and record numbering.
/// </summary>
public sealed class MovementCustodyIntegration(
    AvailabilityGuard guard,
    IPolicyProvider policies,
    IMasterListProvider masterLists,
    IAssetCatalog assets,
    INumberingService numbering,
    MaintenanceHandoff? maintenance = null)
{
    public const string Module = "Movement & Custody";

    public AvailabilityGuard Guard { get; } = guard;

    public IPolicyProvider Policies { get; } = policies;

    public IMasterListProvider MasterLists { get; } = masterLists;

    public IAssetCatalog Assets { get; } = assets;

    /// <summary>Sends a work order (damaged return) and meter readings to Maintenance at check-in; null in tests that do not need it.</summary>
    public MaintenanceHandoff? Maintenance { get; } = maintenance;

    /// <summary>
    /// The next number of a record type from Administration → Numbering Sequences (module "Movement &amp; Custody");
    /// without a sequence there, the existing format and counter.
    /// </summary>
    public Task<string> NextNumberAsync(string recordType, NumberingDefault fallback, string? clientId, CancellationToken cancellationToken) =>
        numbering.NextAsync(Module, recordType, fallback, clientId, cancellationToken);

    /// <summary>
    /// Approval levels from the Movement policy of the assets; when assets resolve to different policies, the one
    /// with the most levels (the strictest). Null when no policy sets levels, so the configured defaults apply.
    /// </summary>
    public async Task<List<MovementApproverRequest>?> MovementApproversAsync(
        IReadOnlyCollection<string> assetIds, string? clientId, CancellationToken cancellationToken)
    {
        var set = await Policies.LoadAsync(MovementCustodyPolicyTypes.Movement, clientId, cancellationToken);
        if (set.IsEmpty || assetIds.Count == 0)
        {
            return null;
        }

        var found = await Assets.GetManyAsync(assetIds, cancellationToken);
        var levels = found.Values
            .Select(asset => set.For(asset).Rules.ApprovalLevels)
            .Where(list => list is { Count: > 0 })
            .MaxBy(list => list!.Count);

        return levels?.Where(level => !level.Optional)
            .Select(level => new MovementApproverRequest(level.Role, null, null))
            .ToList();
    }

    /// <summary>409 listing why each blocked asset cannot be used.</summary>
    public static IResult Blocked(AvailabilityBlockedException blocked, string field, Func<string, string>? label = null) =>
        Results.ValidationProblem(new Dictionary<string, string[]>
        {
            [field] = [.. blocked.Blocks.Select(block => $"{label?.Invoke(block.AssetId) ?? block.AssetId}: {block}")]
        }, statusCode: StatusCodes.Status409Conflict);
}
