using System.Globalization;
using A360.MovementCustody.Api.Board;
using A360.MovementCustody.Api.Contracts;
using A360.MovementCustody.Api.Reservations;
using static A360.MovementCustody.Api.Endpoints.EndpointSupport;

namespace A360.MovementCustody.Api.Endpoints;

/// <summary>
/// The Reservation Management screens: Approval / Booking (cards, tabs, table), Overdue Assets and the Availability
/// Calendar. Reservations themselves are changed through <see cref="ReservationEndpoints"/> (/api/reservations).
/// </summary>
public static class ReservationBoardEndpoints
{
    private const int DefaultPageSize = 10;
    private const int MaxPageSize = 100;

    public static RouteGroupBuilder MapReservationBoardEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/reservations")
            .WithTags("ReservationBoard");

        group.MapGet("/board", GetBoardAsync).WithName("GetReservationBoard");
        group.MapGet("/board/summary", GetSummaryAsync).WithName("GetReservationBoardSummary");
        group.MapGet("/board/filters", GetFiltersAsync).WithName("GetReservationBoardFilters");
        group.MapGet("/board/export", ExportBoardAsync).WithName("ExportReservationBoard");

        group.MapGet("/overdue", GetOverdueAsync).WithName("GetOverdueReservedAssets");
        group.MapGet("/overdue/filters", GetOverdueFiltersAsync).WithName("GetOverdueReservedAssetFilters");
        group.MapGet("/overdue/export", ExportOverdueAsync).WithName("ExportOverdueReservedAssets");

        group.MapGet("/calendar", GetCalendarAsync).WithName("GetReservationCalendar");
        group.MapGet("/calendar/summary", GetCalendarSummaryAsync).WithName("GetReservationCalendarSummary");
        group.MapGet("/calendar/filters", GetCalendarFiltersAsync).WithName("GetReservationCalendarFilters");
        group.MapGet("/calendar/export", ExportCalendarAsync).WithName("ExportReservationCalendar");
        group.MapGet("/calendar/assets/{assetId}", GetCalendarAssetAsync).WithName("GetReservationCalendarAsset");

