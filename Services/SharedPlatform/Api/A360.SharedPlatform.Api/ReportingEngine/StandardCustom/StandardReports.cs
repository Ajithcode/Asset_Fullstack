using Microsoft.Extensions.Hosting;

namespace A360.SharedPlatform.Api.ReportingEngine.StandardCustom;

/// <summary>
/// The built-in reports (STD-001 …) and dashboards (STD-DSH-001 …): Movement &amp; Custody first, then the platform's
/// documents and signature requests. They are read-only; people copy one to change it.
/// </summary>
public static class StandardReports
{
    public const string CustodyCategory = "Movement & Custody";
    public const string PlatformCategory = "Documents & Signatures";

    private static List<ReportColumn> Cols(params string[] fields) => fields.Select(f => new ReportColumn { Field = f }).ToList();

    private static ReportFilter F(string field, string op, string? value = null, string? parameter = null) =>
        new() { Field = field, Operator = op, Value = value, Parameter = parameter };

    private static ReportFilter In(string field, params string[] values) => new() { Field = field, Operator = ReportOperators.In, Values = values.ToList() };

    private static ReportParameter P(string name, string label, string type, string? @default = null, params string[] options) =>
        new() { Name = name, Label = label, Type = type, Default = @default, Options = options.Length == 0 ? null : options.ToList() };

    private static ReportMeasure Count() => new() { Function = ReportFunctions.Count, Key = "count", Label = "Count" };

    private static ReportSort S(string field, bool descending = false) => new() { Field = field, Descending = descending };

    private static ReportDefinition R(string code, string name, string category, string source, string description, Action<ReportDefinition> build)
    {
        var report = new ReportDefinition
        {
            Code = code, Name = name, Category = category, Source = source, Description = description, Kind = ReportKinds.Standard,
            Visibility = ReportVisibility.Shared, Owner = "System", Status = "Active", RowLimit = 1000
        };
        build(report);
        return report;
    }

    private static readonly string[] MovementStatuses = ["Draft", "Requested", "Approved", "Rejected", "In Transit", "Received", "Cancelled"];

    private static List<ReportParameter> Period(int days) =>
    [
        P("from", "From", ReportFieldTypes.Date, $"today-{days}"),
        P("to", "To", ReportFieldTypes.Date, "today")
    ];

