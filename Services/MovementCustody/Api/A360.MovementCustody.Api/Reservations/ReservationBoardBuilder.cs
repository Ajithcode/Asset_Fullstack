using A360.MovementCustody.Integration.Maintenance;
using System.Globalization;
using A360.MovementCustody.Api.Contracts;
using A360.MovementCustody.Domain.Entities;
using A360.MovementCustody.Repository.Repositories;

namespace A360.MovementCustody.Api.Reservations;

/// <summary>What the Reservation Management screens are built from, read once per request.</summary>
public sealed class ReservationSnapshot
{
    public required DateTime Now { get; init; }
    public required IReadOnlyList<AssetReservation> Reservations { get; init; }
    public required IReadOnlyList<RegisteredAsset> Assets { get; init; }

    /// <summary>_id, registration id and tag of every asset → the asset (case ignored).</summary>
    public required IReadOnlyDictionary<string, RegisteredAsset> AssetsByReference { get; init; }

    /// <summary>Check-outs (open, and closed ones that overlap the period read), by asset _id.</summary>
    public required ILookup<string, AssetCheckOut> CheckOuts { get; init; }

    /// <summary>Maintenance in the period read, by asset _id.</summary>
    public required ILookup<string, MaintenanceWindow> Maintenance { get; init; }

    public required IReadOnlyDictionary<string, AssetCurrentLocation> Locations { get; init; }

    /// <summary>Open custody records by asset _id.</summary>
    public required IReadOnlyDictionary<string, CustodyRecord> Custody { get; init; }

    public RegisteredAsset? Find(string reference) =>
        AssetsByReference.GetValueOrDefault(reference.Trim());
}

