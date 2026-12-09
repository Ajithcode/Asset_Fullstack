using A360.MovementCustody.Api.Board;
using A360.MovementCustody.Api.Contracts;
using A360.Security;
using static A360.MovementCustody.Api.Endpoints.EndpointSupport;

namespace A360.MovementCustody.Api.Endpoints;

/// <summary>
/// The Asset Movement / Movement Request screen: summary cards, filter lists, the request table with its
/// tabs and steps, and export. Create / edit / approve / dispatch / receive / delete use /api/asset-movements.
/// </summary>
public static class MovementBoardEndpoints
{
    private const int DefaultPageSize = 10;
    private const int MaxPageSize = 100;

    public static RouteGroupBuilder MapMovementBoardEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/asset-movements/board")
            .WithTags("MovementBoard");

        group.MapGet("/summary", GetSummaryAsync).WithName("GetMovementBoardSummary");
        group.MapGet("/filters", GetFilters).WithName("GetMovementBoardFilters");
        group.MapGet("", GetRowsAsync).WithName("GetMovementBoardRows");
        group.MapGet("/export", ExportAsync).WithName("ExportMovementBoard");

        return group;
    }

    private static async Task<IResult> GetSummaryAsync(
        string? clientId,
        MovementBoardBuilder builder,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var movements = await builder.LoadAsync(ClientScope(currentUser, clientId), null, null, cancellationToken);
        return Results.Ok(MovementBoardBuilder.Summary(movements));
    }

    private static IResult GetFilters() => Results.Ok(MovementBoardBuilder.Filters());

    private static async Task<IResult> GetRowsAsync(
        [AsParameters] MovementBoardQuery query,
        int? page,
        int? pageSize,
        MovementBoardBuilder builder,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var (view, stage, problem) = Parse(query);
        if (problem is not null)
        {
            return problem;
        }

        var movements = await builder.LoadAsync(ClientScope(currentUser, query.ClientId), query.From, query.To, cancellationToken);
        var (rows, counts) = MovementBoardBuilder.Rows(movements, query, view!, stage!, currentUser.GetCurrentUser()?.UserName);

        var size = Math.Clamp(pageSize ?? DefaultPageSize, 1, MaxPageSize);
        var totalPages = Math.Max(1, (int)Math.Ceiling(rows.Count / (double)size));
        var current = Math.Clamp(page ?? 1, 1, totalPages);

        return Results.Ok(new MovementBoardPageResponse(
            view!,
            stage!,
            rows.Skip((current - 1) * size).Take(size).ToList(),
            current,
            size,
            rows.Count,
            totalPages,
            counts));
    }

    /// <summary>The Export button: every row of the view and step with the filters applied, as CSV.</summary>
    private static async Task<IResult> ExportAsync(
        [AsParameters] MovementBoardQuery query,
        MovementBoardBuilder builder,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var (view, stage, problem) = Parse(query);
        if (problem is not null)
        {
            return problem;
        }

        var movements = await builder.LoadAsync(ClientScope(currentUser, query.ClientId), query.From, query.To, cancellationToken);
        var (rows, _) = MovementBoardBuilder.Rows(movements, query, view!, stage!, currentUser.GetCurrentUser()?.UserName);

        return CsvFile.Result(
            $"movement-requests-{stage}-{view}-{DateTime.UtcNow:yyyyMMdd}.csv",
            ["Request No", "Request Date", "Movement Type", "Assets", "Asset List", "From Location", "To Location",
             "Requested By", "Approver", "Priority", "Scheduled Date", "Status"],
            rows.Select(row => new[]
            {
                row.RequestNumber, CsvFile.DateTime(row.RequestDate), row.MovementType,
                row.AssetCount.ToString(System.Globalization.CultureInfo.InvariantCulture), string.Join("; ", row.AssetLabels),
                row.FromLocation, row.ToLocation, row.RequestedBy, row.Approver, row.Priority,
                CsvFile.Date(row.ScheduledDate), row.Status
            }));
    }

    private static (string? View, string? Stage, IResult? Problem) Parse(MovementBoardQuery query)
    {
        var view = MovementBoardViews.Normalize(query.View);
        if (view is null)
        {
            return (null, null, Results.BadRequest(new { message = $"view must be one of: {string.Join(", ", MovementBoardViews.All)}" }));
        }

        var stage = MovementBoardStages.Normalize(query.Stage);
        if (stage is null)
        {
            return (null, null, Results.BadRequest(new { message = $"stage must be one of: {string.Join(", ", MovementBoardStages.All)}" }));
        }

        if (query.From is not null && query.To is not null && query.To.Value.Date < query.From.Value.Date)
        {
            return (null, null, Results.BadRequest(new { message = "to cannot be before from" }));
        }

        return (view, stage, null);
    }
}
