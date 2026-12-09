using A360.MovementCustody.Api.Board;
using A360.MovementCustody.Api.Contracts;
using A360.Security;
using static A360.MovementCustody.Api.Endpoints.EndpointSupport;

namespace A360.MovementCustody.Api.Endpoints;

/// <summary>
/// The Check-Out / Check-In screen: summary cards, filter lists, tabbed transaction table and export.
/// Check-out, check-in, extend, edit and delete use <see cref="CheckOutEndpoints"/> (/api/check-outs).
/// </summary>
public static class CheckOutBoardEndpoints
{
    private const int DefaultPageSize = 10;
    private const int MaxPageSize = 100;

    public static RouteGroupBuilder MapCheckOutBoardEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/check-outs/board")
            .WithTags("CheckOutBoard");

        group.MapGet("/summary", GetSummaryAsync).WithName("GetCheckOutBoardSummary");
        group.MapGet("/filters", GetFiltersAsync).WithName("GetCheckOutBoardFilters");
        group.MapGet("", GetRowsAsync).WithName("GetCheckOutBoardRows");
        group.MapGet("/export", ExportAsync).WithName("ExportCheckOutBoard");

        return group;
    }

    /// <param name="utcOffsetMinutes">The user's offset from UTC (e.g. 240 for Dubai), for Due Today. Default 0.</param>
    private static async Task<IResult> GetSummaryAsync(
        string? clientId,
        int? utcOffsetMinutes,
        CheckOutBoardBuilder builder,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var snapshot = await builder.LoadAsync(ClientScope(currentUser, clientId), cancellationToken);
        return Results.Ok(CheckOutBoardBuilder.Summary(snapshot, utcOffsetMinutes));
    }

    private static async Task<IResult> GetFiltersAsync(
        string? clientId,
        CheckOutBoardBuilder builder,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var snapshot = await builder.LoadAsync(ClientScope(currentUser, clientId), cancellationToken);
        return Results.Ok(CheckOutBoardBuilder.Filters(snapshot));
    }

    /// <param name="tab">active (default), all, overdue, due-today or history.</param>
    private static async Task<IResult> GetRowsAsync(
        [AsParameters] CheckOutBoardQuery query,
        int? page,
        int? pageSize,
        CheckOutBoardBuilder builder,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var tab = CheckOutBoardTabs.Normalize(query.Tab);
        if (tab is null)
        {
            return BadTab();
        }

        var snapshot = await builder.LoadAsync(ClientScope(currentUser, query.ClientId), cancellationToken);
        var (rows, counts) = CheckOutBoardBuilder.Rows(snapshot, query, tab);

        var size = Math.Clamp(pageSize ?? DefaultPageSize, 1, MaxPageSize);
        var totalPages = Math.Max(1, (int)Math.Ceiling(rows.Count / (double)size));
        var current = Math.Clamp(page ?? 1, 1, totalPages);

        return Results.Ok(new CheckOutBoardPageResponse(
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
        [AsParameters] CheckOutBoardQuery query,
        CheckOutBoardBuilder builder,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var tab = CheckOutBoardTabs.Normalize(query.Tab);
        if (tab is null)
        {
            return BadTab();
        }

        var snapshot = await builder.LoadAsync(ClientScope(currentUser, query.ClientId), cancellationToken);
        var (rows, _) = CheckOutBoardBuilder.Rows(snapshot, query, tab);

        return CsvFile.Result(
            $"check-out-check-in-{tab}-{DateTime.UtcNow:yyyyMMdd}.csv",
            ["Transaction No", "Asset ID", "Asset Name", "Model", "Category", "Asset Type", "Checked-Out To", "Employee ID",
             "Department", "Purpose", "Location", "Check-Out Date & Time", "Expected Return", "Checked-In At", "Status",
             "Extensions"],
            rows.Select(row => new[]
            {
                row.TransactionNumber, row.AssetCode, row.AssetName, row.Model, row.Category, row.AssetType,
                row.CheckedOutTo.CustodianName, row.CheckedOutTo.CustodianCode, row.CheckedOutTo.DepartmentName, row.Purpose,
                row.CheckOutLocation, CsvFile.DateTime(row.CheckedOutAt), CsvFile.DateTime(row.ExpectedReturnAt),
                CsvFile.DateTime(row.CheckedInAt), row.Status,
                row.ExtensionCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
            }));
    }

    private static IResult BadTab() =>
        Results.BadRequest(new { message = $"tab must be one of: {string.Join(", ", CheckOutBoardTabs.Values)}" });
}