/// <summary>Builds the cards, tables, calendar and panels of Reservation Management.</summary>
public sealed class ReservationBoardBuilder(
    IAssetReservationRepository reservationRepository,
    IAssetCheckOutRepository checkOutRepository,
    ICustodyRecordRepository custodyRepository,
    IRegisteredAssetReader assetReader,
    IAssetCurrentLocationRepository locationRepository,
    IMaintenanceWindowReader maintenanceReader,
    ReservationSettings settings)
{
    /// <param name="fromUtc">Start of the period whose maintenance and closed check-outs are needed (calendar).</param>
    public async Task<ReservationSnapshot> LoadAsync(
        string? clientId, DateTime? fromUtc, DateTime? toUtc, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var assets = await assetReader.GetAllAsync(clientId, cancellationToken);
        var byReference = new Dictionary<string, RegisteredAsset>(StringComparer.OrdinalIgnoreCase);
        foreach (var asset in assets)
        {
            foreach (var reference in ReservationAvailability.References(asset))
            {
                byReference.TryAdd(reference, asset);
            }
        }

        string AssetIdOf(string reference) => byReference.GetValueOrDefault(reference)?.Id ?? reference;

        var reservations = (await reservationRepository.GetAllAsync(clientId, cancellationToken)).ToList();
        var from = fromUtc ?? now;
        var to = toUtc ?? now;
        var checkOuts = (await checkOutRepository.GetAllAsync(clientId, cancellationToken))
            .Where(item => item.Status == CheckOutStatus.CheckedOut || (item.CheckedInAt > from && item.CheckedOutAt < to))
            .ToLookup(item => AssetIdOf(item.AssetId));

        var maintenance = fromUtc is null
            ? Array.Empty<MaintenanceWindow>().ToLookup(item => item.AssetReference)
            : (await maintenanceReader.GetAsync(null, from, ReservationPlanner.Max(to, now.AddMinutes(1)), cancellationToken))
                .ToLookup(item => AssetIdOf(item.AssetReference));

        var custody = (await custodyRepository.SearchAsync(
                new CustodyRecordFilter(null, CustodyStatus.CheckedOut, null, null, false, clientId), cancellationToken))
            .GroupBy(item => AssetIdOf(item.AssetId))
            .ToDictionary(group => group.Key, group => group.OrderByDescending(item => item.CheckedOutAt).First());

        var locations = (await locationRepository.GetManyAsync(assets.Select(asset => asset.Id), cancellationToken))
            .ToDictionary(item => item.AssetId);

        return new ReservationSnapshot
        {
            Now = now,
            Reservations = reservations,
            Assets = assets,
            AssetsByReference = byReference,
            CheckOuts = checkOuts,
            Maintenance = maintenance,
            Locations = locations,
            Custody = custody
        };
    }

    // ================================================================ Approval / Booking

    public (List<ReservationBoardRow> Rows, Dictionary<string, int> Counts) Rows(
        ReservationSnapshot snapshot, ReservationBoardQuery query, string tab, string? userName)
    {
        var matching = Visible(snapshot, userName).Where(reservation => Matches(reservation, query, snapshot.Now)).ToList();
        var counts = ReservationBoardTabs.Values.ToDictionary(value => value, value => matching.Count(item => InTab(item, value, userName)));

        var rows = matching
            .Where(reservation => InTab(reservation, tab, userName))
            .OrderByDescending(reservation => reservation.SubmittedAt ?? reservation.CreatedAt)
            .Select(reservation => Row(reservation, snapshot.Now, userName))
            .ToList();

        return (rows, counts);
    }

    public static ReservationSummaryResponse Summary(IReadOnlyCollection<AssetReservation> reservations, DateTime now)
    {
        var submitted = reservations.Where(item => item.Status != ReservationStatus.Draft).ToList();
        var approved = submitted.Count(item => item.ApprovedAt is not null);
        var booked = submitted.Where(item => item.BookedAt is not null).ToList();
        var onTime = booked.Count(item => item.StartAt is null || item.BookedAt <= item.StartAt);

        return new ReservationSummaryResponse(
            submitted.Count,
            approved,
            submitted.Count(item => item.Status == ReservationStatus.PendingApproval),
            booked.Count,
            submitted.Count(item => item.Status == ReservationStatus.Rejected),
            submitted.Count(item => item.Status == ReservationStatus.Cancelled),
            submitted.Count(item => item.Status == ReservationStatus.InUse),
            submitted.Count(item => ReservationPlanner.DisplayStatus(item, now) == ReservationStatus.Overdue),
            ReservationPlanner.Percent(onTime, booked.Count));
    }

    /// <summary>The reservations of the cards: visible to the user and matching the filters (tab ignored).</summary>
    public List<AssetReservation> Matching(ReservationSnapshot snapshot, ReservationBoardQuery query, string? userName) =>
        Visible(snapshot, userName).Where(reservation => Matches(reservation, query, snapshot.Now)).ToList();

    public static ReservationFiltersResponse Filters(ReservationSnapshot snapshot)
    {
        var submitted = snapshot.Reservations.Where(item => item.Status != ReservationStatus.Draft).ToList();
        return new ReservationFiltersResponse(
            Distinct(snapshot.Assets.Select(asset => asset.Category)),
            Distinct(snapshot.Assets.Select(asset => asset.AssetType)),
            Distinct(submitted.Select(item => item.Requestor?.CustodianName)),
            Distinct(submitted.Select(item => item.Department ?? item.Requestor?.DepartmentName)),
            ReservationRequestTypes.All.Union(Distinct(submitted.Select(item => item.RequestType))).ToList(),
            ReservationStatus.All);
    }

    public static ReservationBoardRow Row(AssetReservation reservation, DateTime now, string? userName)
    {
        var first = reservation.Items.FirstOrDefault();
        var period = reservation.Periods.FirstOrDefault();
        return new ReservationBoardRow(
            reservation.Id,
            string.IsNullOrEmpty(reservation.ReservationNumber) ? null : reservation.ReservationNumber,
            first?.AssetId,
            first?.AssetCode,
            first?.AssetName,
            reservation.Items.Count,
            reservation.Items.Select(item => item.AssetCode ?? item.AssetId).ToList(),
            reservation.Requestor?.CustodianName,
            reservation.Department ?? reservation.Requestor?.DepartmentName,
            reservation.Purpose,
            reservation.RequestType,
            period?.Start,
            period?.End,
            period is null ? null : ReservationPlanner.DurationLabel(period.End - period.Start),
            reservation.Periods.Count,
            ReservationPlanner.DisplayStatus(reservation, now),
            ReservationWorkflow.CurrentApproverLabel(reservation),
            ReservationWorkflow.CanAct(reservation, userName));
    }

    /// <summary>Drafts are seen only by their creator.</summary>
    private static IEnumerable<AssetReservation> Visible(ReservationSnapshot snapshot, string? userName) =>
        snapshot.Reservations.Where(item => item.Status != ReservationStatus.Draft
            || (userName is not null && string.Equals(item.CreatedBy, userName, StringComparison.OrdinalIgnoreCase)));

    private static bool InTab(AssetReservation reservation, string tab, string? userName) => tab switch
    {
        ReservationBoardTabs.Requests => reservation.Status == ReservationStatus.PendingApproval,
        ReservationBoardTabs.Approved => reservation.Status is ReservationStatus.Approved or ReservationStatus.Booked
            or ReservationStatus.InUse or ReservationStatus.Completed,
        ReservationBoardTabs.Rejected => reservation.Status == ReservationStatus.Rejected,
        ReservationBoardTabs.Drafts => reservation.Status == ReservationStatus.Draft,
        _ => reservation.Status != ReservationStatus.Draft
    };

    private static bool Matches(AssetReservation reservation, ReservationBoardQuery query, DateTime now)
    {
        if (Given(query.Category) is { } category
            && !reservation.Items.Any(item => string.Equals(item.Category, category, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        if (Given(query.AssetType) is { } type
            && !reservation.Items.Any(item => string.Equals(item.AssetType, type, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        if (Given(query.Requestor) is { } requestor
            && !new[] { reservation.Requestor?.CustodianName, reservation.Department, reservation.Requestor?.DepartmentName }
                .Any(value => string.Equals(value, requestor, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        if (Given(query.RequestType) is { } requestType && !string.Equals(reservation.RequestType, requestType, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (Given(query.Status) is { } status
            && !string.Equals(ReservationPlanner.DisplayStatus(reservation, now), status, StringComparison.OrdinalIgnoreCase)
            && !(string.Equals(status, ReservationStatus.InUse, StringComparison.OrdinalIgnoreCase) && reservation.Status == ReservationStatus.InUse))
        {
            return false;
        }

        if ((query.From is not null || query.To is not null)
            && (reservation.StartAt is null
                || (query.To is { } to && reservation.StartAt >= to)
                || (query.From is { } from && reservation.EndAt <= from)))
        {
            return false;
        }

        var term = query.Search?.Trim();
        return string.IsNullOrEmpty(term)
               || new[]
                   {
                       reservation.ReservationNumber, reservation.Purpose, reservation.Requestor?.CustodianName,
                       reservation.ReserveFor?.CustodianName, reservation.Department, reservation.ProjectReference,
                       reservation.CostCenter, reservation.RequestType
                   }
                   .Concat(reservation.Items.SelectMany(item => new[] { item.AssetCode, item.AssetTag, item.AssetName }))
                   .Any(value => value?.Contains(term, StringComparison.OrdinalIgnoreCase) == true);
    }

    // ================================================================ Overdue Assets

    public (List<OverdueRow> Rows, Dictionary<string, int> Counts) Overdue(ReservationSnapshot snapshot, OverdueQuery query, string tab)
    {
        var offset = query.UtcOffsetMinutes ?? settings.DefaultUtcOffsetMinutes;
        var today = ReservationPlanner.ToLocal(snapshot.Now, offset).Date;
        var reservations = snapshot.Reservations.ToDictionary(item => item.Id);

        var all = snapshot.CheckOuts
            .SelectMany(group => group)
            .Where(item => item.Status == CheckOutStatus.CheckedOut && item.ReservationId is not null)
            .DistinctBy(item => item.Id)
            .Select(item => OverdueRow(item, reservations.GetValueOrDefault(item.ReservationId!), snapshot, today, offset))
            .Where(row => MatchesOverdue(row, query))
            .ToList();

        var counts = OverdueTabs.Values.ToDictionary(value => value, value => all.Count(row => InOverdueTab(row, value)));
        var rows = all
            .Where(row => InOverdueTab(row, tab))
            .OrderByDescending(row => row.OverdueHours)
            .ThenBy(row => row.ExpectedReturnAt)
            .ToList();

        return (rows, counts);
    }

    public static OverdueFiltersResponse OverdueFilters(ReservationSnapshot snapshot)
    {
        var open = snapshot.CheckOuts.SelectMany(group => group)
            .Where(item => item.Status == CheckOutStatus.CheckedOut && item.ReservationId is not null)
            .ToList();
        return new OverdueFiltersResponse(
            Distinct(snapshot.Assets.Select(asset => asset.Category)),
            Distinct(snapshot.Assets.Select(asset => asset.AssetType)),
            Distinct(open.Select(item => item.CheckedOutTo.DepartmentName)),
            Distinct(open.Select(item => item.CheckedOutTo.CustodianName)),
            OverdueTabs.Durations);
    }

    private static OverdueRow OverdueRow(
        AssetCheckOut checkOut, AssetReservation? reservation, ReservationSnapshot snapshot, DateTime today, int offset)
    {
        var asset = snapshot.Find(checkOut.AssetId);
        var late = snapshot.Now - checkOut.ExpectedReturnAt;
        var overdue = late > TimeSpan.Zero;
        var status = overdue ? "Overdue"
            : ReservationPlanner.ToLocal(checkOut.ExpectedReturnAt, offset).Date == today ? "Due Today"
            : ReservationStatus.InUse;

        return new OverdueRow(
            checkOut.ReservationId!,
            reservation?.ReservationNumber ?? checkOut.ReservationNumber,
            checkOut.Id,
            checkOut.TransactionNumber,
            asset?.Id ?? checkOut.AssetId,
            checkOut.AssetCode ?? asset?.Code,
            checkOut.AssetName ?? asset?.AssetName,
            asset?.Category,
            asset?.AssetType,
            checkOut.CheckedOutTo.CustodianName,
            checkOut.CheckedOutTo.CustodianCode,
            checkOut.CheckedOutTo.DepartmentName,
            checkOut.CheckedOutAt,
            checkOut.ExpectedReturnAt,
            status,
            overdue ? Math.Round(late.TotalHours, 1) : 0,
            overdue ? ReservationPlanner.OverdueLabel(late) : null,
            [
                new CustodyActionInfo("view", "View", true, null, "GET", $"/api/reservations/{checkOut.ReservationId}/details"),
                new CustodyActionInfo("check-in", "Check-In", true, null, "POST", $"/api/reservations/{checkOut.ReservationId}/check-in"),
                new CustodyActionInfo("extend", "Extend", true, null, "POST", $"/api/check-outs/{checkOut.Id}/extend")
            ]);
    }

    private static bool InOverdueTab(OverdueRow row, string tab) => tab switch
    {
        OverdueTabs.Overdue => row.Status == "Overdue",
        OverdueTabs.DueToday => row.Status == "Due Today",
        _ => true
    };

    private static bool MatchesOverdue(OverdueRow row, OverdueQuery query)
    {
        bool Is(string? value, string? wanted) =>
            Given(wanted) is not { } given || string.Equals(value, given, StringComparison.OrdinalIgnoreCase);

        if (!Is(row.Category, query.Category) || !Is(row.AssetType, query.AssetType)
            || !Is(row.Department, query.Department) || !Is(row.Custodian, query.Custodian))
        {
            return false;
        }

        if (Given(query.OverdueDuration) is { } duration)
        {
            var days = row.OverdueHours / 24;
            var inBucket = duration.Replace(" ", "").ToLowerInvariant() switch
            {
                "<1day" => row.OverdueHours > 0 && days < 1,
                "1-3days" => days >= 1 && days < 3,
                "3-7days" => days >= 3 && days < 7,
                ">7days" => days >= 7,
                _ => true
            };
            if (!inBucket)
            {
                return false;
            }
        }

        if ((query.From is { } from && row.ExpectedReturnAt < from) || (query.To is { } to && row.ExpectedReturnAt > to))
        {
            return false;
        }

        var term = query.Search?.Trim();
        return string.IsNullOrEmpty(term)
               || new[] { row.ReservationNumber, row.CheckOutNumber, row.AssetCode, row.AssetName, row.Custodian, row.Department }
                   .Any(value => value?.Contains(term, StringComparison.OrdinalIgnoreCase) == true);
    }

    // ================================================================ Availability Calendar

    /// <summary>The UTC period of a calendar view: the local day, the week from Monday, or the month.</summary>
    public (DateTime From, DateTime To, string View, int Offset, List<DateTime> Days) Period(string? view, DateOnly? date, int? utcOffsetMinutes)
    {
        var offset = utcOffsetMinutes ?? settings.DefaultUtcOffsetMinutes;
        var mode = CalendarViews.Values.FirstOrDefault(value => string.Equals(value, view?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? "week";
        var day = date?.ToDateTime(TimeOnly.MinValue) ?? ReservationPlanner.ToLocal(DateTime.UtcNow, offset).Date;

        var (start, end) = mode switch
        {
            "day" => (day, day.AddDays(1)),
            "month" => (new DateTime(day.Year, day.Month, 1), new DateTime(day.Year, day.Month, 1).AddMonths(1)),
            _ => (day.AddDays(-(((int)day.DayOfWeek + 6) % 7)), day.AddDays(-(((int)day.DayOfWeek + 6) % 7)).AddDays(7))
        };

        var days = new List<DateTime>();
        for (var current = start; current < end; current = current.AddDays(1))
        {
            days.Add(current);
        }

        return (ReservationPlanner.ToUtc(start, offset), ReservationPlanner.ToUtc(end, offset), mode, offset, days);
    }

    /// <summary>Reservable assets matching the filters, by code.</summary>
    public List<RegisteredAsset> CalendarAssets(ReservationSnapshot snapshot, CalendarQuery query)
    {
        var term = query.Search?.Trim();
        return snapshot.Assets
            .Where(asset => settings.IsReservable(asset.Category))
            .Where(asset => Given(query.Category) is not { } category || string.Equals(asset.Category, category, StringComparison.OrdinalIgnoreCase))
            .Where(asset => Given(query.AssetType) is not { } type || string.Equals(asset.AssetType, type, StringComparison.OrdinalIgnoreCase))
            .Where(asset => Given(query.Location) is not { } location
                || new[] { CurrentLocation(snapshot, asset), asset.Location }
                    .Any(value => value?.StartsWith(location, StringComparison.OrdinalIgnoreCase) == true))
            .Where(asset => Given(query.Custodian) is not { } person
                || new[] { asset.Owner, snapshot.Custody.GetValueOrDefault(asset.Id)?.Custodian.CustodianName }
                    .Any(value => string.Equals(value, person, StringComparison.OrdinalIgnoreCase)))
            .Where(asset => string.IsNullOrEmpty(term)
                || new[] { asset.Code, asset.AssetTag, asset.AssetName, asset.Model }
                    .Any(value => value?.Contains(term, StringComparison.OrdinalIgnoreCase) == true))
            .OrderBy(asset => asset.Code, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public CalendarAssetRow CalendarRow(ReservationSnapshot snapshot, RegisteredAsset asset, DateTime from, DateTime to, int offset) =>
        new(asset.Id, asset.Code, asset.AssetName, asset.Category, asset.AssetType, CurrentLocation(snapshot, asset), asset.ImageUrl,
            StatusOf(snapshot, asset, from, to), Blocks(snapshot, asset, from, to, offset));

    public CalendarSummaryResponse CalendarSummary(
        ReservationSnapshot snapshot, IReadOnlyList<RegisteredAsset> assets, DateTime from, DateTime to, int offset)
    {
        var statuses = assets.Select(asset => StatusOf(snapshot, asset, from, to)).ToList();
        return new CalendarSummaryResponse(
            from,
            to,
            assets.Count,
            statuses.Count(status => status == "Reserved"),
            statuses.Count(status => status == "Available"),
            statuses.Count(status => status == "In Use"),
            statuses.Count(status => status == "Overdue"),
            statuses.Count(status => status == "Maintenance"),
            Utilization(snapshot, assets, from, to, offset));
    }

    public ReservationUtilizationResponse UtilizationPanel(
        ReservationSnapshot snapshot, IReadOnlyList<RegisteredAsset> assets, IReadOnlyList<string> categories, DateTime from, DateTime to, int offset)
    {
        var statuses = assets.Select(asset => StatusOf(snapshot, asset, from, to)).ToList();
        return new ReservationUtilizationResponse(
            from,
            to,
            categories,
            assets.Count,
            statuses.Count(status => status == "Reserved"),
            statuses.Count(status => status is "In Use" or "Overdue"),
            statuses.Count(status => status == "Maintenance"),
            statuses.Count(status => status == "Available"),
            Utilization(snapshot, assets, from, to, offset));
    }

    /// <summary>
    /// The asset's state: Overdue or In Use when checked out now; Maintenance when under maintenance now; Reserved when
    /// an approved or booked reservation falls in the period; else Available.
    /// </summary>
    public static string StatusOf(ReservationSnapshot snapshot, RegisteredAsset asset, DateTime from, DateTime to)
    {
        var now = snapshot.Now;
        var open = snapshot.CheckOuts[asset.Id].FirstOrDefault(item => item.Status == CheckOutStatus.CheckedOut);
        if (open is not null)
        {
            return open.ExpectedReturnAt < now ? "Overdue" : "In Use";
        }

        if (snapshot.Maintenance[asset.Id].Any(window => window.Start <= now && now < window.End))
        {
            return "Maintenance";
        }

        return HoldingPeriods(snapshot, asset.Id).Any(item => item.Period.Start < to && item.Period.End > from && item.Period.End > now)
            ? "Reserved"
            : "Available";
    }

    /// <summary>Reserved, Pending, In Use, Overdue and Maintenance blocks of the asset in the period.</summary>
    public static List<CalendarBlock> Blocks(ReservationSnapshot snapshot, RegisteredAsset asset, DateTime from, DateTime to, int offset)
    {
        var now = snapshot.Now;
        var blocks = new List<CalendarBlock>();

        foreach (var reservation in snapshot.Reservations.Where(item =>
                     item.Status is ReservationStatus.PendingApproval or ReservationStatus.Approved or ReservationStatus.Booked
                         or ReservationStatus.InUse
                     && item.Items.Any(reserved => reserved.AssetId == asset.Id)))
        {
            foreach (var period in reservation.Periods.Where(period => period.Start < to && period.End > from))
            {
                // A period the asset was checked out for shows as the check-out instead.
                if (reservation.Usages.Any(usage => usage.AssetId == asset.Id && usage.PeriodStart == period.Start && usage.CheckOutId is not null))
                {
                    continue;
                }

                var type = reservation.Status == ReservationStatus.PendingApproval ? "Pending" : "Reserved";
                blocks.Add(new CalendarBlock(type, period.Start, period.End, ReservationPlanner.TimeRange(period.Start, period.End, offset),
                    reservation.Id, reservation.ReservationNumber, null, reservation.ReservationNumber,
                    reservation.ReserveFor?.CustodianName ?? reservation.Requestor?.CustodianName));
            }
        }

        foreach (var checkOut in snapshot.CheckOuts[asset.Id])
        {
            var open = checkOut.Status == CheckOutStatus.CheckedOut;
            var end = checkOut.CheckedInAt ?? (open && checkOut.ExpectedReturnAt < now ? now : checkOut.ExpectedReturnAt);
            if (checkOut.CheckedOutAt >= to || end <= from)
            {
                continue;
            }

            var type = open && checkOut.ExpectedReturnAt < now ? "Overdue" : "In Use";
            blocks.Add(new CalendarBlock(type, checkOut.CheckedOutAt, end, ReservationPlanner.TimeRange(checkOut.CheckedOutAt, end, offset),
                checkOut.ReservationId, checkOut.ReservationNumber, checkOut.Id, checkOut.TransactionNumber, checkOut.CheckedOutTo.CustodianName));
        }

        foreach (var window in snapshot.Maintenance[asset.Id].Where(window => window.Start < to && window.End > from))
        {
            blocks.Add(new CalendarBlock("Maintenance", window.Start, window.End, ReservationPlanner.TimeRange(window.Start, window.End, offset),
                null, null, null, window.Reference ?? window.Source, window.Title));
        }

        return blocks.OrderBy(block => block.Start).ToList();
    }

    /// <summary>Reserved and in-use working hours out of the working hours of all the assets in the period.</summary>
    public decimal Utilization(ReservationSnapshot snapshot, IReadOnlyList<RegisteredAsset> assets, DateTime from, DateTime to, int offset)
    {
        var perAsset = ReservationPlanner.WorkingHours(from, to, offset, settings);
        var busy = assets.Sum(asset => ReservationPlanner.BusyWorkingHours(
            Blocks(snapshot, asset, from, to, offset)
                .Where(block => block.Type is "Reserved" or "In Use" or "Overdue")
                .Select(block => (block.Start, block.End)),
            from, to, offset, settings));

        return ReservationPlanner.Percent(busy, perAsset * assets.Count);
    }

    private static IEnumerable<(AssetReservation Reservation, ReservationPeriod Period)> HoldingPeriods(ReservationSnapshot snapshot, string assetId) =>
        snapshot.Reservations
            .Where(item => ReservationStatus.Holding.Contains(item.Status) && item.Items.Any(reserved => reserved.AssetId == assetId))
            .SelectMany(item => item.Periods.Select(period => (item, period)));

    public CalendarAssetDetailsResponse CalendarDetails(ReservationSnapshot snapshot, RegisteredAsset asset, int offset, string? owner)
    {
        var now = snapshot.Now;
        var maxHours = settings.MaxDurationFor(asset.Category);
        var upcoming = Blocks(snapshot, asset, now.AddDays(-1), now.AddDays(30), offset).Where(block => block.End > now).ToList();
        var reservable = settings.IsReservable(asset.Category);

        return new CalendarAssetDetailsResponse(
            asset.Id,
            asset.Code,
            asset.AssetName,
            asset.Category,
            asset.AssetType,
            asset.Model,
            asset.ImageUrl,
            StatusOf(snapshot, asset, now, now.AddMinutes(1)),
            CurrentLocation(snapshot, asset),
            owner ?? asset.Owner,
            snapshot.Custody.GetValueOrDefault(asset.Id)?.Custodian.CustodianName,
            $"{PolicyLabel(maxHours)} (Max)",
            maxHours,
            upcoming,
            [
                new CustodyActionInfo("reserve", "New Reservation", reservable, reservable ? null : "This category cannot be reserved", "POST", "/api/reservations"),
                new CustodyActionInfo("availability", "Availability", true, null, "GET", $"/api/reservations/assets/{asset.Id}/availability"),
                new CustodyActionInfo("location", "Current Location", true, null, "GET", $"/api/current-locations/{asset.Id}")
            ]);
    }

    /// <summary>"3 Days", "12 Hours".</summary>
    public static string PolicyLabel(int hours) =>
        hours % 24 == 0 ? (hours == 24 ? "1 Day" : $"{hours / 24} Days") : hours == 1 ? "1 Hour" : $"{hours} Hours";

    // ================================================================ Availability & Booking (one asset)

    public AssetAvailabilityCalendarResponse AssetCalendar(
        ReservationSnapshot snapshot, RegisteredAsset asset, DateOnly month, DateOnly date, int offset)
    {
        var firstDay = new DateTime(month.Year, month.Month, 1);
        var from = ReservationPlanner.ToUtc(firstDay, offset);
        var to = ReservationPlanner.ToUtc(firstDay.AddMonths(1), offset);
        var dayFrom = ReservationPlanner.ToUtc(date.ToDateTime(TimeOnly.MinValue), offset);
        var dayTo = dayFrom.AddDays(1);

        var blocks = Blocks(snapshot, asset, ReservationPlanner.Min(from, dayFrom), ReservationPlanner.Max(to, dayTo), offset);
        var states = BlockStates(snapshot, asset);

        var days = new List<AvailabilityDay>();
        for (var day = firstDay; day < firstDay.AddMonths(1); day = day.AddDays(1))
        {
            var start = ReservationPlanner.ToUtc(day, offset);
            var end = start.AddDays(1);
            var window = ReservationPlanner.WorkingWindow(day, offset, settings) ?? (start, end);
            var busy = blocks.Where(block => block.Start < end && block.End > start).ToList();
            var busyHours = ReservationPlanner.Union(busy.Select(block => (ReservationPlanner.Max(block.Start, window.Start), ReservationPlanner.Min(block.End, window.End)))
                    .Where(item => item.Item2 > item.Item1))
                .Sum(item => (item.End - item.Start).TotalHours);
            var dominant = busy
                .OrderByDescending(block => ReservationPlanner.Overlap(block.Start, block.End, start, end))
                .FirstOrDefault();

            days.Add(new AvailabilityDay(
                day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                dominant is null ? "available" : dominant.Type.ToLowerInvariant().Replace(' ', '-'),
                Math.Round(busyHours, 1),
                settings.IsWorkingDay(day.DayOfWeek)));
        }

        return new AssetAvailabilityCalendarResponse(
            asset.Id, asset.Code, asset.AssetName,
            firstDay.ToString("yyyy-MM", CultureInfo.InvariantCulture),
            date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            offset, days, Slots(blocks, states, date, offset));
    }

    /// <summary>The day's taken times, and its free working hours cut into SlotMinutes slots.</summary>
    private List<AvailabilitySlot> Slots(IReadOnlyList<CalendarBlock> blocks, IReadOnlyDictionary<string, string> states, DateOnly date, int offset)
    {
        var localDay = date.ToDateTime(TimeOnly.MinValue);
        var dayStart = ReservationPlanner.ToUtc(localDay, offset);
        var dayEnd = dayStart.AddDays(1);
        var slots = new List<AvailabilitySlot>();

        var taken = blocks.Where(block => block.Start < dayEnd && block.End > dayStart).ToList();
        foreach (var block in taken)
        {
            var start = ReservationPlanner.Max(block.Start, dayStart);
            var end = ReservationPlanner.Min(block.End, dayEnd);
            // Reserved by a confirmed booking (Booked, or In Use for its other assets): shown as Booked.
            var state = block.Type == "Reserved" && block.ReservationId is not null
                        && states.GetValueOrDefault(block.ReservationId) is ReservationStatus.Booked or ReservationStatus.InUse
                ? "Booked"
                : block.Type;
            slots.Add(new AvailabilitySlot(start, end, ReservationPlanner.SlotLabel(start, end, offset), state,
                block.ReservationId, block.ReservationNumber, block.Holder));
        }

        if (ReservationPlanner.WorkingWindow(localDay, offset, settings) is { } window)
        {
            var busy = ReservationPlanner.Union(taken.Select(block => (block.Start, block.End)));
            var step = TimeSpan.FromMinutes(Math.Clamp(settings.SlotMinutes, 15, 24 * 60));
            for (var start = window.Start; start < window.End; start += step)
            {
                var end = ReservationPlanner.Min(start + step, window.End);
                // Free part of the slot only: a slot cut by a booking starts or ends at the booking.
                var free = new List<(DateTime Start, DateTime End)> { (start, end) };
                foreach (var (busyStart, busyEnd) in busy)
                {
                    free = free.SelectMany(part => Subtract(part, busyStart, busyEnd)).ToList();
                }

                slots.AddRange(free.Where(part => part.End - part.Start >= TimeSpan.FromMinutes(15)).Select(part =>
                    new AvailabilitySlot(part.Start, part.End, ReservationPlanner.SlotLabel(part.Start, part.End, offset), "Available", null, null, null)));
            }
        }

        return slots.OrderBy(slot => slot.Start).ToList();
    }

    private static IEnumerable<(DateTime Start, DateTime End)> Subtract((DateTime Start, DateTime End) part, DateTime busyStart, DateTime busyEnd)
    {
        if (busyEnd <= part.Start || busyStart >= part.End)
        {
            yield return part;
            yield break;
        }

        if (busyStart > part.Start)
        {
            yield return (part.Start, busyStart);
        }

        if (busyEnd < part.End)
        {
            yield return (busyEnd, part.End);
        }
    }

    private static Dictionary<string, string> BlockStates(ReservationSnapshot snapshot, RegisteredAsset asset) =>
        snapshot.Reservations
            .Where(item => item.Items.Any(reserved => reserved.AssetId == asset.Id))
            .ToDictionary(item => item.Id, item => item.Status ?? string.Empty);

    // ================================================================ Shared

    /// <summary>Where the asset is: the newer of its tracked and verified location, else its registered location.</summary>
    public static string? CurrentLocation(ReservationSnapshot snapshot, RegisteredAsset asset)
    {
        if (snapshot.Locations.GetValueOrDefault(asset.Id) is not { } location)
        {
            return asset.Location;
        }

        return location.VerifiedAt is { } verified && (location.LastSeenAt is null || verified >= location.LastSeenAt)
            ? location.VerifiedLocation ?? asset.Location
            : location.LocationPath ?? location.VerifiedLocation ?? asset.Location;
    }

    private static string? Given(string? value) =>
        string.IsNullOrWhiteSpace(value) || value.Trim().StartsWith("All", StringComparison.OrdinalIgnoreCase) ? null : value.Trim();

    private static List<string> Distinct(IEnumerable<string?> values) =>
        values.Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => value!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();
}
