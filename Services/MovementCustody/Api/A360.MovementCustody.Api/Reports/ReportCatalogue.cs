using System.Globalization;
using A360.MovementCustody.Domain.Entities;
using A360.MovementCustody.Integration.Assets;
using A360.MovementCustody.Integration.Maintenance;
using A360.MovementCustody.Integration.Verification;
using A360.MovementCustody.Repository.Repositories;

namespace A360.MovementCustody.Api.Reports;

/// <summary>One report of the catalogue, with its default schedule.</summary>
public sealed record ReportDefinition(
    string Code,
    string Name,
    string Category,
    string Description,
    IReadOnlyList<string> DataSources,
    string Frequency,
    string Time,
    string? DayOfWeek,
    int? DayOfMonth,
    IReadOnlyList<string> Formats,
    bool Snapshot,
    IReadOnlyList<ReportColumn> Columns);

public sealed record ReportColumn(string Key, string Label);

/// <summary>Filters of Run / Preview: From, To, Site, Asset Category, Custodian.</summary>
public sealed record ReportFilter(DateTime From, DateTime To, string? SiteId, string? Category, string? Custodian, string? ClientId);

public sealed record ReportTable(
    ReportDefinition Report,
    ReportFilter Filter,
    IReadOnlyList<IReadOnlyDictionary<string, string?>> Rows,
    IReadOnlyDictionary<string, string> Summary,
    string? SiteName);

public static class ReportCategories
{
    public const string Location = "Location & Tracking";
    public const string Movement = "Movement & Security";
    public const string Custody = "Assignment & Custody";
    public const string Usage = "Usage & Availability";

    public static readonly IReadOnlyList<string> All = [Location, Movement, Custody, Usage];
}

public static class ReportCatalogue
{
    private static readonly string[] AllFormats = [ReportFormat.Pdf, ReportFormat.Excel, ReportFormat.Csv];
    private static readonly string[] PdfExcel = [ReportFormat.Pdf, ReportFormat.Excel];

    private static ReportColumn[] Cols(params string[] labels) =>
        labels.Select(label => new ReportColumn(label.ToLowerInvariant().Replace(" / ", "_").Replace(' ', '_').Replace("%", "pct").Replace("→", "to"), label)).ToArray();

