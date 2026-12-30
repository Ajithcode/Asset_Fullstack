using static A360.Financial.Api.Registers.FieldType;

namespace A360.Financial.Api.Registers;

public static class RegisterCatalog
{
    public const string AccumulatedDepreciation = "accumulated-depreciation";
    public const string AcquisitionCost = "acquisition-cost";
    public const string Budget = "budget-capex-planning";
    public const string InstallationCost = "installation-cost";
    public const string Capitalization = "capitalization";
    public const string NetBookValue = "net-book-value";
    public const string MaintenanceCost = "maintenance-cost";
    public const string SparePartsCosts = "spare-parts-costs";
    public const string LaborCost = "labor-cost";
    public const string EnergyCost = "energy-cost";
    public const string DowntimeCost = "downtime-cost";
    public const string DisposalValue = "disposal-value";
    public const string Tco = "total-cost-of-ownership";
    public const string DepreciationMethod = "depreciation-method";
    public const string ReplacementPlanning = "replacement-planning";
    public const string Revaluation = "revaluation";
    public const string Impairment = "impairment";
    public const string DisposalGainLoss = "disposal-gain-loss";

    // Behind the screens: the single entries that Spare Parts, Energy and Budget add up.
    public const string PartConsumptions = "part-consumptions";
    public const string EnergyReadings = "energy-readings";
    public const string OpexBudgets = "opex-budgets";

    /// <summary>The Financial Reports page has no table of its own.</summary>
    public const string Reports = "financial-reports";

    private static readonly string[] AssetStatuses = ["In Use", "Under Maint.", "Disposed"];
    private static readonly string[] ReviewStatuses = ["Draft", "In Review", "Approved", "Rejected"];
    private static readonly string[] WorkStatuses = ["Completed", "In Progress", "Pending"];

    private static readonly Field AssetId = new("assetId", "Asset ID", Required: true);
    private static readonly Field AssetName = new("assetName", "Asset Name", AssetOwned: true);
    private static readonly Field Category = new("category", "Category", AssetOwned: true);
    private static readonly Field Location = new("location", "Location", AssetOwned: true);
    private static readonly Field Department = new("department", "Department", AssetOwned: true);
    private static readonly Field AssetStatus = new("status", "Status", Options: AssetStatuses, AssetOwned: true);
    private static readonly Field Period = new("period", "Period", Computed: true);

    private static readonly Field[] BookFields =
    [
        AssetId, AssetName, Category, Location, Department,
        new("capitalizedCost", "Capitalized Cost", Money, Computed: true), new("accumDep", "Accum. Depreciation", Money, Required: true),
        new("revaluation", "Revaluation", Money, Computed: true), new("impairment", "Impairment Loss", Money, Computed: true),
        new("nbv", "Net Book Value", Money, Computed: true), new("pctDep", "% Depreciated", Percent, Computed: true), new("nbvPct", "NBV %", Percent, Computed: true),
        AssetStatus, new("method", "Depreciation Method", Computed: true), new("usefulLife", "Useful Life (Years)", Number, Computed: true),
        new("startDate", "Depreciation Start", Date, Computed: true), new("asOf", "Opening Balance Date", Date), new("basis", "Basis", Computed: true)
    ];

