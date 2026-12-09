using A360.MovementCustody.Api.Board;
using A360.MovementCustody.Api.Contracts;
using A360.Security;
using static A360.MovementCustody.Api.Endpoints.EndpointSupport;

namespace A360.MovementCustody.Api.Endpoints;

/// <summary>The Assignment / Ownership screen: summary cards, filter lists, tabbed asset table and export.</summary>
public static class OwnershipBoardEndpoints
{
    private const int DefaultPageSize = 10;
    private const int MaxPageSize = 100;

    public static RouteGroupBuilder MapOwnershipBoardEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/ownership-assignments/board")
            .WithTags("OwnershipBoard");

        group.MapGet("/summary", GetSummaryAsync).WithName("GetOwnershipBoardSummary");
        group.MapGet("/filters", GetFiltersAsync).WithName("GetOwnershipBoardFilters");
        group.MapGet("", GetRowsAsync).WithName("GetOwnershipBoardRows");
        group.MapGet("/export", ExportAsync).WithName("ExportOwnershipBoard");

        return group;
    }

    private static async Task<IResult> GetSummaryAsync(
        string? clientId,
        OwnershipBoardBuilder builder,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var snapshot = await builder.LoadAsync(ClientScope(currentUser, clientId), cancellationToken);
        return Results.Ok(OwnershipBoardBuilder.Summary(snapshot));
    }

    private static async Task<IResult> GetFiltersAsync(
        string? clientId,
        OwnershipBoardBuilder builder,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var snapshot = await builder.LoadAsync(ClientScope(currentUser, clientId), cancellationToken);
        return Results.Ok(OwnershipBoardBuilder.Filters(snapshot));
    }

    /// <param name="tab">assigned (default), unassigned, ownership, reassignment or pending-approval.</param>
    private static async Task<IResult> GetRowsAsync(
        [AsParameters] OwnershipBoardQuery query,
        int? page,
        int? pageSize,
        OwnershipBoardBuilder builder,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var tab = OwnershipBoardTabs.Normalize(query.Tab);
        if (tab is null)
        {
            return BadTab();
        }

        var snapshot = await builder.LoadAsync(ClientScope(currentUser, query.ClientId), cancellationToken);
        var (rows, counts) = OwnershipBoardBuilder.Rows(snapshot, query, tab);

        var size = Math.Clamp(pageSize ?? DefaultPageSize, 1, MaxPageSize);
        var totalPages = Math.Max(1, (int)Math.Ceiling(rows.Count / (double)size));
        var current = Math.Clamp(page ?? 1, 1, totalPages);

        return Results.Ok(new OwnershipBoardPageResponse(
            tab,
            rows.Skip((current - 1) * size).Take(size).ToList(),
            current,
            size,
            rows.Count,
            totalPages,
            counts));
    }

    /// <summary>The Export button: every row of the tab with the filters applied, as CSV.</summary>
    private static async Task<IResult> ExportAsync(
        [AsParameters] OwnershipBoardQuery query,
        OwnershipBoardBuilder builder,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var tab = OwnershipBoardTabs.Normalize(query.Tab);
        if (tab is null)
        {
            return BadTab();
        }

        var snapshot = await builder.LoadAsync(ClientScope(currentUser, query.ClientId), cancellationToken);
        var (rows, _) = OwnershipBoardBuilder.Rows(snapshot, query, tab);

        return CsvFile.Result(
            $"assignment-ownership-{tab}-{DateTime.UtcNow:yyyyMMdd}.csv",
            ["Asset ID", "Asset Name", "Category", "Asset Type", "Model", "Current Owner", "Ownership Type",
             "Assigned To", "Assignment Type", "Assigned Date", "Assigned Until", "Location", "Status",
             "Assignment No", "Change Request No", "Requested Owner", "Requested Ownership Type"],
            rows.Select(row => new[]
            {
                row.AssetCode, row.AssetName, row.Category, row.AssetType, row.Model, row.CurrentOwner, row.OwnershipType,
                row.AssignedTo?.Name, row.AssignmentType, CsvFile.Date(row.AssignedDate), CsvFile.Date(row.AssignedUntil), row.Location, row.Status,
                row.AssignmentNumber, row.ChangeRequestNumber, row.PendingOwner, row.PendingOwnershipType
            }));
    }

    private static IResult BadTab() =>
        Results.BadRequest(new { message = $"tab must be one of: {string.Join(", ", OwnershipBoardTabs.All)}" });
}