        return group;
    }

    // ================================================================ Approval / Booking

    private static async Task<IResult> GetBoardAsync(
        [AsParameters] ReservationBoardQuery query,
        int? page,
        int? pageSize,
        ReservationServices services,
        CancellationToken cancellationToken)
    {
        if (ReservationBoardTabs.Normalize(query.Tab) is not { } tab)
        {
            return Results.BadRequest(new { message = $"tab must be one of: {string.Join(", ", ReservationBoardTabs.Values)}" });
        }

        var snapshot = await services.Board.LoadAsync(ClientScope(services.CurrentUser, query.ClientId), null, null, cancellationToken);
        var (rows, counts) = services.Board.Rows(snapshot, query, tab, services.UserName);
        var (items, current, size, totalPages) = Page(rows, page, pageSize);

        return Results.Ok(new ReservationBoardPageResponse(tab, items, current, size, rows.Count, totalPages, counts));
    }

    /// <summary>The cards (Total Requests, Approved, Pending Approval, Booked, Rejected, On-time Booking) for the filters.</summary>
    private static async Task<IResult> GetSummaryAsync(
        [AsParameters] ReservationBoardQuery query,
        ReservationServices services,
        CancellationToken cancellationToken)
    {
        var snapshot = await services.Board.LoadAsync(ClientScope(services.CurrentUser, query.ClientId), null, null, cancellationToken);
        return Results.Ok(ReservationBoardBuilder.Summary(services.Board.Matching(snapshot, query, services.UserName), snapshot.Now));
    }

    private static async Task<IResult> GetFiltersAsync(string? clientId, ReservationServices services, CancellationToken cancellationToken)
    {
        var snapshot = await services.Board.LoadAsync(ClientScope(services.CurrentUser, clientId), null, null, cancellationToken);
        return Results.Ok(ReservationBoardBuilder.Filters(snapshot));
    }

    private static async Task<IResult> ExportBoardAsync(
        [AsParameters] ReservationBoardQuery query,
        ReservationServices services,
        CancellationToken cancellationToken)
    {
        if (ReservationBoardTabs.Normalize(query.Tab) is not { } tab)
        {
            return Results.BadRequest(new { message = $"tab must be one of: {string.Join(", ", ReservationBoardTabs.Values)}" });
        }

        var snapshot = await services.Board.LoadAsync(ClientScope(services.CurrentUser, query.ClientId), null, null, cancellationToken);
        var (rows, _) = services.Board.Rows(snapshot, query, tab, services.UserName);

        return CsvFile.Result(
            $"reservations-{tab}-{DateTime.UtcNow:yyyyMMdd}.csv",
            ["Reservation No", "Asset IDs", "Asset Name", "Assets", "Requestor", "Department", "Request Type", "Purpose", "From", "To",
             "Duration", "Occurrences", "Status", "Current Approver"],
            rows.Select(row => new[]
            {
                row.ReservationNumber, string.Join(" ", row.AssetCodes), row.AssetName, Number(row.AssetCount), row.Requestor, row.Department,
                row.RequestType, row.Purpose, CsvFile.DateTime(row.From), CsvFile.DateTime(row.To), row.Duration, Number(row.Occurrences),
                row.Status, row.CurrentApprover
            }));
    }

    // ================================================================ Overdue Assets

    private static async Task<IResult> GetOverdueAsync(
        [AsParameters] OverdueQuery query,
        int? page,
        int? pageSize,
        ReservationServices services,
        CancellationToken cancellationToken)
    {
        if (OverdueTabs.Normalize(query.Tab) is not { } tab)
        {
            return Results.BadRequest(new { message = $"tab must be one of: {string.Join(", ", OverdueTabs.Values)}" });
        }

        var snapshot = await services.Board.LoadAsync(ClientScope(services.CurrentUser, query.ClientId), null, null, cancellationToken);
        var (rows, counts) = services.Board.Overdue(snapshot, query, tab);
        var (items, current, size, totalPages) = Page(rows, page, pageSize);

        return Results.Ok(new OverduePageResponse(tab, items, current, size, rows.Count, totalPages, counts));
    }

    private static async Task<IResult> GetOverdueFiltersAsync(string? clientId, ReservationServices services, CancellationToken cancellationToken)
    {
        var snapshot = await services.Board.LoadAsync(ClientScope(services.CurrentUser, clientId), null, null, cancellationToken);
        return Results.Ok(ReservationBoardBuilder.OverdueFilters(snapshot));
    }

    private static async Task<IResult> ExportOverdueAsync(
        [AsParameters] OverdueQuery query,
        ReservationServices services,
        CancellationToken cancellationToken)
    {
        if (OverdueTabs.Normalize(query.Tab) is not { } tab)
        {
            return Results.BadRequest(new { message = $"tab must be one of: {string.Join(", ", OverdueTabs.Values)}" });
        }

        var snapshot = await services.Board.LoadAsync(ClientScope(services.CurrentUser, query.ClientId), null, null, cancellationToken);
        var (rows, _) = services.Board.Overdue(snapshot, query, tab);

        return CsvFile.Result(
            $"reserved-assets-{tab}-{DateTime.UtcNow:yyyyMMdd}.csv",
            ["Reservation No", "Check-Out No", "Asset ID", "Asset Name", "Category", "Custodian / User", "Department", "Checked Out",
             "Expected Return", "Status", "Overdue By"],
            rows.Select(row => new[]
            {
                row.ReservationNumber, row.CheckOutNumber, row.AssetCode, row.AssetName, row.Category, row.Custodian, row.Department,
                CsvFile.DateTime(row.CheckedOutAt), CsvFile.DateTime(row.ExpectedReturnAt), row.Status, row.OverdueBy
            }));
    }

    // ================================================================ Availability Calendar

    /// <summary>Calendar View / List View: reservable assets with their blocks in the day, week or month.</summary>
    private static async Task<IResult> GetCalendarAsync(
        [AsParameters] CalendarQuery query,
        int? page,
        int? pageSize,
        ReservationServices services,
        CancellationToken cancellationToken)
    {
        var (from, to, view, offset, days) = services.Board.Period(query.View, query.Date, query.UtcOffsetMinutes);
        var snapshot = await services.Board.LoadAsync(ClientScope(services.CurrentUser, query.ClientId), from, to, cancellationToken);
        var assets = services.Board.CalendarAssets(snapshot, query);
        var (items, current, size, totalPages) = Page(assets, page, pageSize);

        return Results.Ok(new CalendarResponse(
            view, from, to, offset,
            days.Select(day => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).ToList(),
            items.Select(asset => services.Board.CalendarRow(snapshot, asset, from, to, offset)).ToList(),
            current, size, assets.Count, totalPages));
    }

    /// <summary>The cards: every reservable asset matching the filters, by its state in the period shown.</summary>
    private static async Task<IResult> GetCalendarSummaryAsync(
        [AsParameters] CalendarQuery query,
        ReservationServices services,
        CancellationToken cancellationToken)
    {
        var (from, to, _, offset, _) = services.Board.Period(query.View, query.Date, query.UtcOffsetMinutes);
        var snapshot = await services.Board.LoadAsync(ClientScope(services.CurrentUser, query.ClientId), from, to, cancellationToken);
        return Results.Ok(services.Board.CalendarSummary(snapshot, services.Board.CalendarAssets(snapshot, query), from, to, offset));
    }

    private static async Task<IResult> GetCalendarFiltersAsync(string? clientId, ReservationServices services, CancellationToken cancellationToken)
    {
        var snapshot = await services.Board.LoadAsync(ClientScope(services.CurrentUser, clientId), null, null, cancellationToken);
        var assets = snapshot.Assets.Where(asset => services.Settings.IsReservable(asset.Category)).ToList();

        static List<string> Distinct(IEnumerable<string?> values) => values
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => value!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();

        // Each level of a location can be picked: "HQ" as well as "HQ › IT Dept.".
        var locations = assets
            .Select(asset => ReservationBoardBuilder.CurrentLocation(snapshot, asset))
            .Where(location => !string.IsNullOrWhiteSpace(location))
            .SelectMany(location =>
            {
                var parts = location!.Split('›', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                return Enumerable.Range(1, parts.Length).Select(count => string.Join(" › ", parts.Take(count)));
            });

        return Results.Ok(new
        {
            categories = Distinct(assets.Select(asset => asset.Category)),
            assetTypes = Distinct(assets.Select(asset => asset.AssetType)),
            locations = Distinct(locations),
            custodians = Distinct(assets.Select(asset => asset.Owner)
                .Concat(assets.Select(asset => snapshot.Custody.GetValueOrDefault(asset.Id)?.Custodian.CustodianName))),
            views = CalendarViews.Values
        });
    }

    /// <summary>The Export button of the calendar: one line per block (or per free asset) in the period.</summary>
    private static async Task<IResult> ExportCalendarAsync(
        [AsParameters] CalendarQuery query,
        ReservationServices services,
        CancellationToken cancellationToken)
    {
        var (from, to, view, offset, _) = services.Board.Period(query.View, query.Date, query.UtcOffsetMinutes);
        var snapshot = await services.Board.LoadAsync(ClientScope(services.CurrentUser, query.ClientId), from, to, cancellationToken);
        var rows = services.Board.CalendarAssets(snapshot, query)
            .Select(asset => services.Board.CalendarRow(snapshot, asset, from, to, offset))
            .ToList();

        string Local(DateTime value) => ReservationPlanner.ToLocal(value, offset).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

        return CsvFile.Result(
            $"reservation-calendar-{view}-{ReservationPlanner.ToLocal(from, offset):yyyyMMdd}.csv",
            ["Asset ID", "Asset Name", "Category", "Location", "Status Now", "Block", "From", "To", "Reservation / Reference", "Holder"],
            rows.SelectMany(row => row.Blocks.Count == 0
                ? [new[] { row.AssetCode, row.AssetName, row.Category, row.Location, row.Status, "Available", null, null, null, null }]
                : row.Blocks.Select(block => new[]
                {
                    row.AssetCode, row.AssetName, row.Category, row.Location, row.Status, block.Type, Local(block.Start), Local(block.End),
                    block.ReservationNumber ?? block.Reference, block.Holder
                })));
    }

    /// <summary>Asset Details panel of the calendar.</summary>
    private static async Task<IResult> GetCalendarAssetAsync(
        string assetId,
        int? utcOffsetMinutes,
        ReservationServices services,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var snapshot = await services.Board.LoadAsync(ClientScope(services.CurrentUser, null), now.AddDays(-1), now.AddDays(30), cancellationToken);
        var asset = snapshot.Find(assetId);
        if (asset is null)
        {
            return Results.NotFound(new { message = "Asset not found." });
        }

        var ownership = await services.Ownership.GetActiveForAssetAsync(asset.Id, cancellationToken)
                        ?? (asset.RegistrationId is { } registrationId ? await services.Ownership.GetActiveForAssetAsync(registrationId, cancellationToken) : null);

        return Results.Ok(services.Board.CalendarDetails(
            snapshot, asset, utcOffsetMinutes ?? services.Settings.DefaultUtcOffsetMinutes, ownership?.AssignedTo.Name));
    }

    // ================================================================ Helpers

    private static (List<T> Items, int Page, int Size, int TotalPages) Page<T>(IReadOnlyList<T> rows, int? page, int? pageSize)
    {
        var size = Math.Clamp(pageSize ?? DefaultPageSize, 1, MaxPageSize);
        var totalPages = Math.Max(1, (int)Math.Ceiling(rows.Count / (double)size));
        var current = Math.Clamp(page ?? 1, 1, totalPages);
        return (rows.Skip((current - 1) * size).Take(size).ToList(), current, size, totalPages);
    }

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
}
