using A360.MovementCustody.Api.Contracts;
using A360.MovementCustody.Domain.Entities;
using A360.MovementCustody.Repository.Repositories;

namespace A360.MovementCustody.Api.Board;

/// <summary>
/// Builds the Assignment / Ownership screen from three sources: registered assets (Asset service),
/// ownership assignments and ownership change requests (this service).
/// An asset's current owner and ownership type come from its latest approved change request, else from its registration.
/// </summary>
public sealed class OwnershipBoardBuilder(
    IRegisteredAssetReader assetReader,
    IOwnershipAssignmentRepository assignmentRepository,
    IOwnershipChangeRequestRepository changeRepository)
{
    private const string AllValue = "All";

    public async Task<OwnershipBoardSnapshot> LoadAsync(string? clientId, CancellationToken cancellationToken)
    {
        var assets = await assetReader.GetAllAsync(clientId, cancellationToken);
        var active = await assignmentRepository.SearchAsync(
            new OwnershipAssignmentFilter(null, OwnershipAssignmentStatus.Active, null, null, null, false, clientId),
            cancellationToken);
        var reassignments = await assignmentRepository.SearchAsync(
            new OwnershipAssignmentFilter(null, null, null, null, null, false, clientId, ReassignmentsOnly: true),
            cancellationToken);
        var approved = await changeRepository.SearchAsync(
            new OwnershipChangeFilter(null, OwnershipChangeStatus.Approved, null, null, clientId),
            cancellationToken);
        var pending = await changeRepository.SearchAsync(
            new OwnershipChangeFilter(null, OwnershipChangeStatus.PendingApproval, null, null, clientId),
            cancellationToken);

        return new OwnershipBoardSnapshot(assets, active, reassignments, approved, pending);
    }

    public static OwnershipBoardSummaryResponse Summary(OwnershipBoardSnapshot snapshot)
    {
        var monthStart = new DateTime(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        var total = snapshot.Assets.Count;
        var assigned = snapshot.Assets.Count(asset => snapshot.ActiveFor(asset) is not null);
        var unassigned = total - assigned;

        return new OwnershipBoardSummaryResponse(
            total,
            assigned,
            Percent(assigned, total),
            unassigned,
            Percent(unassigned, total),
            snapshot.Reassignments.Count(assignment => assignment.CreatedAt >= monthStart),
            snapshot.Approved.Count(change => change.DecidedAt >= monthStart),
            snapshot.Pending.Count);
    }

    public static OwnershipBoardFiltersResponse Filters(OwnershipBoardSnapshot snapshot)
    {
        var ownershipTypes = OwnershipTypes.All
            .Concat(snapshot.Assets.Select(asset => snapshot.OwnershipOf(asset).OwnershipType).OfType<string>())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new OwnershipBoardFiltersResponse(
            Distinct(snapshot.Assets.Select(asset => asset.Category)),
            Distinct(snapshot.Assets.Select(asset => asset.AssetType)),
            OwnershipAssignmentTypes.All,
            ownershipTypes,
            OwnershipBoardStatus.All,
            OwnershipBoardTabs.All);
    }

    /// <summary>Rows of the query's tab plus the count of every tab, all with the query's filters applied.</summary>
    public static (IReadOnlyList<OwnershipBoardRow> Rows, OwnershipBoardTabCounts Counts) Rows(
        OwnershipBoardSnapshot snapshot,
        OwnershipBoardQuery query,
        string tab)
    {
        var byTab = new Dictionary<string, List<OwnershipBoardRow>>
        {
            [OwnershipBoardTabs.Assigned] = Filter(AssignedRows(snapshot), query),
            [OwnershipBoardTabs.Unassigned] = Filter(UnassignedRows(snapshot), query),
            [OwnershipBoardTabs.Ownership] = Filter(OwnershipRows(snapshot), query),
            [OwnershipBoardTabs.Reassignment] = Filter(ReassignmentRows(snapshot), query),
            [OwnershipBoardTabs.PendingApproval] = Filter(PendingRows(snapshot), query)
        };

        var counts = new OwnershipBoardTabCounts(
            byTab[OwnershipBoardTabs.Assigned].Count,
            byTab[OwnershipBoardTabs.Unassigned].Count,
            byTab[OwnershipBoardTabs.Ownership].Count,
            byTab[OwnershipBoardTabs.Reassignment].Count,
            byTab[OwnershipBoardTabs.PendingApproval].Count);

        return (byTab[tab], counts);
    }

    private static IEnumerable<OwnershipBoardRow> AssignedRows(OwnershipBoardSnapshot snapshot) =>
        snapshot.Active
            .Select(assignment => AssignmentRow(snapshot, assignment, ActiveStatus(assignment)))
            .OrderByDescending(row => row.AssignedDate);

    private static IEnumerable<OwnershipBoardRow> UnassignedRows(OwnershipBoardSnapshot snapshot) =>
        snapshot.Assets
            .Where(asset => snapshot.ActiveFor(asset) is null)
            .Select(asset => AssetRow(snapshot, asset, null, OwnershipBoardStatus.Unassigned))
            .OrderBy(row => row.AssetCode, StringComparer.OrdinalIgnoreCase);

    private static IEnumerable<OwnershipBoardRow> OwnershipRows(OwnershipBoardSnapshot snapshot) =>
        snapshot.Assets
            .Select(asset => snapshot.ActiveFor(asset) is { } assignment
                ? AssetRow(snapshot, asset, assignment, ActiveStatus(assignment))
                : AssetRow(snapshot, asset, null, OwnershipBoardStatus.Unassigned))
            .OrderBy(row => row.AssetCode, StringComparer.OrdinalIgnoreCase);

    private static IEnumerable<OwnershipBoardRow> ReassignmentRows(OwnershipBoardSnapshot snapshot) =>
        snapshot.Reassignments
            .Select(assignment => AssignmentRow(snapshot, assignment, assignment.Status switch
            {
                OwnershipAssignmentStatus.Active when OwnershipAssignmentResponse.Expired(assignment) => OwnershipBoardStatus.Expired,
                OwnershipAssignmentStatus.Active => OwnershipBoardStatus.Reassigned,
                _ => OwnershipBoardStatus.Released
            }))
            .OrderByDescending(row => row.AssignedDate);

    private static IEnumerable<OwnershipBoardRow> PendingRows(OwnershipBoardSnapshot snapshot) =>
        snapshot.Pending.Select(change =>
        {
            var asset = snapshot.AssetFor(change.AssetId) ?? Placeholder(change.AssetId, change.AssetTag, change.AssetName);
            var row = AssetRow(snapshot, asset, snapshot.ActiveFor(asset), OwnershipBoardStatus.PendingApproval);
            return row with
            {
                CurrentOwner = change.FromOwner,
                OwnershipType = change.FromOwnershipType,
                ChangeRequestId = change.Id,
                ChangeRequestNumber = change.RequestNumber,
                PendingOwner = change.ToOwner,
                PendingOwnershipType = change.ToOwnershipType
            };
        });

    private static OwnershipBoardRow AssignmentRow(OwnershipBoardSnapshot snapshot, OwnershipAssignment assignment, string status)
    {
        var asset = snapshot.AssetFor(assignment.AssetId) ?? Placeholder(assignment.AssetId, assignment.AssetTag, assignment.AssetName);
        return AssetRow(snapshot, asset, assignment, status);
    }

    private static OwnershipBoardRow AssetRow(
        OwnershipBoardSnapshot snapshot,
        RegisteredAsset asset,
        OwnershipAssignment? assignment,
        string status)
    {
        var ownership = snapshot.OwnershipOf(asset);
        var pending = snapshot.PendingFor(asset);

        return new OwnershipBoardRow(
            asset.Id,
            asset.Code,
            asset.AssetTag ?? assignment?.AssetTag,
            asset.AssetName ?? assignment?.AssetName,
            asset.Category,
            asset.AssetType,
            asset.Model,
            ownership.Owner,
            ownership.OwnershipType,
            assignment?.AssignedTo,
            assignment?.AssignmentType,
            assignment?.EffectiveFrom,
            assignment?.EffectiveTo,
            asset.Location,
            status,
            assignment?.Id,
            assignment?.AssignmentNumber,
            pending?.Id,
            pending?.RequestNumber,
            pending?.ToOwner,
            pending?.ToOwnershipType);
    }

    private static string ActiveStatus(OwnershipAssignment assignment) =>
        OwnershipAssignmentResponse.Expired(assignment) ? OwnershipBoardStatus.Expired : OwnershipBoardStatus.Assigned;

    /// <summary>For an assignment or request whose asset is no longer registered: show what the record copied.</summary>
    private static RegisteredAsset Placeholder(string assetId, string? tag, string? name) =>
        new(assetId, null, tag, name, null, null, null, null, null, null, null);

    private static List<OwnershipBoardRow> Filter(IEnumerable<OwnershipBoardRow> rows, OwnershipBoardQuery query)
    {
        var search = query.Search?.Trim();

        return rows
            .Where(row => Matches(row.Category, query.Category)
                && Matches(row.AssetType, query.AssetType)
                && Matches(row.AssignmentType, query.AssignmentType)
                && Matches(row.OwnershipType, query.OwnershipType)
                && Matches(row.Status, query.Status))
            .Where(row => string.IsNullOrEmpty(search) || new[]
            {
                row.AssetCode, row.AssetTag, row.AssetName, row.Model, row.CurrentOwner,
                row.AssignedTo?.Name, row.AssignedTo?.Code, row.AssignmentNumber, row.ChangeRequestNumber
            }.Any(value => value?.Contains(search, StringComparison.OrdinalIgnoreCase) == true))
            .ToList();
    }

    private static bool Matches(string? value, string? wanted) =>
        string.IsNullOrWhiteSpace(wanted)
        || wanted.StartsWith(AllValue, StringComparison.OrdinalIgnoreCase)
        || string.Equals(value, wanted.Trim(), StringComparison.OrdinalIgnoreCase);

    private static decimal Percent(int part, int total) =>
        total == 0 ? 0 : Math.Round(part * 100m / total, 1);

    private static List<string> Distinct(IEnumerable<string?> values) =>
        values.OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();
}

/// <summary>Everything the board needs, loaded once per request and indexed by asset.</summary>
public sealed class OwnershipBoardSnapshot
{
    private readonly Dictionary<string, RegisteredAsset> _assetsByKey = new(StringComparer.Ordinal);
    private readonly Dictionary<string, OwnershipAssignment> _activeByAsset = new(StringComparer.Ordinal);
    private readonly Dictionary<string, OwnershipChangeRequest> _latestApprovedByAsset = new(StringComparer.Ordinal);
    private readonly Dictionary<string, OwnershipChangeRequest> _pendingByAsset = new(StringComparer.Ordinal);

    public OwnershipBoardSnapshot(
        IReadOnlyList<RegisteredAsset> assets,
        IReadOnlyCollection<OwnershipAssignment> active,
        IReadOnlyCollection<OwnershipAssignment> reassignments,
        IReadOnlyCollection<OwnershipChangeRequest> approved,
        IReadOnlyCollection<OwnershipChangeRequest> pending)
    {
        Assets = assets;
        Active = active;
        Reassignments = reassignments;
        Approved = approved;
        Pending = pending;

        // Assignments and requests may name an asset by its _id or by its registration id.
        foreach (var asset in assets)
        {
            _assetsByKey[asset.Id] = asset;
            if (asset.RegistrationId is not null)
            {
                _assetsByKey.TryAdd(asset.RegistrationId, asset);
            }
        }

        foreach (var assignment in active.OrderByDescending(assignment => assignment.EffectiveFrom))
        {
            _activeByAsset.TryAdd(KeyOf(assignment.AssetId), assignment);
        }

        foreach (var change in approved.OrderByDescending(change => change.DecidedAt))
        {
            _latestApprovedByAsset.TryAdd(KeyOf(change.AssetId), change);
        }

        foreach (var change in pending)
        {
            _pendingByAsset.TryAdd(KeyOf(change.AssetId), change);
        }
    }

    public IReadOnlyList<RegisteredAsset> Assets { get; }
    public IReadOnlyCollection<OwnershipAssignment> Active { get; }
    public IReadOnlyCollection<OwnershipAssignment> Reassignments { get; }
    public IReadOnlyCollection<OwnershipChangeRequest> Approved { get; }
    public IReadOnlyCollection<OwnershipChangeRequest> Pending { get; }

    public RegisteredAsset? AssetFor(string assetId) => _assetsByKey.GetValueOrDefault(assetId);

    public OwnershipAssignment? ActiveFor(RegisteredAsset asset) => _activeByAsset.GetValueOrDefault(asset.Id);

    public OwnershipChangeRequest? PendingFor(RegisteredAsset asset) => _pendingByAsset.GetValueOrDefault(asset.Id);

    /// <summary>Latest approved change, else what the registration says.</summary>
    public (string? Owner, string? OwnershipType) OwnershipOf(RegisteredAsset asset)
    {
        if (!_latestApprovedByAsset.TryGetValue(asset.Id, out var change))
        {
            return (asset.Owner, asset.OwnershipType);
        }

        return (change.ToOwner ?? asset.Owner, change.ToOwnershipType ?? asset.OwnershipType);
    }

    /// <summary>The asset's _id when the asset is known, so both id forms land on the same entry.</summary>
    private string KeyOf(string assetId) => _assetsByKey.TryGetValue(assetId, out var asset) ? asset.Id : assetId;
}