    public static readonly IReadOnlyList<ReportDefinition> All =
    [
        new("RPT-MC-01", "Current Asset Location", ReportCategories.Location,
            "Snapshot of where every asset is now, with location source, confidence and freshness.",
            ["Assets", "Location Service", "Tracking & IoT"], ReportFrequency.Daily, "07:00", null, null, AllFormats, true,
            Cols("Asset", "Asset Name", "Category", "Site", "Registered Location", "Current Location", "Source", "Confidence", "Last Seen", "Freshness")),
        new("RPT-MC-02", "Location Change History", ReportCategories.Location,
            "Every completed location change in the period: from, to, when and on which movement.",
            ["Asset Movement", "Location Service"], ReportFrequency.OnDemand, "07:00", null, null, AllFormats, false,
            Cols("Asset", "Asset Name", "Category", "Site", "From", "To", "Moved At", "Movement", "Movement Type", "Received By")),
        new("RPT-MC-03", "Stale / Untracked Assets", ReportCategories.Location,
            "Tracked assets with no location update within the freshness period, and how long they have been silent.",
            ["Tracking & IoT", "Assets"], ReportFrequency.Daily, "07:30", null, null, AllFormats, true,
            Cols("Asset", "Category", "Site", "Tag", "Technology", "Last Location", "Last Seen", "Silent For", "Device Status", "Battery %")),
        new("RPT-MC-04", "Zone & Geofence Events", ReportCategories.Location,
            "Restricted zone entries, unexpected site exits and location mismatches detected in the period.",
            ["Tracking & IoT", "Movement & Custody Exceptions"], ReportFrequency.Daily, "08:30", null, null, AllFormats, false,
            Cols("Exception", "Type", "Severity", "Asset", "Site", "Detected At", "Detected By", "Expected Location", "Observed Location", "Status")),
        new("RPT-MC-05", "Asset Movement", ReportCategories.Movement,
            "Movement requests raised in the period with route, status and dispatch / receipt dates.",
            ["Asset Movement", "Assets", "Master Data"], ReportFrequency.Daily, "08:00", null, null, AllFormats, false,
            Cols("Movement", "Type", "Asset", "Asset Name", "Category", "From", "To", "Status", "Requested By", "Requested At", "Dispatched At", "Received At")),
        new("RPT-MC-06", "Unauthorized Movement", ReportCategories.Movement,
            "Assets moved or taken off site without an approved movement, gate pass or dispatch.",
            ["Tracking & IoT", "Movement & Custody Exceptions"], ReportFrequency.Daily, "09:00", null, null, PdfExcel, false,
            Cols("Exception", "Type", "Severity", "Asset", "Asset Name", "Site", "Detected At", "Expected Location", "Observed Location", "Custodian", "Status", "Age")),
        new("RPT-MC-07", "Gate Pass", ReportCategories.Movement,
            "Gate passes issued for temporary transfers in the period, with validity and whether the asset came back.",
            ["Temporary Asset Transfer", "Asset Movement"], ReportFrequency.Weekly, "17:00", "Friday", null, AllFormats, false,
            Cols("Gate Pass", "Transfer", "Asset", "Asset Name", "Borrower", "Issued At", "Valid Until", "Gate Pass Status", "Transfer Status", "Returned At")),
        new("RPT-MC-08", "Assignment Register", ReportCategories.Custody,
            "Asset assignments to users, departments, locations and vendors effective in the period.",
            ["Assignment / Ownership", "User Management"], ReportFrequency.Monthly, "07:00", null, 1, AllFormats, false,
            Cols("Assignment", "Asset", "Asset Name", "Category", "Site", "Type", "Assigned To", "Effective From", "Effective To", "Assigned By", "Status")),
        new("RPT-MC-09", "Ownership Register", ReportCategories.Custody,
            "Owner and ownership type of every asset from the asset register, with its current assignment.",
            ["Assets", "Assignment / Ownership"], ReportFrequency.Monthly, "07:00", null, 1, PdfExcel, true,
            Cols("Asset", "Asset Name", "Category", "Site", "Owner", "Ownership Type", "Assigned To", "Assigned Since", "Lifecycle")),
        new("RPT-MC-10", "Custody Register", ReportCategories.Custody,
            "Custody records in force or opened in the period: custodian, acknowledgement, due date and evidence.",
            ["Custody Management", "User Management"], ReportFrequency.Daily, "07:00", null, null, AllFormats, false,
            Cols("Custody", "Asset", "Asset Name", "Category", "Site", "Custodian", "Department", "Type", "Checked Out", "Acknowledged", "Due", "Status")),
        new("RPT-MC-11", "Custody Compliance Violations", ReportCategories.Custody,
            "Custody compliance violations detected in the period by rule, custodian and department.",
            ["Custody Compliance"], ReportFrequency.Weekly, "08:00", "Monday", null, AllFormats, false,
            Cols("Violation", "Rule", "Rule Name", "Severity", "Asset", "Custodian", "Department", "Site", "Detected At", "Status", "Details")),
        new("RPT-MC-12", "Exception Register & SLA", ReportCategories.Custody,
            "Every movement & custody exception in the period with stage, assignee, SLA and resolution.",
            ["Movement & Custody Exceptions"], ReportFrequency.Daily, "18:00", null, null, AllFormats, false,
            Cols("Exception", "Type", "Severity", "Asset", "Site", "Detected At", "Status", "Assigned To", "SLA (h)", "Age", "SLA Breached", "Root Cause", "Resolution")),
        new("RPT-MC-13", "Check-Out / Check-In Register", ReportCategories.Usage,
            "Check-outs in the period with custodian, purpose, due date, return and condition.",
            ["Check-Out / Check-In", "Assets"], ReportFrequency.Daily, "19:00", null, null, AllFormats, false,
            Cols("Transaction", "Asset", "Asset Name", "Category", "Site", "Checked Out To", "Purpose", "Checked Out", "Due", "Checked In", "Condition Out", "Condition In", "Status")),
        new("RPT-MC-14", "Overdue Returns", ReportCategories.Usage,
            "Check-outs and temporary transfers past their expected return, longest overdue first.",
            ["Check-Out / Check-In", "Temporary Asset Transfer"], ReportFrequency.Daily, "09:30", null, null, AllFormats, true,
            Cols("Reference", "Source", "Asset", "Asset Name", "Site", "Held By", "Expected Return", "Overdue By", "Overdue Days")),
        new("RPT-MC-15", "Reservation Register", ReportCategories.Usage,
            "Reservations overlapping the period with requestor, assets, dates and status.",
            ["Reservation Management", "Assets"], ReportFrequency.Weekly, "07:00", "Monday", null, AllFormats, false,
            Cols("Reservation", "Asset", "Asset Name", "Category", "Site", "Requestor", "Department", "Start", "End", "Status")),
        new("RPT-MC-16", "Asset Utilization", ReportCategories.Usage,
            "Share of the period each asset spent checked out, with number of check-outs.",
            ["Check-Out / Check-In", "Assets"], ReportFrequency.Monthly, "07:30", null, 1, AllFormats, false,
            Cols("Asset", "Asset Name", "Category", "Site", "Check-Outs", "Hours In Use", "Hours In Period", "Utilization %", "Last Used")),
        new("RPT-MC-17", "Asset Availability", ReportCategories.Usage,
            "Current state of every asset: available, checked out, reserved, in transit, on loan or under maintenance.",
            ["Assets", "Check-Out / Check-In", "Reservation Management", "Asset Movement", "Maintenance"], ReportFrequency.OnDemand, "07:00", null, null, AllFormats, true,
            Cols("Asset", "Asset Name", "Category", "Site", "Availability", "Reference", "Held By", "Until"))
    ];

