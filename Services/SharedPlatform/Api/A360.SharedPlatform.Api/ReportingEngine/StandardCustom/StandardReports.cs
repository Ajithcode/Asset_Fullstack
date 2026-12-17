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
        }),

        // ── Assets, Maintenance, Inspection, Inventory, People360, Alerts ─────
        R("STD-018", "Asset Register", "Assets", "assets", "Every registered asset with its classification, location, custodian and warranty.", r =>
        {
            r.Columns = Cols("assetTag", "assetName", "category", "assetType", "assetStatus", "site", "location", "assignedTo", "purchaseDate", "warrantyEnd");
            r.Parameters = [P("category", "Category", ReportFieldTypes.Text), P("site", "Site", ReportFieldTypes.Text),
                P("status", "Status", ReportFieldTypes.Text, null, "Active", "Inactive", "In Storage", "Under Maintenance", "In Repair", "Out of Service", "Lost", "Disposed")];
            r.Filters = [F("category", ReportOperators.Equal, parameter: "category"), F("site", ReportOperators.Equal, parameter: "site"),
                F("assetStatus", ReportOperators.Equal, parameter: "status")];
            r.Sort = [S("assetTag")];
            r.RowLimit = 10_000;
        }),
        R("STD-019", "Asset Utilization", "Assets", "assets", "Assets by lifecycle stage (In Use, Idle, Under Maintenance …).", r =>
        {
            r.GroupBy = ["lifecycleStage"];
            r.Measures = [Count()];
            r.Filters = [F("assetStatus", ReportOperators.NotEqual, "Disposed")];
            r.Sort = [S("count", true)];
            r.Chart = new ReportChart { Type = ReportChartTypes.Donut };
        }),
        R("STD-020", "Utilization by Location", "Assets", "assets", "Assets per site.", r =>
        {
            r.GroupBy = ["site"];
            r.Measures = [Count()];
            r.Filters = [F("assetStatus", ReportOperators.NotEqual, "Disposed")];
            r.Sort = [S("count", true)];
            r.RowLimit = 100;
            r.Chart = new ReportChart { Type = ReportChartTypes.Bar };
        }),
        R("STD-021", "Total assets", "Assets", "assets", "Number of registered assets (not disposed).", r =>
        {
            r.Measures = [Count()];
            r.Filters = [F("assetStatus", ReportOperators.NotEqual, "Disposed")];
            r.Chart = new ReportChart { Type = ReportChartTypes.Kpi };
        }),
        R("STD-022", "Available assets", "Assets", "assets", "Assets that can be used: not under maintenance, in repair, out of service, lost or disposed.", r =>
        {
            r.Measures = [Count()];
            r.Filters = [new ReportFilter { Field = "assetStatus", Operator = ReportOperators.NotIn, Values = ["Under Maintenance", "In Repair", "Out of Service", "Lost", "Disposed"] }];
            r.Chart = new ReportChart { Type = ReportChartTypes.Kpi };
        }),
        R("STD-023", "Warranties expiring soon", "Assets", "assets", "Assets whose warranty ends in the next N days.", r =>
        {
            r.Columns = Cols("assetTag", "assetName", "category", "site", "supplier", "warrantyEnd");
            r.Parameters = [P("days", "Next … days", ReportFieldTypes.Number, "90")];
            r.Filters = [F("warrantyEnd", ReportOperators.NextDays, parameter: "days")];
            r.Sort = [S("warrantyEnd")];
        }),
        R("STD-024", "Work Order Summary", "Maintenance", "work-orders", "Work orders raised in a period: type, priority, status and technician.", r =>
        {
            r.Columns = Cols("workOrderId", "title", "assetName", "workType", "priority", "status", "technician", "site", "dueDate", "completedAt");
            r.Parameters = [.. Period(30), P("status", "Status", ReportFieldTypes.Text, null, "Open", "Scheduled", "In Progress", "On Hold", "Completed", "Closed", "Cancelled")];
            r.Filters = [F("createdAt", ReportOperators.GreaterOrEqual, parameter: "from"), F("createdAt", ReportOperators.LessOrEqual, parameter: "to"),
                F("status", ReportOperators.Equal, parameter: "status")];
            r.Sort = [S("createdAt", true)];
            r.RowLimit = 10_000;
        }),
        R("STD-025", "Work Orders by Status", "Maintenance", "work-orders", "Work orders counted by status.", r =>
        {
            r.GroupBy = ["status"];
            r.Measures = [Count()];
            r.Filters = [F("status", ReportOperators.NotEqual, "Cancelled")];
            r.Sort = [S("count", true)];
            r.Chart = new ReportChart { Type = ReportChartTypes.Column };
        }),
        R("STD-026", "Open work orders", "Maintenance", "work-orders", "Work orders not completed, closed or cancelled.", r =>
        {
            r.Measures = [Count()];
            r.Filters = [In("status", "Open", "Scheduled", "In Progress", "On Hold")];
            r.Chart = new ReportChart { Type = ReportChartTypes.Kpi };
        }),
        R("STD-027", "Maintenance Compliance", "Maintenance", "work-orders", "Preventive work orders due in the last N days, by status: how much planned maintenance was done.", r =>
        {
            r.GroupBy = ["status"];
            r.Measures = [Count()];
            r.Parameters = [P("days", "Last … days", ReportFieldTypes.Number, "90")];
            r.Filters = [F("workType", ReportOperators.Equal, "Preventive"), F("dueDate", ReportOperators.LastDays, parameter: "days")];
            r.Sort = [S("count", true)];
            r.Chart = new ReportChart { Type = ReportChartTypes.Column };
        }),
        R("STD-028", "Overdue work orders", "Maintenance", "work-orders", "Open work orders past their due date.", r =>
        {
            r.Columns = Cols("workOrderId", "title", "assetName", "priority", "status", "technician", "site", "dueDate");
            r.Filters = [In("status", "Open", "Scheduled", "In Progress", "On Hold"), F("dueDate", ReportOperators.BeforeNow)];
            r.Sort = [S("dueDate")];
        }),
        R("STD-029", "Inspection Status", "Inspection", "inspections", "Inspections by status.", r =>
        {
            r.GroupBy = ["status"];
            r.Measures = [Count()];
            r.Sort = [S("count", true)];
            r.Chart = new ReportChart { Type = ReportChartTypes.Donut };
        }),
        R("STD-030", "Passed inspections", "Inspection", "inspections", "Number of inspections that passed.", r =>
        {
            r.Measures = [Count()];
            r.Filters = [F("result", ReportOperators.Equal, "Pass")];
            r.Chart = new ReportChart { Type = ReportChartTypes.Kpi };
        }),
        R("STD-031", "Inspections with a result", "Inspection", "inspections", "Number of inspections that passed or failed.", r =>
        {
            r.Measures = [Count()];
            r.Filters = [In("result", "Pass", "Fail")];
            r.Chart = new ReportChart { Type = ReportChartTypes.Kpi };
        }),
        R("STD-032", "Inventory Stock Status", "Inventory", "inventory-items", "Stock items with quantity on hand and reorder level, lowest stock first.", r =>
        {
            r.Columns = Cols("itemCode", "itemName", "category", "uom", "currentStock", "reorderLevel", "status");
            r.Parameters = [P("category", "Category", ReportFieldTypes.Text)];
            r.Filters = [F("category", ReportOperators.Equal, parameter: "category")];
            r.Sort = [S("currentStock")];
            r.RowLimit = 10_000;
        }),
        R("STD-033", "People Summary by Department", "People360", "employees",
            "Registered people per department. (Attendance isn't recorded in Asset360 yet, so this stands in for an attendance summary.)", r =>
        {
            r.GroupBy = ["department"];
            r.Measures = [Count()];
            r.Sort = [S("count", true)];
            r.Chart = new ReportChart { Type = ReportChartTypes.Donut };
        }),
        R("STD-034", "Registered people", "People360", "employees", "Number of registered people.", r =>
        {
            r.Measures = [Count()];
            r.Chart = new ReportChart { Type = ReportChartTypes.Kpi };
        }),
        R("STD-035", "Alerts by Category (Last 7 Days)", "Alerts", "alerts", "Alerts of the last seven days by the module that raised them.", r =>
        {
            r.GroupBy = ["category"];
            r.Measures = [Count()];
            r.Filters = [F("occurredAt", ReportOperators.LastDays, "7")];
            r.Sort = [S("count", true)];
            r.Chart = new ReportChart { Type = ReportChartTypes.Bar };
        })
    ];

    // ── KPIs, Widget Library and templates ───────────────────────────────────

    private static ReportKpi K(string code, string name, string module, string report, Action<ReportKpi>? build = null)
    {
        var kpi = new ReportKpi
        {
            Code = code, Name = name, Module = module, ReportCode = report, Measure = "count", Kind = ReportKinds.Standard, Visibility = ReportVisibility.Shared,
            Owner = "System", Status = "Active", TrendDays = 30
        };
        build?.Invoke(kpi);
        return kpi;
    }

    public static IReadOnlyList<ReportKpi> Kpis() =>
    [
        K("STD-KPI-001", "Total Assets", "Assets", "STD-021", k => (k.ShowAsCard, k.CardOrder) = (true, 1)),
        K("STD-KPI-002", "Registered People", "People360", "STD-034", k => (k.ShowAsCard, k.CardOrder) = (true, 2)),
        K("STD-KPI-003", "Open Work Orders", "Maintenance", "STD-026", k => (k.ShowAsCard, k.CardOrder) = (true, 3)),
        K("STD-KPI-004", "Asset Availability", "Assets", "STD-022", k =>
        {
            (k.OfReportCode, k.Format, k.Unit, k.Decimals, k.Target, k.Comparison, k.TolerancePercent) = ("STD-021", KpiFormats.Percent, "%", 1, 98, KpiComparisons.AtLeast, 2);
            k.Description = "Available assets as a share of all assets (not disposed)";
        }),
        K("STD-KPI-005", "Inspection Pass Rate", "Inspection", "STD-030", k =>
        {
            (k.OfReportCode, k.Format, k.Unit, k.Decimals, k.Target, k.Comparison) = ("STD-031", KpiFormats.Percent, "%", 1, 95, KpiComparisons.AtLeast);
            k.Description = "Passed inspections as a share of those with a result";
        }),
        K("STD-KPI-006", "Open Custody Exceptions", "Movement & Custody", "STD-014", k => (k.Target, k.Comparison) = (0, KpiComparisons.AtMost))
    ];

    private static LibraryWidget LW(string code, string name, string module, string type, string? report, int w, int h, Action<LibraryWidget>? build = null)
    {
        var widget = new LibraryWidget
        {
            Code = code, Name = name, Module = module, Type = type, ReportCode = report, W = w, H = h, Kind = ReportKinds.Standard, Visibility = ReportVisibility.Shared,
            Owner = "System", Status = "Active"
        };
        build?.Invoke(widget);
        return widget;
    }

    public static IReadOnlyList<LibraryWidget> Widgets() =>
    [
        LW("STD-WGT-001", "Asset Utilization", "Assets", ReportChartTypes.Donut, "STD-019", 4, 4, w => w.Description = "Assets by lifecycle stage"),
        LW("STD-WGT-002", "Work Orders by Status", "Maintenance", ReportChartTypes.Column, "STD-025", 4, 4),
        LW("STD-WGT-003", "People by Department", "People360", ReportChartTypes.Donut, "STD-033", 4, 4,
            w => w.Description = "Stands in for People Attendance (Today): attendance isn't recorded in Asset360 yet"),
        LW("STD-WGT-004", "Alerts by Category (Last 7 Days)", "Alerts", ReportChartTypes.Bar, "STD-035", 6, 4),
        LW("STD-WGT-005", "Key KPIs", "All Modules", ReportChartTypes.KpiTable, null, 6, 4, w => w.KpiCodes = ["STD-KPI-004", "STD-KPI-005", "STD-KPI-003", "STD-KPI-006"]),
        LW("STD-WGT-006", "Location Overview", "Assets", ReportChartTypes.Map, "STD-020", 12, 5, w => w.Description = "Assets per site, for a map"),
        LW("STD-WGT-007", "Total Assets", "Assets", ReportChartTypes.Kpi, "STD-021", 3, 2),
        LW("STD-WGT-008", "Open Work Orders", "Maintenance", ReportChartTypes.Kpi, "STD-026", 3, 2),
        LW("STD-WGT-009", "Overdue Work Orders", "Maintenance", ReportChartTypes.Table, "STD-028", 6, 4, w => w.MaxRows = 10)
    ];

    private static ReportTemplate T(string code, string name, string module, string source, string type, string description, Action<ReportTemplate> build)
    {
        var template = new ReportTemplate
        {
            Code = code, Name = name, Module = module, Source = source, ReportType = type, Description = description, Category = module, Kind = ReportKinds.Standard,
            Visibility = ReportVisibility.Shared, Owner = "System", Status = "Active", RowLimit = 1000
        };
        build(template);
        return template;
    }

    public static IReadOnlyList<ReportTemplate> Templates() =>
    [
        T("STD-TPL-001", "Asset list by site", "Assets", "assets", ReportTypes.Tabular, "A list of assets for one site; pick your columns.", t =>
        {
            t.Columns = Cols("assetTag", "assetName", "category", "assetStatus", "site", "location", "assignedTo");
            t.Parameters = [P("site", "Site", ReportFieldTypes.Text)];
            t.Filters = [F("site", ReportOperators.Equal, parameter: "site")];
            t.Sort = [S("assetTag")];
        }),
        T("STD-TPL-002", "Work orders per month", "Maintenance", "work-orders", ReportTypes.Analytical, "Work orders raised each month of the last year.", t =>
        {
            t.GroupBy = ["createdAt:month"];
            t.Measures = [Count()];
            t.Filters = [F("createdAt", ReportOperators.LastDays, "365")];
            t.Chart = new ReportChart { Type = ReportChartTypes.Line };
        }),
        T("STD-TPL-003", "Work order count by technician", "Maintenance", "work-orders", ReportTypes.Summary, "Open work orders per technician.", t =>
        {
            t.GroupBy = ["technician"];
            t.Measures = [Count()];
            t.Filters = [In("status", "Open", "Scheduled", "In Progress", "On Hold")];
            t.Sort = [S("count", true)];
        }),
        T("STD-TPL-004", "Inspection results by site", "Inspection", "inspections", ReportTypes.Analytical, "Passed and failed inspections per site.", t =>
        {
            t.GroupBy = ["site", "result"];
            t.Measures = [Count()];
            t.Filters = [In("result", "Pass", "Fail")];
            t.Chart = new ReportChart { Type = ReportChartTypes.Column, X = "site" };
        })
    ];

    private static DashboardWidget W(string key, string report, string? type, int x, int y, int w, int h, string? title = null, int maxRows = 0, string? library = null) =>
        new() { Key = key, ReportCode = report, Type = type, X = x, Y = y, W = w, H = h, Title = title, MaxRows = maxRows, LibraryCode = library };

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
        },
        new ReportDashboard
        {
            Code = "STD-DSH-003", Name = "Operations overview", Category = "All Modules", Module = "All Modules", Kind = ReportKinds.Standard,
            Visibility = ReportVisibility.Shared, Owner = "System", Status = "Active", RefreshSeconds = 300,
            Description = "Asset utilization, work orders, people, alerts, key KPIs and assets by location.",
            Widgets =
            [
                W("assetUtilization", "STD-019", ReportChartTypes.Donut, 0, 0, 4, 4, "Asset Utilization", library: "STD-WGT-001"),
                W("workOrdersByStatus", "STD-025", ReportChartTypes.Column, 4, 0, 4, 4, "Work Orders by Status", library: "STD-WGT-002"),
                W("peopleByDepartment", "STD-033", ReportChartTypes.Donut, 8, 0, 4, 4, "People by Department", library: "STD-WGT-003"),
                W("alertsByCategory", "STD-035", ReportChartTypes.Bar, 0, 4, 6, 4, "Alerts by Category (Last 7 Days)", library: "STD-WGT-004"),
                new DashboardWidget
                {
                    Key = "keyKpis", Title = "Key KPIs", Type = ReportChartTypes.KpiTable, LibraryCode = "STD-WGT-005", X = 6, Y = 4, W = 6, H = 4,
                    KpiCodes = ["STD-KPI-004", "STD-KPI-005", "STD-KPI-003", "STD-KPI-006"]
                },
                W("locationOverview", "STD-020", ReportChartTypes.Map, 0, 8, 12, 5, "Location Overview", library: "STD-WGT-006")
            ]
        }
    ];
}