    public static readonly IReadOnlyList<RegisterDefinition> All =
    [
        new(AccumulatedDepreciation, "Accumulated Depreciation", "assetId", BookFields)
        {
            AssetField = "assetId", AssetRequired = true,
            AddRefusal = "Every asset with a purchase cost is listed already; edit its row to record an opening balance.",
            RemoveRefusal = "Depreciation is calculated from the asset; it can't be deleted."
        },
        new(NetBookValue, "Net Book Value", "assetId", BookFields)
        {
            AssetField = "assetId", AssetRequired = true, EditsTo = AccumulatedDepreciation,
            AddRefusal = "Every asset with a purchase cost is listed already; edit its row to record an opening balance.",
            RemoveRefusal = "The net book value is calculated from the asset; it can't be deleted."
        },
        new(AcquisitionCost, "Acquisition Cost", "assetId",
        [
            AssetId, AssetName, Category, new("poNo", "PO No.", Required: true), new("acquisitionDate", "Acquisition Date", Date, Required: true),
            new("cost", "Acquisition Cost", Money, Required: true), new("status", "Status", Options: ["Capitalized", "In Review", "Pending"]),
            new("vendor", "Vendor"), new("invoiceNo", "Invoice No."), Period,
            // Parts of the cost; the base price is what is left of it.
            new("deliveryCost", "Delivery & Transportation", Money), new("commissioningCost", "Installation & Commissioning", Money),
            new("otherCharges", "Other Charges (Testing, Training)", Money), new("basePrice", "Base Purchase Price", Money, Computed: true),
            new("usefulLife", "Useful Life (Years)", Number, Computed: true), new("method", "Depreciation Method", Computed: true),
            new("residualValue", "Residual Value", Money, Computed: true), new("residualPercent", "Residual Value (%)", Percent, Computed: true),
            new("purchaseCurrency", "Purchase Currency", Computed: true), new("exchangeRate", "Exchange Rate", Number, Computed: true)
        ])
        { AssetField = "assetId", AssetRequired = true, DateField = "acquisitionDate", Defaults = new Dictionary<string, object?> { ["status"] = "In Review" } },
        new(InstallationCost, "Installation Cost", "installationId",
        [
            new("installationId", "Installation ID"), new("asset", "Asset ID / Name", Required: true), new("site", "Site / Location", Required: true),
            new("installationType", "Installation Type", Options: ["Installation", "Installation & Commissioning", "Installation & Testing"]),
            new("vendor", "Vendor / Team", Required: true), new("cost", "Install Cost", Money, Required: true), new("startDate", "Start Date", Date, Required: true),
            new("endDate", "End Date", Date), new("status", "Status", Options: ["Completed", "In Progress", "Delayed", "Scheduled"]), new("category", "Asset Category"),
            new("workOrder", "Work Order"), new("project", "Project"), new("invoice", "Vendor Invoice"),
            new("sitePreparation", "Site Preparation", Money), new("laborComponent", "Installation (Labor)", Money), new("testing", "Commissioning & Testing", Money),
            new("misc", "Misc.", Money), Period, new("durationDays", "Duration (Days)", Int, Computed: true)
        ])
        {
            AssetField = "asset", DateField = "startDate", KeyPrefix = "INS",
            Defaults = new Dictionary<string, object?> { ["installationType"] = "Installation", ["status"] = "Scheduled" }
        },
        new(Capitalization, "Capitalized Cost", "assetId",
        [
            AssetId, AssetName, Category, new("acquisition", "Acquisition Cost", Money, Required: true), new("installation", "Installation Cost", Money),
            new("other", "Other Cost", Money), new("capitalized", "Capitalized Cost", Money, Computed: true), new("capDate", "Capitalization Date", Date, Required: true),
            new("status", "Status", Options: ["Capitalized", "Pending"]), Location, new("poNo", "PO No."), new("insNo", "Installation ID"),
            new("usefulLife", "Useful Life (Years)", Number, Min: 0.1m, Max: 200), Period, new("assetClass", "Asset Class", Computed: true),
            new("glAccount", "GL Account", Computed: true), new("method", "Depreciation Method", Computed: true)
        ])
        {
            AssetField = "assetId", AssetRequired = true, DateField = "capDate",
            Defaults = new Dictionary<string, object?> { ["status"] = "Pending", ["installation"] = 0m, ["other"] = 0m }
        },
        new(MaintenanceCost, "Maintenance Cost", "workOrder",
        [
            new("workOrder", "Work Order"), new("assetId", "Asset ID"), new("assetName", "Asset Name", Required: true), new("category", "Category"),
            new("maintenanceType", "Maintenance Type", Options: ["Preventive", "Corrective", "Condition-based"]), new("cost", "Cost", Money, Required: true),
            new("vendor", "Vendor / Team", Required: true), new("date", "Date", Date, Required: true), new("status", "Status", Options: WorkStatuses)
        ])
        {
            AssetField = "assetId", DateField = "date", KeyPrefix = "MC",
            Defaults = new Dictionary<string, object?> { ["maintenanceType"] = "Preventive", ["status"] = "In Progress" }
        },
        new(SparePartsCosts, "Spare Parts Costs", "partNo",
        [
            new("partNo", "Part No.", Required: true), new("partName", "Part Name", Required: true), new("category", "Category"), new("unitCost", "Unit Cost", Money, Required: true),
            new("qtyConsumed", "Qty Consumed", Number, Required: true), new("totalCost", "Total Cost", Money, Computed: true), new("onHand", "On Hand", Number),
            new("reorderLevel", "Reorder Level", Number), new("status", "Status"), new("assetCategory", "Asset Category"), new("preferredVendor", "Preferred Vendor"),
            new("leadTime", "Lead Time"), new("stockValue", "Stock Value", Money, Computed: true)
        ])
        {
            AddsTo = PartConsumptions, EditRefusal = "These totals come from the single consumptions and from Inventory; change the consumption instead.",
            RemoveRefusal = "These totals come from the single consumptions and from Inventory; delete the consumption instead."
        },
        new(PartConsumptions, "Spare Parts Consumption", "consumptionId",
        [
            new("consumptionId", "Consumption"), new("date", "Date", Date, Required: true), new("workOrder", "Work Order"), new("assetId", "Asset ID"),
            new("assetName", "Asset Name"), new("assetCategory", "Asset Category"), new("partNo", "Part No.", Required: true), new("partName", "Part Name", Required: true),
            new("category", "Category"), new("qtyConsumed", "Qty Consumed", Number, Required: true, Min: -1_000_000_000), new("unitCost", "Unit Cost", Money, Required: true),
            new("totalCost", "Total Cost", Money, Computed: true)
        ])
        { AssetField = "assetId", DateField = "date", KeyPrefix = "PC" },
        new(LaborCost, "Labor Cost", "workOrder",
        [
            new("workOrder", "Work Order No."), new("assetName", "Asset Name", Required: true), new("laborType", "Labor Type", Options: ["Internal", "External"]),
            new("technician", "Technician / Team", Required: true), new("hours", "Hours", Number, Required: true), new("laborRate", "Labor Rate", Money, Required: true),
            new("laborCost", "Labor Cost", Money, Computed: true), new("status", "Status", Options: WorkStatuses), new("date", "Date", Date),
            new("maintenanceType", "Maintenance Type"), new("category", "Category", Computed: true)
        ])
        {
            AssetField = "assetName", DateField = "date", KeyPrefix = "LB",
            Defaults = new Dictionary<string, object?> { ["laborType"] = "Internal", ["status"] = "In Progress" }
        },
        new(EnergyCost, "Energy Cost", "assetId",
        [
            AssetId, AssetName, Category, new("energySource", "Energy Source"), new("consumption", "Consumption (kWh / L)", Number, Required: true),
            new("unitCost", "Unit Cost", Money), new("energyCost", "Energy Cost", Money, Computed: true), new("vsLastYear", "vs. Last Year", Percent, Computed: true),
            AssetStatus, Location, new("meterId", "Meter ID"), new("unit", "Unit", Computed: true)
        ])
        {
            AssetField = "assetId", AssetRequired = true, AddsTo = EnergyReadings,
            EditRefusal = "These totals come from the single readings; change the reading instead.",
            RemoveRefusal = "These totals come from the single readings; delete the reading instead."
        },
        new(EnergyReadings, "Energy Readings", "readingId",
        [
            new("readingId", "Reading"), AssetId, AssetName, Category, new("date", "Date", Date, Required: true),
            new("energySource", "Energy Source", Options: ["Electricity", "Diesel", "Natural Gas", "Solar"]), new("consumption", "Consumption (kWh / L)", Number, Required: true),
            new("unitCost", "Unit Cost", Money), new("energyCost", "Energy Cost", Money, Computed: true), new("meterId", "Meter ID"), Location
        ])
        {
            AssetField = "assetId", AssetRequired = true, DateField = "date", KeyPrefix = "ER",
            Defaults = new Dictionary<string, object?> { ["energySource"] = "Electricity" }
        },
        new(DowntimeCost, "Downtime Cost", "eventId",
        [
            new("eventId", "Event ID"), new("assetId", "Asset ID"), new("assetName", "Asset Name", Required: true), new("category", "Category"),
            new("cause", "Downtime Cause"), new("startTime", "Start Time", FieldType.DateTime, Required: true), new("endTime", "End Time", FieldType.DateTime),
            new("downtime", "Downtime (hrs)", Number, Computed: true), new("costPerHour", "Cost per Hour", Money), new("downtimeCost", "Downtime Cost", Money, Computed: true),
            new("status", "Status", Options: ["Closed", "Open"]), new("location", "Location")
        ])
        { AssetField = "assetId", DateField = "startTime", KeyPrefix = "DT" },
        new(DisposalValue, "Disposal Value", "assetId",
        [
            AssetId, AssetName, Category, new("disposalType", "Disposal Type", Options: ["Sale", "Scrap", "Trade-in"]),
            new("disposalDate", "Disposal Date", Date, Required: true), new("bookValue", "Book Value", Money, Required: true),
            new("disposalValue", "Disposal Value", Money, Required: true), new("gainLoss", "Gain / (Loss)", Money, Computed: true),
            new("status", "Status", Options: ["Completed", "Pending", "In Progress"]), new("disposalCost", "Cost of Disposal", Money), new("requestNo", "Disposal Request", Computed: true)
        ])
        {
            AssetField = "assetId", AssetRequired = true, DateField = "disposalDate",
            Defaults = new Dictionary<string, object?> { ["disposalType"] = "Sale", ["status"] = "Pending" }
        },
        new(DisposalGainLoss, "Disposal (Gain/Loss)", "assetId",
        [
            AssetId, AssetName, Category, new("disposalType", "Disposal Type", Computed: true), new("disposalDate", "Disposal Date", Date, Computed: true),
            new("originalCost", "Original Cost", Money, Computed: true), new("accumDep", "Accum. Depreciation", Money, Computed: true),
            new("revaluation", "Revaluation", Money, Computed: true), new("impairment", "Impairment Loss", Money, Computed: true),
            new("bookValue", "Book Value", Money, Computed: true), new("disposalValue", "Disposal Value", Money, Computed: true),
            new("gainLoss", "Gain / (Loss)", Money, Computed: true), new("disposalCost", "Cost of Disposal", Money, Computed: true),
            new("netGainLoss", "Net Gain / (Loss)", Money, Computed: true), new("result", "Result", Computed: true),
            new("reserve", "Revaluation Reserve Released", Money, Computed: true), new("status", "Status", Computed: true), new("requestNo", "Disposal Request", Computed: true)
        ])
        {
            AssetField = "assetId", AssetRequired = true, DateField = "disposalDate", AddsTo = DisposalValue, EditsTo = DisposalValue,
            RemoveRefusal = "The gain or loss is calculated from the disposal; delete the disposal on Disposal Value instead."
        },
        new(Revaluation, "Revaluation", "revaluationId",
        [
            new("revaluationId", "Revaluation ID"), AssetId, AssetName, Category, Location, new("date", "Valuation Date", Date, Required: true),
            new("carryingAmount", "Carrying Amount", Money, Computed: true), new("fairValue", "Fair Value", Money, Required: true),
            new("surplus", "Surplus / (Deficit)", Money, Computed: true), new("changePct", "Change %", Percent, Computed: true),
            new("reserveEffect", "Revaluation Reserve", Money, Computed: true), new("profitLoss", "Profit / (Loss)", Money, Computed: true),
            new("remainingLife", "Remaining Useful Life (Years)", Number, Min: 0.1m, Max: 200),
            new("valuationMethod", "Valuation Method", Options: ["Market Value", "Income Approach", "Depreciated Replacement Cost"]), new("valuer", "Valuer", Required: true),
            new("reason", "Reason"), new("status", "Status", Options: ReviewStatuses), new("decidedBy", "Decided By", Computed: true), new("decidedOn", "Decided On", Date, Computed: true)
        ])
        {
            AssetField = "assetId", AssetRequired = true, DateField = "date", KeyPrefix = "RV", DecisionStatuses = ["Approved", "Rejected"],
            Defaults = new Dictionary<string, object?> { ["valuationMethod"] = "Market Value", ["status"] = "Draft" }
        },
        new(Impairment, "Impairment", "impairmentId",
        [
            new("impairmentId", "Impairment ID"), AssetId, AssetName, Category, Location, new("date", "Test Date", Date, Required: true),
            new("carryingAmount", "Carrying Amount", Money, Computed: true), new("fairValueLessCosts", "Fair Value less Costs of Disposal", Money), new("valueInUse", "Value in Use", Money),
            new("recoverableAmount", "Recoverable Amount", Money, Computed: true), new("loss", "Impairment Loss", Money, Computed: true),
            new("reserveEffect", "Revaluation Reserve", Money, Computed: true), new("profitLoss", "Profit / (Loss)", Money, Computed: true),
            new("remainingLife", "Remaining Useful Life (Years)", Number, Min: 0.1m, Max: 200),
            new("indicator", "Indicator", Required: true, Options: ["Physical Damage", "Obsolescence", "Market Decline", "Underperformance", "Change in Use", "Legal / Regulatory", "Annual Test", "Other"]),
            new("reason", "Reason"), new("status", "Status", Options: ReviewStatuses), new("decidedBy", "Decided By", Computed: true), new("decidedOn", "Decided On", Date, Computed: true)
        ])
        {
            AssetField = "assetId", AssetRequired = true, DateField = "date", KeyPrefix = "IM", DecisionStatuses = ["Approved", "Rejected"],
            Defaults = new Dictionary<string, object?> { ["status"] = "Draft" }
        },
        new(Tco, "Total Cost of Ownership", "assetId",
        [
            AssetId, AssetName, Category, new("tco", "TCO", Money, Computed: true), new("capex", "Acquisition (Capex)", Money, Computed: true),
            new("maintenance", "Other Maintenance", Money, Computed: true), new("parts", "Spare Parts", Money, Computed: true), new("labor", "Labor", Money, Computed: true),
            new("energy", "Energy", Money, Computed: true), new("downtime", "Downtime", Money, Computed: true)
        ])
        {
            AssetField = "assetId",
            AddRefusal = "TCO is calculated from the acquisition, maintenance, parts, labor, energy and downtime costs; enter the cost there.",
            EditRefusal = "TCO is calculated from the acquisition, maintenance, parts, labor, energy and downtime costs; change the cost there.",
            RemoveRefusal = "TCO is calculated from the other costs; it can't be deleted."
        },
        new(DepreciationMethod, "Depreciation Method", "name",
        [
            new("name", "Method Name", Required: true), new("type", "Method Type", Options: ["Straight Line", "Reducing Balance", "Accelerated", "Usage Based"]),
            new("description", "Description", Required: true), new("status", "Status", Options: ["Active", "Inactive"]), new("basis", "Calculation Basis"),
            new("applicability", "Applicability"), new("defaultLife", "Default Useful Life"), new("residual", "Residual Value (%)", Percent, Max: 100),
            new("proration", "Proration", Options: ["Yes (by days)", "Yes (by months)", "No"]), new("assets", "Assets", Int, Computed: true)
        ])
        {
            Defaults = new Dictionary<string, object?>
            {
                ["type"] = "Straight Line", ["status"] = "Active", ["applicability"] = "All Depreciable Assets", ["defaultLife"] = "As per Asset Type", ["proration"] = "Yes (by days)"
            },
            Shared = true
        },
        new(ReplacementPlanning, "Replacement Planning", "assetId",
        [
            AssetId, AssetName, Category, new("age", "Age (Years)", Int), new("condition", "Condition", Options: ["Poor", "Fair", "Good", "Excellent"]),
            new("replacementYear", "Replacement Year"), new("estCost", "Est. Cost", Money, Required: true), new("priority", "Priority", Options: ["High", "Medium", "Low"])
        ])
        { AssetField = "assetId", AssetRequired = true, Defaults = new Dictionary<string, object?> { ["priority"] = "Medium" } },
        new(Budget, "CAPEX Plan", "project",
        [
            new("project", "Investment / Project", Required: true), new("category", "Asset Category", Required: true), new("plannedDate", "Planned Date"),
            new("budget", "Budget", Money, Required: true), new("status", "Status", Options: ["Approved", "In Planning", "Draft", "Rejected"])
        ])
        { DecisionStatuses = ["Approved", "Rejected"], Defaults = new Dictionary<string, object?> { ["status"] = "Draft" } },
        new(OpexBudgets, "OPEX Budgets", "budgetId",
        [
            new("budgetId", "Budget"), new("category", "Asset Category", Required: true), new("year", "Year", Int, Required: true, Min: 2000, Max: 2200),
            new("amount", "Amount", Money, Required: true), new("notes", "Notes")
        ])
        { KeyPrefix = "OB" }
    ];

    private static readonly Dictionary<string, RegisterDefinition> BySlug = All.ToDictionary(d => d.Slug, StringComparer.OrdinalIgnoreCase);

    public static RegisterDefinition? Find(string? slug) => slug is null ? null : BySlug.GetValueOrDefault(slug);

    public static RegisterDefinition Get(string slug) => BySlug[slug];
}