    public static IReadOnlyList<ReportDefinition> All() =>
    [
        // ── Movement & Custody ──────────────────────────────────────────────
        R("STD-001", "Custody register", CustodyCategory, "custody-records", "Every asset held right now: by whom, since when and until when.", r =>
        {
            r.Columns = Cols("custodyNumber", "assetTag", "assetName", "custodianName", "department", "custodyType", "checkedOutAt", "expectedReturnDate", "acknowledged");
            r.Parameters = [P("custodian", "Custodian", ReportFieldTypes.Text), P("department", "Department", ReportFieldTypes.Text)];
            r.Filters = [F("status", ReportOperators.Equal, "Checked Out"), F("custodianName", ReportOperators.Contains, parameter: "custodian"),
                F("department", ReportOperators.Equal, parameter: "department")];
            r.Sort = [S("expectedReturnDate")];
            r.RowLimit = 10_000;
        }),
        R("STD-002", "Overdue custody returns", CustodyCategory, "custody-records", "Assets still held after their expected return date.", r =>
        {
            r.Columns = Cols("custodyNumber", "assetTag", "assetName", "custodianName", "department", "checkedOutAt", "expectedReturnDate");
            r.Filters = [F("status", ReportOperators.Equal, "Checked Out"), F("expectedReturnDate", ReportOperators.BeforeNow)];
            r.Sort = [S("expectedReturnDate")];
            r.RowLimit = 10_000;
        }),
        R("STD-003", "Assets in custody by custodian", CustodyCategory, "custody-records", "How many assets each custodian holds.", r =>
        {
            r.GroupBy = ["custodianName"];
            r.Measures = [Count()];
            r.Filters = [F("status", ReportOperators.Equal, "Checked Out")];
            r.Sort = [S("count", true)];
            r.RowLimit = 50;
            r.Chart = new ReportChart { Type = ReportChartTypes.HorizontalBar };
        }),
        R("STD-004", "Asset movement history", CustodyCategory, "asset-movements", "Movement requests in a period, with route and status.", r =>
        {
            r.Columns = Cols("movementNumber", "title", "movementType", "status", "priority", "fromSite", "toSite", "requestedBy", "requestedAt", "receivedAt", "assetTags");
            r.Parameters = [.. Period(30), P("status", "Status", ReportFieldTypes.Text, null, MovementStatuses), P("assetTag", "Asset tag", ReportFieldTypes.Text)];
            r.Filters = [F("requestedAt", ReportOperators.GreaterOrEqual, parameter: "from"), F("requestedAt", ReportOperators.LessOrEqual, parameter: "to"),
                F("status", ReportOperators.Equal, parameter: "status"), F("assetTags", ReportOperators.Contains, parameter: "assetTag")];
            r.Sort = [S("requestedAt", true)];
            r.RowLimit = 10_000;
        }),
        R("STD-005", "Movements by status", CustodyCategory, "asset-movements", "Movement requests in a period, counted by status.", r =>
        {
            r.GroupBy = ["status"];
            r.Measures = [Count()];
            r.Parameters = Period(30);
            r.Filters = [F("requestedAt", ReportOperators.GreaterOrEqual, parameter: "from"), F("requestedAt", ReportOperators.LessOrEqual, parameter: "to")];
            r.Sort = [S("count", true)];
            r.Chart = new ReportChart { Type = ReportChartTypes.Donut };
        }),
        R("STD-006", "Movements per month", CustodyCategory, "asset-movements", "Movement requests of the last twelve months, month by month.", r =>
        {
            r.GroupBy = ["requestedAt:month"];
            r.Measures = [Count()];
            r.Filters = [F("requestedAt", ReportOperators.LastDays, "365")];
            r.Chart = new ReportChart { Type = ReportChartTypes.Line };
        }),
        R("STD-007", "Movements in transit", CustodyCategory, "asset-movements", "Assets on the way: dispatched, not yet received.", r =>
        {
            r.Columns = Cols("movementNumber", "title", "fromSite", "toSite", "dispatchedAt", "carrier", "trackingReference", "requiredBy", "assetTags");
            r.Filters = [F("status", ReportOperators.Equal, "In Transit")];
            r.Sort = [S("dispatchedAt")];
        }),
        R("STD-008", "Open check-outs", CustodyCategory, "asset-check-outs", "Assets checked out and not yet checked in.", r =>
        {
            r.Columns = Cols("transactionNumber", "assetCode", "assetName", "checkedOutTo", "department", "location", "checkedOutAt", "expectedReturnAt");
            r.Filters = [F("status", ReportOperators.Equal, "Checked-Out")];
            r.Sort = [S("expectedReturnAt")];
            r.RowLimit = 10_000;
        }),
        R("STD-009", "Overdue check-outs", CustodyCategory, "asset-check-outs", "Check-outs past their due-back time.", r =>
        {
            r.Columns = Cols("transactionNumber", "assetCode", "assetName", "checkedOutTo", "department", "checkedOutAt", "expectedReturnAt");
            r.Filters = [F("status", ReportOperators.Equal, "Checked-Out"), F("expectedReturnAt", ReportOperators.BeforeNow)];
            r.Sort = [S("expectedReturnAt")];
            r.RowLimit = 10_000;
        }),
        R("STD-010", "Open custody exceptions", CustodyCategory, "custody-exceptions", "Exceptions not yet resolved, newest first.", r =>
        {
            r.Columns = Cols("exceptionNumber", "exceptionType", "severity", "status", "assetCode", "assetName", "location", "detectedAt", "lastDetectedAt", "occurrences");
            r.Parameters = [P("severity", "Severity", ReportFieldTypes.Text, null, "Low", "Medium", "High", "Critical")];
            r.Filters = [In("status", "Open", "Acknowledged"), F("severity", ReportOperators.Equal, parameter: "severity")];
            r.Sort = [S("detectedAt", true)];
        }),
        R("STD-011", "Custody exceptions by type and severity", CustodyCategory, "custody-exceptions", "Exceptions of the last N days by type and severity.", r =>
        {
            r.GroupBy = ["exceptionType", "severity"];
            r.Measures = [Count()];
            r.Parameters = [P("days", "Last … days", ReportFieldTypes.Number, "90")];
            r.Filters = [F("detectedAt", ReportOperators.LastDays, parameter: "days")];
            r.Sort = [S("count", true)];
            r.Chart = new ReportChart { Type = ReportChartTypes.Bar, X = "exceptionType" };
        }),
        R("STD-012", "Assets in custody", CustodyCategory, "custody-records", "Number of assets held right now.", r =>
        {
            r.Measures = [Count()];
            r.Filters = [F("status", ReportOperators.Equal, "Checked Out")];
            r.Chart = new ReportChart { Type = ReportChartTypes.Kpi };
        }),
        R("STD-013", "Overdue custody returns (count)", CustodyCategory, "custody-records", "Number of assets held past their return date.", r =>
        {
            r.Measures = [Count()];
            r.Filters = [F("status", ReportOperators.Equal, "Checked Out"), F("expectedReturnDate", ReportOperators.BeforeNow)];
            r.Chart = new ReportChart { Type = ReportChartTypes.Kpi };
        }),
        R("STD-014", "Open custody exceptions (count)", CustodyCategory, "custody-exceptions", "Number of unresolved exceptions.", r =>
        {
            r.Measures = [Count()];
            r.Filters = [In("status", "Open", "Acknowledged")];
            r.Chart = new ReportChart { Type = ReportChartTypes.Kpi };
        }),

        // ── Documents & signatures ───────────────────────────────────────────
        R("STD-015", "Documents expiring soon", PlatformCategory, "documents", "Documents that expire in the next N days.", r =>
        {
            r.Columns = Cols("code", "title", "category", "owner", "currentVersion", "expiresOn");
            r.Parameters = [P("days", "Next … days", ReportFieldTypes.Number, "30")];
            r.Filters = [F("expiresOn", ReportOperators.NextDays, parameter: "days")];
            r.Sort = [S("expiresOn")];
        }),
        R("STD-016", "Open signature requests", PlatformCategory, "signature-requests", "Signature requests still waiting, soonest due first.", r =>
        {
            r.Columns = Cols("number", "title", "reference", "status", "requestedBy", "requestedAt", "dueAt", "signers");
            r.Filters = [In("status", "Pending", "InProgress")];
            r.Sort = [S("dueAt")];
        }),
        R("STD-017", "Signature requests by status", PlatformCategory, "signature-requests", "Signature requests of a period, counted by status.", r =>
        {
            r.GroupBy = ["status"];
            r.Measures = [Count()];
            r.Parameters = Period(90);
            r.Filters = [F("requestedAt", ReportOperators.GreaterOrEqual, parameter: "from"), F("requestedAt", ReportOperators.LessOrEqual, parameter: "to")];
            r.Chart = new ReportChart { Type = ReportChartTypes.Pie };
        })
    ];