/// <summary>Puts the standard reports, templates, KPIs, library widgets and dashboards in the database at start-up (replacing older built-in copies).</summary>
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

        var templates = services.GetRequiredService<ReportTemplateRepository>();
        foreach (var template in StandardReports.Templates())
        {
            runner.Plan(ReportTemplateService.Definition(template));
            var existing = await templates.GetByCodeAsync(template.Code, new CatalogViewer(null, []), cancellationToken);
            template.UseCount = existing?.UseCount ?? 0;   // keep how often people used it
            (template.CreatedAt, template.UpdatedAt, template.CreatedBy) = (now, now, "System");
            await templates.UpsertStandardAsync(template, cancellationToken);
        }

        var kpis = services.GetRequiredService<ReportKpiRepository>();
        foreach (var kpi in StandardReports.Kpis())
        {
            (kpi.CreatedAt, kpi.UpdatedAt, kpi.CreatedBy) = (now, now, "System");
            await kpis.UpsertStandardAsync(kpi, cancellationToken);
        }

        var widgets = services.GetRequiredService<LibraryWidgetRepository>();
        foreach (var widget in StandardReports.Widgets())
        {
            (widget.CreatedAt, widget.UpdatedAt, widget.CreatedBy) = (now, now, "System");
            await widgets.UpsertStandardAsync(widget, cancellationToken);
        }

        foreach (var dashboard in StandardReports.Dashboards())
        {
            (dashboard.CreatedAt, dashboard.UpdatedAt, dashboard.CreatedBy) = (now, now, "System");
            await dashboards.UpsertStandardAsync(dashboard, cancellationToken);
        }
    }
}