    public static ReportDefinition? Find(string? code) =>
        All.FirstOrDefault(report => string.Equals(report.Code, code?.Trim(), StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// Builds the rows of each report from the module that owns the data, then applies Site, Asset Category and
/// Custodian using the asset register (Assets) and site names (Master Data).
/// </summary>
public sealed class ReportDataBuilder(
    IRegisteredAssetReader registered,
    IAssetCatalog assets,
    IAssetCurrentLocationRepository currentLocations,
    IAssetMovementRepository movements,
    IAssetCheckOutRepository checkOuts,
    IAssetReservationRepository reservations,
    ICustodyRecordRepository custodyRecords,
    IOwnershipAssignmentRepository assignments,
    ITemporaryTransferRepository transfers,
    IMovementCustodyExceptionRepository exceptions,
    ICustodyComplianceRepository compliance,
    IMaintenanceWindowReader maintenance,
    IVerificationSourceReader places,
    int staleHours = 24)
{
    private static readonly string[] MovementStatuses =
        [AssetMovementStatus.Draft, AssetMovementStatus.Requested, AssetMovementStatus.Approved, AssetMovementStatus.Rejected,
         AssetMovementStatus.InTransit, AssetMovementStatus.Received, AssetMovementStatus.Cancelled];

    private sealed record Row(string? AssetId, IReadOnlyList<string?> People, Dictionary<string, string?> Values);

    public async Task<ReportTable> BuildAsync(ReportDefinition report, ReportFilter filter, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var rows = report.Code switch
        {
            "RPT-MC-01" => await CurrentLocationAsync(filter, now, cancellationToken),
            "RPT-MC-02" => await LocationChangesAsync(filter, cancellationToken),
            "RPT-MC-03" => await StaleAsync(now, cancellationToken),
            "RPT-MC-04" => await ExceptionRowsAsync(filter, [MovementCustodyExceptionType.RestrictedZoneEntry, MovementCustodyExceptionType.UnexpectedSiteExit, MovementCustodyExceptionType.LocationMismatch], now, cancellationToken),
            "RPT-MC-05" => await MovementsAsync(filter, cancellationToken),
            "RPT-MC-06" => await ExceptionRowsAsync(filter, [MovementCustodyExceptionType.UnauthorizedMovement, MovementCustodyExceptionType.UnexpectedSiteExit], now, cancellationToken),
            "RPT-MC-07" => await GatePassesAsync(filter, now, cancellationToken),
            "RPT-MC-08" => await AssignmentsAsync(filter, cancellationToken),
            "RPT-MC-09" => await OwnershipAsync(filter, cancellationToken),
            "RPT-MC-10" => await CustodyAsync(filter, now, cancellationToken),
            "RPT-MC-11" => await ViolationsAsync(filter, cancellationToken),
            "RPT-MC-12" => await ExceptionRowsAsync(filter, null, now, cancellationToken),
            "RPT-MC-13" => await CheckOutsAsync(filter, now, cancellationToken),
            "RPT-MC-14" => await OverdueAsync(filter, now, cancellationToken),
            "RPT-MC-15" => await ReservationsAsync(filter, cancellationToken),
            "RPT-MC-16" => await UtilizationAsync(filter, now, cancellationToken),
            "RPT-MC-17" => await AvailabilityAsync(filter, now, cancellationToken),
            _ => []
        };

        // Site, Asset Category and Custodian, from the asset register.
        var ids = rows.Select(row => row.AssetId).OfType<string>().Distinct().ToList();
        var snapshots = ids.Count == 0 ? new Dictionary<string, AssetSnapshot>() : await assets.GetManyAsync(ids, cancellationToken);
        var sites = (await places.GetSitesAsync(null, filter.ClientId, 2000, cancellationToken)).GroupBy(site => site.Id).ToDictionary(group => group.Key, group => group.First().Name);
        var custodian = filter.Custodian?.Trim();
        var result = new List<IReadOnlyDictionary<string, string?>>();
        foreach (var row in rows)
        {
            var asset = row.AssetId is null ? null : snapshots.GetValueOrDefault(row.AssetId);
            if (!string.IsNullOrWhiteSpace(filter.ClientId) && asset?.ClientId is { } owner && owner != filter.ClientId)
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(filter.SiteId) && asset?.SiteId != filter.SiteId.Trim())
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(filter.Category) && !string.Equals(asset?.Category, filter.Category.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(custodian) && !row.People.Any(person => string.Equals(person, custodian, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            var values = new Dictionary<string, string?>(row.Values);
            foreach (var column in report.Columns)
            {
                values.TryAdd(column.Key, null);
            }

            if (asset is not null)
            {
                values["asset"] ??= asset.Code;
                if (values.ContainsKey("asset_name")) values["asset_name"] ??= asset.Name;
                if (values.ContainsKey("category")) values["category"] ??= asset.Category;
                if (values.ContainsKey("site")) values["site"] ??= asset.SiteId is null ? null : sites.GetValueOrDefault(asset.SiteId);
            }

            result.Add(report.Columns.ToDictionary(column => column.Key, column => values.GetValueOrDefault(column.Key)));
        }

        return new ReportTable(report, filter, result, Summarize(report, result),
            filter.SiteId is null ? null : sites.GetValueOrDefault(filter.SiteId));
    }

    private static IReadOnlyDictionary<string, string> Summarize(ReportDefinition report, IReadOnlyList<IReadOnlyDictionary<string, string?>> rows)
    {
        var summary = new Dictionary<string, string> { ["Rows"] = rows.Count.ToString(CultureInfo.InvariantCulture) };
        foreach (var key in new[] { "status", "availability", "severity", "confidence", "type" })
        {
            if (report.Columns.Any(column => column.Key == key))
            {
                foreach (var group in rows.GroupBy(row => row[key] ?? "—").OrderByDescending(group => group.Count()).Take(6))
                {
                    summary[$"{report.Columns.First(column => column.Key == key).Label}: {group.Key}"] = group.Count().ToString(CultureInfo.InvariantCulture);
                }

                break;
            }
        }

        if (report.Code == "RPT-MC-16" && rows.Count > 0)
        {
            var average = rows.Select(row => double.TryParse(row["utilization_pct"], NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : 0).Average();
            summary["Average utilization %"] = average.ToString("0.0", CultureInfo.InvariantCulture);
        }

        return summary;
    }

    // ---------------------------------------------------------------- builders

    private async Task<List<Row>> CurrentLocationAsync(ReportFilter filter, DateTime now, CancellationToken cancellationToken)
    {
        var tracked = (await currentLocations.GetAllAsync(cancellationToken)).GroupBy(item => item.AssetId).ToDictionary(group => group.Key, group => group.First());
        return (await registered.GetAllAsync(filter.ClientId, cancellationToken)).Select(asset =>
        {
            var seen = tracked.GetValueOrDefault(asset.Id) ?? (asset.RegistrationId is null ? null : tracked.GetValueOrDefault(asset.RegistrationId));
            var age = seen?.LastSeenAt is { } at ? now - at : (TimeSpan?)null;
            return new Row(asset.Id, [], new()
            {
                ["asset"] = asset.Code,
                ["asset_name"] = asset.AssetName,
                ["category"] = asset.Category,
                ["registered_location"] = asset.Location,
                ["current_location"] = seen is null ? asset.Location : Place(seen) ?? asset.Location,
                ["source"] = seen is null ? "Asset register" : seen.Technology ?? seen.Source ?? "Tracking & IoT",
                ["confidence"] = age is null ? "Registered" : age.Value.TotalHours <= 1 ? "High" : age.Value.TotalHours <= staleHours ? "Medium" : "Low",
                ["last_seen"] = Date(seen?.LastSeenAt),
                ["freshness"] = age is null ? "—" : Age(age.Value)
            });
        }).ToList();
    }

    private async Task<List<Row>> LocationChangesAsync(ReportFilter filter, CancellationToken cancellationToken) =>
        (await movements.GetByStatusesAsync([AssetMovementStatus.Received], cancellationToken))
        .Where(movement => SameClient(movement, filter) && movement.ReceivedAt >= filter.From && movement.ReceivedAt <= filter.To)
        .SelectMany(movement => movement.Assets.Select(asset => new Row(asset.AssetId, [], new()
        {
            ["asset"] = asset.AssetTag,
            ["asset_name"] = asset.AssetName,
            ["from"] = Location(movement.FromLocation),
            ["to"] = Location(movement.ToLocation),
            ["moved_at"] = Date(movement.ReceivedAt),
            ["movement"] = movement.MovementNumber,
            ["movement_type"] = movement.MovementType,
            ["received_by"] = movement.ReceivedBy
        })))
        .OrderByDescending(row => row.Values["moved_at"])
        .ToList();

    private async Task<List<Row>> StaleAsync(DateTime now, CancellationToken cancellationToken) =>
        (await currentLocations.GetAllAsync(cancellationToken))
        .Where(item => item.LastSeenAt is null || item.LastSeenAt < now.AddHours(-staleHours))
        .OrderBy(item => item.LastSeenAt)
        .Select(item => new Row(item.AssetId, [], new()
        {
            ["tag"] = item.TagId,
            ["technology"] = item.Technology,
            ["last_location"] = Place(item),
            ["last_seen"] = Date(item.LastSeenAt),
            ["silent_for"] = item.LastSeenAt is null ? "Never seen" : Age(now - item.LastSeenAt.Value),
            ["device_status"] = item.DeviceStatus,
            ["battery_pct"] = item.Battery?.ToString("0", CultureInfo.InvariantCulture)
        }))
        .ToList();

    private async Task<List<Row>> ExceptionRowsAsync(ReportFilter filter, string[]? types, DateTime now, CancellationToken cancellationToken)
    {
        var found = await exceptions.SearchAsync(new MovementCustodyExceptionFilter(null, types is null ? null : string.Join(",", types), null, filter.ClientId, Limit: 5000), cancellationToken);
        return found.Where(item => item.DetectedAt >= filter.From && item.DetectedAt <= filter.To)
            .OrderByDescending(item => item.DetectedAt)
            .Select(item =>
            {
                var view = Exceptions.MovementCustodyExceptionService.Map(item, now);
                return new Row(item.AssetId, [item.CurrentCustodian?.CustodianId, item.CurrentCustodian?.CustodianName], new()
                {
                    ["exception"] = item.ExceptionNumber,
                    ["type"] = view.ExceptionType,
                    ["severity"] = item.Severity,
                    ["asset"] = item.AssetCode,
                    ["asset_name"] = item.AssetName,
                    ["site"] = item.SiteName,
                    ["detected_at"] = Date(item.DetectedAt),
                    ["detected_by"] = item.DetectedBy ?? item.SourceModule,
                    ["expected_location"] = item.ExpectedLocation,
                    ["observed_location"] = view.ObservedLocation,
                    ["custodian"] = item.CurrentCustodian?.CustodianName,
                    ["status"] = view.Status,
                    ["assigned_to"] = item.AssignedTo?.Name,
                    ["sla_(h)"] = view.SlaHours?.ToString(CultureInfo.InvariantCulture),
                    ["age"] = view.Age,
                    ["sla_breached"] = view.SlaBreached ? "Yes" : "No",
                    ["root_cause"] = item.RootCause,
                    ["resolution"] = item.Resolution
                });
            }).ToList();
    }

    private async Task<List<Row>> MovementsAsync(ReportFilter filter, CancellationToken cancellationToken) =>
        (await movements.GetByStatusesAsync(MovementStatuses, cancellationToken))
        .Where(movement => SameClient(movement, filter) && (movement.RequestedAt ?? movement.CreatedAt) is { } at && at >= filter.From && at <= filter.To)
        .OrderByDescending(movement => movement.RequestedAt ?? movement.CreatedAt)
        .SelectMany(movement => movement.Assets.Select(asset => new Row(asset.AssetId, [movement.RequestedBy, movement.RequestedByName], new()
        {
            ["movement"] = movement.MovementNumber,
            ["type"] = movement.MovementType,
            ["asset"] = asset.AssetTag,
            ["asset_name"] = asset.AssetName,
            ["from"] = Location(movement.FromLocation),
            ["to"] = Location(movement.ToLocation),
            ["status"] = movement.Status,
            ["requested_by"] = movement.RequestedByName ?? movement.RequestedBy,
            ["requested_at"] = Date(movement.RequestedAt ?? movement.CreatedAt),
            ["dispatched_at"] = Date(movement.DispatchedAt),
            ["received_at"] = Date(movement.ReceivedAt)
        })))
        .ToList();

    private async Task<List<Row>> GatePassesAsync(ReportFilter filter, DateTime now, CancellationToken cancellationToken) =>
        (await transfers.SearchAsync(new TemporaryTransferFilter(null, null, null, null, null, filter.ClientId), cancellationToken))
        .Where(transfer => transfer.GatePass is { } pass && pass.IssuedAt >= filter.From && pass.IssuedAt <= filter.To)
        .OrderByDescending(transfer => transfer.GatePass!.IssuedAt)
        .Select(transfer => new Row(transfer.Asset.AssetId, [transfer.Borrower.UserId, transfer.Borrower.Name], new()
        {
            ["gate_pass"] = transfer.GatePass!.Number,
            ["transfer"] = transfer.TransferNumber,
            ["asset"] = transfer.Asset.AssetCode ?? transfer.Asset.AssetTag,
            ["asset_name"] = transfer.Asset.AssetName,
            ["borrower"] = transfer.Borrower.Company is { Length: > 0 } company ? $"{transfer.Borrower.Name} ({company})" : transfer.Borrower.Name,
            ["issued_at"] = Date(transfer.GatePass.IssuedAt),
            ["valid_until"] = Date(transfer.GatePass.ValidUntil),
            ["gate_pass_status"] = transfer.GatePass.Status == TransferGatePassStatus.Open && transfer.GatePass.ValidUntil < now ? "Expired" : transfer.GatePass.Status,
            ["transfer_status"] = transfer.Status,
            ["returned_at"] = Date(transfer.ReturnedAt)
        }))
        .ToList();

    private async Task<List<Row>> AssignmentsAsync(ReportFilter filter, CancellationToken cancellationToken) =>
        (await assignments.SearchAsync(new OwnershipAssignmentFilter(null, null, null, null, null, false, filter.ClientId), cancellationToken))
        .Where(item => item.EffectiveFrom <= filter.To && (item.EffectiveTo ?? item.ReleasedAt ?? DateTime.MaxValue) >= filter.From)
        .OrderByDescending(item => item.EffectiveFrom)
        .Select(item => new Row(item.AssetId, [item.AssignedTo.Id, item.AssignedTo.Code, item.AssignedTo.Name], new()
        {
            ["assignment"] = item.AssignmentNumber,
            ["asset"] = item.AssetTag,
            ["asset_name"] = item.AssetName,
            ["type"] = item.AssignmentType,
            ["assigned_to"] = item.AssignedTo.Name,
            ["effective_from"] = Date(item.EffectiveFrom),
            ["effective_to"] = Date(item.EffectiveTo),
            ["assigned_by"] = item.AssignedBy,
            ["status"] = item.Status
        }))
        .ToList();

    private async Task<List<Row>> OwnershipAsync(ReportFilter filter, CancellationToken cancellationToken)
    {
        var active = (await assignments.SearchAsync(new OwnershipAssignmentFilter(null, null, null, null, null, false, filter.ClientId), cancellationToken))
            .Where(item => item.ReleasedAt is null)
            .GroupBy(item => item.AssetId).ToDictionary(group => group.Key, group => group.OrderByDescending(item => item.EffectiveFrom).First());
        return (await registered.GetAllAsync(filter.ClientId, cancellationToken)).Select(asset =>
        {
            var assignment = active.GetValueOrDefault(asset.Id) ?? (asset.RegistrationId is null ? null : active.GetValueOrDefault(asset.RegistrationId));
            return new Row(asset.Id, [asset.Owner, assignment?.AssignedTo.Id, assignment?.AssignedTo.Name], new()
            {
                ["asset"] = asset.Code,
                ["asset_name"] = asset.AssetName,
                ["category"] = asset.Category,
                ["owner"] = asset.Owner,
                ["ownership_type"] = asset.OwnershipType,
                ["assigned_to"] = assignment?.AssignedTo.Name,
                ["assigned_since"] = Date(assignment?.EffectiveFrom),
                ["lifecycle"] = asset.LifecycleStatus
            });
        }).ToList();
    }

    private async Task<List<Row>> CustodyAsync(ReportFilter filter, DateTime now, CancellationToken cancellationToken) =>
        (await custodyRecords.SearchAsync(new CustodyRecordFilter(null, null, null, null, false, filter.ClientId), cancellationToken))
        .Where(record => record.CheckedOutAt <= filter.To && (record.ReturnedAt ?? DateTime.MaxValue) >= filter.From)
        .Select(record => new Row(record.AssetId, [record.Custodian.CustodianId, record.Custodian.CustodianCode, record.Custodian.CustodianName], new()
        {
            ["custody"] = record.CustodyNumber,
            ["asset"] = record.AssetTag,
            ["asset_name"] = record.AssetName,
            ["custodian"] = record.Custodian.CustodianName,
            ["department"] = record.Custodian.DepartmentName,
            ["type"] = record.CustodyType,
            ["checked_out"] = Date(record.CheckedOutAt),
            ["acknowledged"] = record.Acknowledged ? Date(record.AcknowledgedAt) ?? "Yes" : "No",
            ["due"] = Date(record.ExpectedReturnDate),
            ["status"] = record.Status == CustodyStatus.CheckedOut && record.ExpectedReturnDate < now ? CustodyStatus.Overdue : record.Status
        }))
        .ToList();

    private async Task<List<Row>> ViolationsAsync(ReportFilter filter, CancellationToken cancellationToken) =>
        (await compliance.SearchViolationsAsync(new ComplianceViolationFilter(null, "All", null, null, null, null, null, filter.ClientId), cancellationToken))
        .Where(item => item.DetectedAt >= filter.From && item.DetectedAt <= filter.To)
        .Select(item => new Row(item.AssetId, [item.Custodian?.CustodianId, item.Custodian?.CustodianName], new()
        {
            ["violation"] = item.ViolationNumber,
            ["rule"] = item.RuleCode,
            ["rule_name"] = item.RuleName,
            ["severity"] = item.Severity,
            ["asset"] = item.AssetCode,
            ["custodian"] = item.Custodian?.CustodianName,
            ["department"] = item.Department,
            ["site"] = item.SiteName,
            ["detected_at"] = Date(item.DetectedAt),
            ["status"] = item.Status,
            ["details"] = item.Details
        }))
        .ToList();

    private async Task<List<Row>> CheckOutsAsync(ReportFilter filter, DateTime now, CancellationToken cancellationToken) =>
        (await checkOuts.GetAllAsync(filter.ClientId, cancellationToken))
        .Where(item => item.CheckedOutAt >= filter.From && item.CheckedOutAt <= filter.To)
        .OrderByDescending(item => item.CheckedOutAt)
        .Select(item => new Row(item.AssetId, [item.CheckedOutTo.CustodianId, item.CheckedOutTo.CustodianCode, item.CheckedOutTo.CustodianName], new()
        {
            ["transaction"] = item.TransactionNumber,
            ["asset"] = item.AssetCode ?? item.AssetTag,
            ["asset_name"] = item.AssetName,
            ["checked_out_to"] = item.CheckedOutTo.CustodianName,
            ["purpose"] = item.Purpose,
            ["checked_out"] = Date(item.CheckedOutAt),
            ["due"] = Date(item.ExpectedReturnAt),
            ["checked_in"] = Date(item.CheckedInAt),
            ["condition_out"] = item.ConditionOut,
            ["condition_in"] = item.ConditionIn,
            ["status"] = item.Status == CheckOutStatus.CheckedOut && item.ExpectedReturnAt < now ? CheckOutStatus.Overdue : item.Status
        }))
        .ToList();

    private async Task<List<Row>> OverdueAsync(ReportFilter filter, DateTime now, CancellationToken cancellationToken)
    {
        var rows = (await checkOuts.GetAllAsync(filter.ClientId, cancellationToken))
            .Where(item => item.Status == CheckOutStatus.CheckedOut && item.ExpectedReturnAt < now)
            .Select(item => (Due: item.ExpectedReturnAt, Row: new Row(item.AssetId, [item.CheckedOutTo.CustodianId, item.CheckedOutTo.CustodianName], new()
            {
                ["reference"] = item.TransactionNumber,
                ["source"] = "Check-Out",
                ["asset"] = item.AssetCode ?? item.AssetTag,
                ["asset_name"] = item.AssetName,
                ["held_by"] = item.CheckedOutTo.CustodianName
            })))
            .Concat((await transfers.SearchAsync(new TemporaryTransferFilter(null, null, null, null, null, filter.ClientId), cancellationToken))
                .Where(item => item.Status is TemporaryTransferStatus.Active or TemporaryTransferStatus.ReturnInitiated && item.ExpectedReturnDate < now)
                .Select(item => (Due: item.ExpectedReturnDate, Row: new Row(item.Asset.AssetId, [item.Borrower.UserId, item.Borrower.Name], new()
                {
                    ["reference"] = item.TransferNumber,
                    ["source"] = "Temporary Transfer",
                    ["asset"] = item.Asset.AssetCode ?? item.Asset.AssetTag,
                    ["asset_name"] = item.Asset.AssetName,
                    ["held_by"] = item.Borrower.Name
                }))))
            .OrderBy(item => item.Due)
            .ToList();
        foreach (var (due, row) in rows)
        {
            row.Values["expected_return"] = Date(due);
            row.Values["overdue_by"] = Age(now - due);
            row.Values["overdue_days"] = Math.Floor((now - due).TotalDays).ToString(CultureInfo.InvariantCulture);
        }

        return rows.Select(item => item.Row).ToList();
    }

    private async Task<List<Row>> ReservationsAsync(ReportFilter filter, CancellationToken cancellationToken) =>
        (await reservations.GetAllAsync(filter.ClientId, cancellationToken))
        .Where(item => (item.StartAt ?? DateTime.MaxValue) <= filter.To && (item.EndAt ?? item.StartAt ?? DateTime.MinValue) >= filter.From)
        .OrderBy(item => item.StartAt)
        .SelectMany(item => item.Items.Select(asset => new Row(asset.AssetId,
            [item.Requestor?.CustodianId, item.Requestor?.CustodianName, item.ReserveFor?.CustodianId, item.ReserveFor?.CustodianName], new()
            {
                ["reservation"] = item.ReservationNumber,
                ["asset"] = asset.AssetCode ?? asset.AssetTag,
                ["asset_name"] = asset.AssetName,
                ["requestor"] = item.ReserveFor?.CustodianName ?? item.Requestor?.CustodianName,
                ["department"] = item.Department,
                ["start"] = Date(item.StartAt),
                ["end"] = Date(item.EndAt),
                ["status"] = item.Status
            })))
        .ToList();

    private async Task<List<Row>> UtilizationAsync(ReportFilter filter, DateTime now, CancellationToken cancellationToken)
    {
        var end = filter.To < now ? filter.To : now;
        var periodHours = Math.Max(0, (end - filter.From).TotalHours);
        var byAsset = (await checkOuts.GetAllAsync(filter.ClientId, cancellationToken)).GroupBy(item => item.AssetId).ToDictionary(group => group.Key, group => group.ToList());
        return (await registered.GetAllAsync(filter.ClientId, cancellationToken)).Select(asset =>
        {
            var uses = (byAsset.GetValueOrDefault(asset.Id) ?? []).Concat(asset.RegistrationId is null ? [] : byAsset.GetValueOrDefault(asset.RegistrationId) ?? []).ToList();
            var inPeriod = uses.Where(use => use.CheckedOutAt <= end && (use.CheckedInAt ?? now) >= filter.From).ToList();
            var hours = inPeriod.Sum(use =>
            {
                var start = use.CheckedOutAt > filter.From ? use.CheckedOutAt : filter.From;
                var stop = (use.CheckedInAt ?? now) < end ? use.CheckedInAt ?? now : end;
                return Math.Max(0, (stop - start).TotalHours);
            });
            return new Row(asset.Id, inPeriod.SelectMany(use => new[] { use.CheckedOutTo.CustodianId, use.CheckedOutTo.CustodianName }).ToList(), new()
            {
                ["asset"] = asset.Code,
                ["asset_name"] = asset.AssetName,
                ["category"] = asset.Category,
                ["check-outs"] = inPeriod.Count.ToString(CultureInfo.InvariantCulture),
                ["hours_in_use"] = hours.ToString("0.0", CultureInfo.InvariantCulture),
                ["hours_in_period"] = periodHours.ToString("0", CultureInfo.InvariantCulture),
                ["utilization_pct"] = (periodHours == 0 ? 0 : Math.Min(100, 100 * hours / periodHours)).ToString("0.0", CultureInfo.InvariantCulture),
                ["last_used"] = Date(uses.Select(use => (DateTime?)use.CheckedOutAt).Max())
            });
        })
        .OrderByDescending(row => double.Parse(row.Values["utilization_pct"]!, CultureInfo.InvariantCulture))
        .ToList();
    }

    private async Task<List<Row>> AvailabilityAsync(ReportFilter filter, DateTime now, CancellationToken cancellationToken)
    {
        var all = await registered.GetAllAsync(filter.ClientId, cancellationToken);
        var openCheckOuts = (await checkOuts.GetAllAsync(filter.ClientId, cancellationToken)).Where(item => item.Status == CheckOutStatus.CheckedOut)
            .GroupBy(item => item.AssetId).ToDictionary(group => group.Key, group => group.First());
        var inTransit = (await movements.GetByStatusesAsync([AssetMovementStatus.InTransit], cancellationToken))
            .SelectMany(movement => movement.Assets.Select(asset => (asset.AssetId, movement))).GroupBy(item => item.AssetId).ToDictionary(group => group.Key, group => group.First().movement);
        var loans = (await transfers.SearchAsync(new TemporaryTransferFilter(null, null, null, null, null, filter.ClientId), cancellationToken))
            .Where(item => item.Status is TemporaryTransferStatus.Active or TemporaryTransferStatus.ReturnInitiated)
            .GroupBy(item => item.Asset.AssetId).ToDictionary(group => group.Key, group => group.First());
        var reserved = (await reservations.GetByStatusesAsync([ReservationStatus.Booked, ReservationStatus.InUse], cancellationToken))
            .Where(item => item.StartAt <= now && (item.EndAt ?? item.StartAt) >= now)
            .SelectMany(item => item.Items.Select(asset => (asset.AssetId, item))).GroupBy(item => item.AssetId).ToDictionary(group => group.Key, group => group.First().item);
        var custody = (await custodyRecords.SearchAsync(new CustodyRecordFilter(null, CustodyStatus.CheckedOut, null, null, false, filter.ClientId), cancellationToken))
            .GroupBy(item => item.AssetId).ToDictionary(group => group.Key, group => group.First());
        var maintenanceNow = (await maintenance.GetAsync(null, now, now.AddMinutes(1), cancellationToken)).Where(window => window.Start <= now)
            .GroupBy(window => window.AssetReference).ToDictionary(group => group.Key, group => group.First());

        return all.Select(asset =>
        {
            T? Of<T>(IReadOnlyDictionary<string, T> map) where T : class =>
                map.GetValueOrDefault(asset.Id) ?? (asset.RegistrationId is null ? null : map.GetValueOrDefault(asset.RegistrationId))
                ?? (asset.AssetTag is null ? null : map.GetValueOrDefault(asset.AssetTag));
            (string State, string? Reference, string? HeldBy, DateTime? Until) state =
                asset.LifecycleStatus is { } lifecycle && System.Text.RegularExpressions.Regex.IsMatch(lifecycle, "dispos|retir|scrap|lost", System.Text.RegularExpressions.RegexOptions.IgnoreCase)
                    ? ($"Unavailable ({lifecycle})", null, null, null)
                    : Of(maintenanceNow) is { } window ? ("Under Maintenance", window.Reference, window.Source, window.End)
                    : Of(inTransit) is { } movement ? ("In Transit", movement.MovementNumber, movement.Carrier, movement.RequiredBy)
                    : Of(openCheckOuts) is { } checkOut ? (checkOut.ExpectedReturnAt < now ? "Checked Out (overdue)" : "Checked Out", checkOut.TransactionNumber, checkOut.CheckedOutTo.CustodianName, checkOut.ExpectedReturnAt)
                    : Of(loans) is { } loan ? ("On Loan", loan.TransferNumber, loan.Borrower.Name, loan.ExpectedReturnDate)
                    : Of(reserved) is { } reservation ? ("Reserved", reservation.ReservationNumber, reservation.ReserveFor?.CustodianName ?? reservation.Requestor?.CustodianName, reservation.EndAt)
                    : Of(custody) is { } record ? ("In Custody", record.CustodyNumber, record.Custodian.CustodianName, record.ExpectedReturnDate)
                    : ("Available", null, null, null);
            return new Row(asset.Id, [state.HeldBy], new()
            {
                ["asset"] = asset.Code,
                ["asset_name"] = asset.AssetName,
                ["category"] = asset.Category,
                ["availability"] = state.State,
                ["reference"] = state.Reference,
                ["held_by"] = state.HeldBy,
                ["until"] = Date(state.Until)
            });
        }).ToList();
    }

    // ---------------------------------------------------------------- helpers

    private static bool SameClient(A360.Domain.Entities.BaseEntity entity, ReportFilter filter) =>
        string.IsNullOrWhiteSpace(filter.ClientId) || entity.ClientId is null || entity.ClientId == filter.ClientId;

    private static string? Location(MovementLocation location) =>
        location.LocationPath ?? (string.Join(" › ", new[] { location.SiteName, location.BuildingName, location.ZoneName }.Where(part => !string.IsNullOrWhiteSpace(part))) is { Length: > 0 } path ? path : null);

    private static string? Place(AssetCurrentLocation location) =>
        location.LocationPath ?? (string.Join(" › ", new[] { location.FloorName, location.ZoneName }.Where(part => !string.IsNullOrWhiteSpace(part))) is { Length: > 0 } path ? path : null);

    public static string? Date(DateTime? value) => value?.ToString("dd MMM yyyy HH:mm", CultureInfo.InvariantCulture);

    private static string Age(TimeSpan span) =>
        span.TotalDays >= 1 ? $"{(int)span.TotalDays}d {span.Hours}h" : span.TotalHours >= 1 ? $"{(int)span.TotalHours}h" : $"{Math.Max(0, (int)span.TotalMinutes)}m";
}
