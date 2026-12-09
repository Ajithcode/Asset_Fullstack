using A360.MovementCustody.Api.Contracts;
using A360.MovementCustody.Api.Workflow;
using A360.MovementCustody.Domain.Entities;
using A360.MovementCustody.Repository.Repositories;

namespace A360.MovementCustody.Api.Board;

/// <summary>Builds the Movement Request screen from asset movements.</summary>
public sealed class MovementBoardBuilder(IAssetMovementRepository repository)
{
    private const string AllValue = "All";

    /// <summary>
    /// Submitted movements of the client (drafts are not on the board), optionally only those requested
    /// between two days (both included).
    /// </summary>
    public async Task<IReadOnlyCollection<AssetMovement>> LoadAsync(
        string? clientId,
        DateTime? from,
        DateTime? to,
        CancellationToken cancellationToken) =>
        (await repository.SearchAsync(
            new AssetMovementFilter(null, null, null, null, clientId, from?.Date, to?.Date.AddDays(1).AddTicks(-1)),
            cancellationToken))
        .Where(movement => movement.Status != AssetMovementStatus.Draft)
        .ToList();

    public static MovementBoardSummaryResponse Summary(IReadOnlyCollection<AssetMovement> movements)
    {
        var now = DateTime.UtcNow;
        var monthStart = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        int Count(string status) => movements.Count(movement => movement.Status == status);

        return new MovementBoardSummaryResponse(
            movements.Count,
            Count(AssetMovementStatus.Approved),
            Count(AssetMovementStatus.InTransit),
            Count(AssetMovementStatus.Requested),
            Count(AssetMovementStatus.Rejected),
            movements.Count(movement => movement.Status == AssetMovementStatus.Received && movement.ReceivedAt >= monthStart));
    }

    public static MovementBoardFiltersResponse Filters() => new(
        AssetMovementTypes.All,
        MovementBoardStatus.All,
        Validation.MovementCustodyValidationExtensions.MovementPriorities,
        MovementBoardViews.All,
        MovementBoardStages.All);

    /// <summary>Rows of the query's view and stage, plus the count of every view, all with the filters applied.</summary>
    public static (IReadOnlyList<MovementBoardRow> Rows, MovementBoardViewCounts Counts) Rows(
        IReadOnlyCollection<AssetMovement> movements,
        MovementBoardQuery query,
        string view,
        string stage,
        string? userName)
    {
        var stageStatuses = MovementBoardStages.Statuses(stage);
        var filtered = movements
            .Where(movement => stageStatuses is null || stageStatuses.Contains(movement.Status))
            .Select(movement => (Movement: movement, Row: Row(movement, userName)))
            .Where(item => Matches(item.Row.MovementType, query.MovementType)
                && Matches(item.Row.Status, query.Status)
                && Matches(item.Row.Priority, query.Priority)
                && Searched(item.Movement, query.Search))
            .OrderByDescending(item => item.Row.RequestDate)
            .ToList();

        var mine = filtered.Where(item => MovementWorkflow.IsRequester(item.Movement, userName)).ToList();
        var awaiting = filtered.Where(item => item.Row.CanApprove).ToList();

        var rows = view switch
        {
            MovementBoardViews.MyRequests => mine,
            MovementBoardViews.AwaitingMyApproval => awaiting,
            _ => filtered
        };

        return (rows.Select(item => item.Row).ToList(), new MovementBoardViewCounts(filtered.Count, mine.Count, awaiting.Count));
    }

    private static MovementBoardRow Row(AssetMovement movement, string? userName) => new(
        movement.Id,
        movement.MovementNumber,
        movement.RequestedAt ?? movement.CreatedAt,
        movement.MovementType,
        movement.Assets.Count,
        movement.Assets.Select(asset => asset.AssetTag ?? asset.AssetName ?? asset.AssetId).ToList(),
        movement.FromLocation.LocationPath,
        movement.ToLocation.LocationPath,
        movement.RequestedByName ?? movement.RequestedBy,
        MovementWorkflow.CurrentApproverLabel(movement),
        movement.Priority,
        movement.ScheduledDate,
        MovementBoardStatus.Of(movement.Status),
        MovementWorkflow.CanAct(movement, userName));

    /// <summary>Request no., asset tag / name / id, either location, requester or approver.</summary>
    private static bool Searched(AssetMovement movement, string? search)
    {
        if (string.IsNullOrWhiteSpace(search))
        {
            return true;
        }

        var term = search.Trim();
        bool Has(string? value) => value?.Contains(term, StringComparison.OrdinalIgnoreCase) == true;

        return Has(movement.MovementNumber)
            || Has(movement.FromLocation.LocationPath)
            || Has(movement.ToLocation.LocationPath)
            || Has(movement.RequestedBy)
            || Has(movement.RequestedByName)
            || Has(movement.Title)
            || movement.Assets.Any(asset => Has(asset.AssetTag) || Has(asset.AssetName) || Has(asset.AssetId));
    }

    private static bool Matches(string? value, string? wanted) =>
        string.IsNullOrWhiteSpace(wanted)
        || wanted.StartsWith(AllValue, StringComparison.OrdinalIgnoreCase)
        || string.Equals(value, wanted.Trim(), StringComparison.OrdinalIgnoreCase);
}