    private static DashboardWidget W(string key, string report, string? type, int x, int y, int w, int h, string? title = null, int maxRows = 0) =>
        new() { Key = key, ReportCode = report, Type = type, X = x, Y = y, W = w, H = h, Title = title, MaxRows = maxRows };

    public static IReadOnlyList<ReportDashboard> Dashboards() =>
    [
        new ReportDashboard
        {
            Code = "STD-DSH-001", Name = "Movement & Custody overview", Category = CustodyCategory, Kind = ReportKinds.Standard,
            Visibility = ReportVisibility.Shared, Owner = "System", Status = "Active", RefreshSeconds = 300,
            Description = "Assets in custody, overdue returns, exceptions and movements at a glance.",
            Widgets =
            [
                W("inCustody", "STD-012", ReportChartTypes.Kpi, 0, 0, 3, 2),
                W("overdue", "STD-013", ReportChartTypes.Kpi, 3, 0, 3, 2),
                W("exceptions", "STD-014", ReportChartTypes.Kpi, 6, 0, 3, 2),
                W("overdueCheckOuts", "STD-009", ReportChartTypes.Table, 9, 0, 3, 2, "Overdue check-outs", 5),
                W("byCustodian", "STD-003", null, 0, 2, 6, 4, "Top custodians", 10),
                W("perMonth", "STD-006", null, 6, 2, 6, 4),
                W("byStatus", "STD-005", null, 0, 6, 4, 4),
                W("exceptionTypes", "STD-011", null, 4, 6, 8, 4),
                W("overdueList", "STD-002", ReportChartTypes.Table, 0, 10, 12, 4, maxRows: 20)
            ]
        },
        new ReportDashboard
        {
            Code = "STD-DSH-002", Name = "Documents & signatures", Category = PlatformCategory, Kind = ReportKinds.Standard,
            Visibility = ReportVisibility.Shared, Owner = "System", Status = "Active", RefreshSeconds = 600,
            Description = "Documents about to expire and signature requests still open.",
            Widgets =
            [
                W("requestsByStatus", "STD-017", null, 0, 0, 4, 4),
                W("openRequests", "STD-016", ReportChartTypes.Table, 4, 0, 8, 4, maxRows: 10),
                W("expiring", "STD-015", ReportChartTypes.Table, 0, 4, 12, 4, maxRows: 20)
            ]
        }
    ];
}

/// <summary>Puts the standard reports and dashboards in the database at start-up (replacing older built-in copies).</summary>
public sealed class StandardReportingSeeder(IServiceScopeFactory scopes, ILogger<StandardReportingSeeder> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            using var scope = scopes.CreateScope();
            await SeedAsync(scope.ServiceProvider, stoppingToken);
        }
        catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
        {
            logger.LogWarning(exception, "Standard reports could not be put in the database; they are added at the next start.");
        }
    }

    public static async Task SeedAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        var reports = services.GetRequiredService<ReportDefinitionRepository>();
        var dashboards = services.GetRequiredService<ReportDashboardRepository>();
        var runner = services.GetRequiredService<ReportRunner>();
        var now = DateTime.UtcNow;
        foreach (var report in StandardReports.All())
        {
            runner.Plan(report); // a built-in report that doesn't check out is a bug; fail loudly here
            (report.CreatedAt, report.UpdatedAt, report.CreatedBy) = (now, now, "System");
            await reports.UpsertStandardAsync(report, cancellationToken);
        }

        foreach (var dashboard in StandardReports.Dashboards())
        {
            (dashboard.CreatedAt, dashboard.UpdatedAt, dashboard.CreatedBy) = (now, now, "System");
            await dashboards.UpsertStandardAsync(dashboard, cancellationToken);
        }
    }
}
