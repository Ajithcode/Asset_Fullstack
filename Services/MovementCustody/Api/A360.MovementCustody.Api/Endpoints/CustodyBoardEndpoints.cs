using A360.MovementCustody.Api.Board;
using A360.MovementCustody.Api.Contracts;
using A360.Security;
using static A360.MovementCustody.Api.Endpoints.EndpointSupport;

namespace A360.MovementCustody.Api.Endpoints;

/// <summary>
/// The Custody Management screen: summary cards, filter lists, tabbed custody table and export.
/// Assign / transfer / return / edit / delete use the custody record endpoints (/api/custody-records).
/// </summary>
public static class CustodyBoardEndpoints
{
    private const int DefaultPageSize = 10;
    private const int MaxPageSize = 100;

    public static RouteGroupBuilder MapCustodyBoardEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/custody-records/board")
            .WithTags("CustodyBoard");

        group.MapGet("/summary", GetSummaryAsync).WithName("GetCustodyBoardSummary");
        group.MapGet("/filters", GetFiltersAsync).WithName("GetCustodyBoardFilters");
        group.MapGet("", GetRowsAsync).WithName("GetCustodyBoardRows");
        group.MapGet("/export", ExportAsync).WithName("ExportCustodyBoard");

        return group;
    }

    private static async Task<IResult> GetSummaryAsync(
        string? clientId,
        CustodyBoardBuilder builder,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var snapshot = await builder.LoadAsync(ClientScope(currentUser, clientId), cancellationToken);
        return Results.Ok(CustodyBoardBuilder.Summary(snapshot));
    }

    private static async Task<IResult> GetFiltersAsync(
        string? clientId,
        CustodyBoardBuilder builder,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var snapshot = await builder.LoadAsync(ClientScope(currentUser, clientId), cancellationToken);
        return Results.Ok(CustodyBoardBuilder.Filters(snapshot));
    }

    /// <param name="tab">register (default), pending-handover, transfers, overdue or history.</param>
    private static async Task<IResult> GetRowsAsync(
        [AsParameters] CustodyBoardQuery query,
        int? page,
        int? pageSize,
        CustodyBoardBuilder builder,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var tab = CustodyBoardTabs.Normalize(query.Tab);
        if (tab is null)
        {
            return BadTab();
        }

        var snapshot = await builder.LoadAsync(ClientScope(currentUser, query.ClientId), cancellationToken);
        var (rows, counts) = CustodyBoardBuilder.Rows(snapshot, query, tab);

        var size = Math.Clamp(pageSize ?? DefaultPageSize, 1, MaxPageSize);
        var totalPages = Math.Max(1, (int)Math.Ceiling(rows.Count / (double)size));
        var current = Math.Clamp(page ?? 1, 1, totalPages);

        return Results.Ok(new CustodyBoardPageResponse(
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
        [AsParameters] CustodyBoardQuery query,
        CustodyBoardBuilder builder,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var tab = CustodyBoardTabs.Normalize(query.Tab);
        if (tab is null)
        {
            return BadTab();
        }

        var snapshot = await builder.LoadAsync(ClientScope(currentUser, query.ClientId), cancellationToken);
        var (rows, _) = CustodyBoardBuilder.Rows(snapshot, query, tab);

        return CsvFile.Result(
            $"custody-management-{tab}-{DateTime.UtcNow:yyyyMMdd}.csv",
            ["Custody No", "Asset ID", "Asset Name", "Category", "Asset Type", "Model", "Custodian", "Custodian Type",
             "Department", "Custody Type", "Custody From", "Expected Until", "Returned At", "Location", "Custody Status",
             "Acknowledged", "Transferred From"],
            rows.Select(row => new[]
            {
                row.CustodyNumber, row.AssetCode, row.AssetName, row.Category, row.AssetType, row.Model,
                row.Custodian.CustodianName, row.Custodian.CustodianType, row.Custodian.DepartmentName, row.CustodyType,
                CsvFile.DateTime(row.CustodyFrom), CsvFile.DateTime(row.ExpectedUntil), CsvFile.DateTime(row.ReturnedAt),
                row.Location, row.Status, row.Acknowledged ? "Yes" : "No", row.TransferredFrom
            }));
    }

    private static IResult BadTab() =>
        Results.BadRequest(new { message = $"tab must be one of: {string.Join(", ", CustodyBoardTabs.All)}" });
}
