using A360.Security;
using MongoDB.Bson;

namespace A360.SharedPlatform.Api.ReportingEngine.Shared;

/// <summary>A field people may show, filter, group and total: its key in reports, its path in the stored document.</summary>
public sealed record SourceField(string Key, string Path, string Label, string Type, bool Groupable = true, IReadOnlyList<string>? Values = null)
{
    /// <summary>Lists (one value per asset of a movement …): filterable and shown, not grouped or totalled.</summary>
    public bool IsList { get; init; }
}

/// <summary>
/// A data source: one collection of a module, the fields reports may use, and who may read it (the module's
/// "view" permission, "export" to take data out). Only registered sources and fields reach the database.
/// </summary>
public sealed record ReportSource(
    string Key,
    string Name,
    string Module,
    string Collection,
    string Description,
    IReadOnlyList<SourceField> Fields,
    string DefaultSort,
    IReadOnlyList<string>? SiteFields = null)
{
    /// <summary>The module shown in the report library ("Inventory", "People360"); <see cref="Module"/> (the permission module) when null.</summary>
    public string? Area { get; init; }

    public string Library => Area ?? Module;

    /// <summary>The date field a Date Range applies to (exports, schedules); none when null.</summary>
    public string? DateField { get; init; }

    /// <summary>Extra row condition for the caller (e.g. restricted documents); null for none.</summary>
    public Func<PlatformCaller, BsonDocument?>? RowFilter { get; init; }

    public SourceField? Field(string? key) =>
        key is null ? null : Fields.FirstOrDefault(f => f.Key.Equals(key.Trim(), StringComparison.OrdinalIgnoreCase));

    public bool CanView(PlatformCaller caller) => Allows(caller, A360Actions.View);

    public bool CanExport(PlatformCaller caller, bool required) => !required || Allows(caller, ReportActions.Export);

    private bool Allows(PlatformCaller caller, string action) =>
        caller.Actor.FullAccess
        || (Module == PlatformAccess.PermissionModule ? caller.Allows(action) : caller.Access?.Allows(Module, action) == true);
}

/// <summary>The data sources of every module the Reporting Engine reads.</summary>
public static class ReportSources
{
    public const string MovementCustody = "Movement & Custody";

    private static SourceField Text(string key, string path, string label, params string[] values) =>
        new(key, path, label, ReportFieldTypes.Text, true, values.Length == 0 ? null : values);

    private static SourceField Date(string key, string path, string label) => new(key, path, label, ReportFieldTypes.Date);

    private static SourceField Number(string key, string path, string label) => new(key, path, label, ReportFieldTypes.Number);

    private static SourceField Flag(string key, string path, string label) => new(key, path, label, ReportFieldTypes.Boolean);

    private static SourceField List(string key, string path, string label) => new(key, path, label, ReportFieldTypes.Text, false) { IsList = true };

    private static readonly SourceField[] Audit =
    [
        Date("createdAt", "created_at", "Created at"), Text("createdBy", "created_by", "Created by"), Date("updatedAt", "updated_at", "Updated at")
    ];

    public static readonly ReportSource CustodyRecords = new(
        "custody-records", "Custody records", MovementCustody, "custody_records",
        "Who holds which asset: custody check-outs, hand-overs and returns.",
        [
            Text("custodyNumber", "custody_number", "Custody no."), Text("assetId", "asset_id", "Asset id"), Text("assetTag", "asset_tag", "Asset tag"),
            Text("assetName", "asset_name", "Asset"), Text("status", "status", "Status", "Checked Out", "Returned", "Handed Over", "Released"),
            Text("custodyType", "custody_type", "Custody type"), Text("custodianType", "custodian.custodian_type", "Custodian type"),
            Text("custodianCode", "custodian.custodian_code", "Custodian code"), Text("custodianName", "custodian.custodian_name", "Custodian"),
            Text("department", "custodian.department_name", "Department"), Text("designation", "custodian.designation", "Designation"),
            Text("businessUnit", "custodian.business_unit", "Business unit"), Text("purpose", "purpose", "Purpose"),
            Text("checkedOutBy", "checked_out_by", "Checked out by"), Date("checkedOutAt", "checked_out_at", "Checked out at"),
            Date("expectedReturnDate", "expected_return_date", "Expected return"), Text("conditionOut", "condition_out", "Condition out"),
            Flag("acknowledged", "acknowledged", "Acknowledged"), Date("acknowledgedAt", "acknowledged_at", "Acknowledged at"),
            Text("returnedTo", "returned_to", "Returned to"), Date("returnedAt", "returned_at", "Returned at"), Text("conditionIn", "condition_in", "Condition in"),
            Text("checkOutNumber", "check_out_number", "Check-out no."), Text("releaseReason", "release_reason", "Release reason"), .. Audit
        ],
        "checked_out_at") { DateField = "checkedOutAt" };

    public static readonly ReportSource AssetMovements = new(
        "asset-movements", "Asset movements", MovementCustody, "asset_movements",
        "Movement requests between locations: approval, dispatch, transit and receipt.",
        [
            Text("movementNumber", "movement_number", "Movement no."), Text("title", "title", "Title"), Text("movementType", "movement_type", "Movement type"),
            Text("status", "status", "Status", "Draft", "Requested", "Approved", "Rejected", "In Transit", "Received", "Cancelled"),
            Text("priority", "priority", "Priority"), Text("reason", "reason", "Reason"), Text("requestedBy", "requested_by_name", "Requested by"),
            Date("requestedAt", "requested_at", "Requested at"), Date("requiredBy", "required_by", "Required by"), Date("scheduledDate", "scheduled_date", "Scheduled"),
            Text("businessUnit", "business_unit.name", "Business unit"),
            Text("fromSiteId", "from_location.site_id", "From site id"), Text("fromSite", "from_location.site_name", "From site"),
            Text("fromLocation", "from_location.location_path", "From location"),
            Text("toSiteId", "to_location.site_id", "To site id"), Text("toSite", "to_location.site_name", "To site"),
            Text("toLocation", "to_location.location_path", "To location"),
            Text("approvedBy", "approved_by", "Approved by"), Date("approvedAt", "approved_at", "Approved at"), Date("dispatchedAt", "dispatched_at", "Dispatched at"),
            Text("carrier", "carrier", "Carrier"), Text("trackingReference", "tracking_reference", "Tracking ref."), Date("receivedAt", "received_at", "Received at"),
            Text("receivedCondition", "received_condition", "Received condition"),
            List("assetTags", "assets.asset_tag", "Asset tags"), List("assetNames", "assets.asset_name", "Assets"), .. Audit
        ],
        "requested_at",
        ["from_location.site_id", "to_location.site_id"]) { DateField = "requestedAt" };

    public static readonly ReportSource AssetCheckOuts = new(
        "asset-check-outs", "Asset check-outs", MovementCustody, "asset_check_outs",
        "Assets checked out and in: to whom, where, and when they are due back.",
        [
            Text("transactionNumber", "transaction_number", "Transaction no."), Text("assetCode", "asset_code", "Asset code"), Text("assetTag", "asset_tag", "Asset tag"),
            Text("assetName", "asset_name", "Asset"), Text("status", "status", "Status", "Checked-Out", "Checked-In"),
            Text("checkedOutTo", "checked_out_to.custodian_name", "Checked out to"), Text("checkedOutToType", "checked_out_to.custodian_type", "Holder type"),
            Text("department", "checked_out_to.department_name", "Department"), Text("purpose", "purpose", "Purpose"),
            Text("location", "check_out_location.name", "Location"), Text("checkedOutBy", "checked_out_by", "Checked out by"),
            Date("checkedOutAt", "checked_out_at", "Checked out at"), Date("expectedReturnAt", "expected_return_at", "Due back"),
            Text("conditionOut", "condition_out", "Condition out"), Text("checkedInBy", "checked_in_by", "Checked in by"),
            Date("checkedInAt", "checked_in_at", "Checked in at"), Text("conditionIn", "condition_in", "Condition in"),
            Text("reservationNumber", "reservation_number", "Reservation no."), .. Audit
        ],
        "checked_out_at") { DateField = "checkedOutAt" };

    public static readonly ReportSource CustodyExceptions = new(
        "custody-exceptions", "Custody exceptions", MovementCustody, "movement_custody_exceptions",
        "Unauthorised exits, geofence breaches, lost locations and missing assets.",
        [
            Text("exceptionNumber", "exception_number", "Exception no."),
            Text("exceptionType", "exception_type", "Type", "Unauthorized Exit", "Geofence Breach", "Location Lost", "Missing Asset"),
            Text("severity", "severity", "Severity", "Low", "Medium", "High", "Critical"), Text("status", "status", "Status", "Open", "Acknowledged", "Resolved"),
            Text("title", "title", "Title"), Text("assetCode", "asset_code", "Asset code"), Text("assetName", "asset_name", "Asset"),
            Text("sourceModule", "source_module", "Raised by"), Text("sourceReference", "source_reference", "Source ref."), Text("location", "location", "Location"),
            Date("detectedAt", "detected_at", "Detected at"), Date("lastDetectedAt", "last_detected_at", "Last detected"),
            Number("occurrences", "occurrences", "Occurrences"), Flag("active", "active", "Active"),
            Text("acknowledgedBy", "acknowledged_by", "Acknowledged by"), Date("acknowledgedAt", "acknowledged_at", "Acknowledged at"),
            Text("resolvedBy", "resolved_by", "Resolved by"), Date("resolvedAt", "resolved_at", "Resolved at"), Text("resolution", "resolution", "Resolution"), .. Audit
        ],
        "detected_at") { DateField = "detectedAt" };

    public static readonly ReportSource Documents = new(
        "documents", "Documents", PlatformAccess.PermissionModule, "platform_documents",
        "Document Engine documents (restricted ones only for people with access).",
        [
            Text("code", "code", "Document no."), Text("title", "title", "Title"), Text("category", "category", "Category"), List("tags", "tags", "Tags"),
            Text("status", "status", "Status"), Text("visibility", "visibility", "Visibility", "Everyone", "Restricted"), Text("owner", "owner", "Owner"),
            Number("currentVersion", "current_version", "Version"), Text("fileName", "file_name", "File"), Text("extension", "extension", "Type"),
            Number("size", "size", "Size (bytes)"), Number("linkCount", "link_count", "Linked records"), Date("expiresOn", "expires_on", "Expires on"),
            Text("checkedOutBy", "checked_out_by", "Checked out by"), .. Audit
        ],
        "created_at")
    {
        DateField = "createdAt",
        // Same rule as the Document Engine list: restricted documents only for their owner and grantees.
        RowFilter = caller => caller.Actor.FullAccess
            ? null
            : new BsonDocument("$or", new BsonArray
            {
                new BsonDocument("visibility", "Everyone"),
                new BsonDocument("access_keys", new BsonDocument("$in", new BsonArray(caller.Actor.AssigneeKeys)))
            })
    };

    public static readonly ReportSource SignatureRequests = new(
        "signature-requests", "Signature requests", PlatformAccess.PermissionModule, "platform_signature_requests",
        "Signature Engine approval requests and where they stand.",
        [
            Text("number", "number", "Request no."), Text("title", "title", "Title"),
            Text("status", "status", "Status", "Pending", "InProgress", "Completed", "Declined", "Cancelled"),
            Text("requestedBy", "requested_by", "Requested by"), Date("requestedAt", "requested_at", "Requested at"), Date("dueAt", "due_at", "Due"),
            Date("closedAt", "closed_at", "Closed at"), Text("subjectKind", "subject.kind", "About", "Document", "Record"),
            Text("reference", "subject.reference", "Reference"), Text("module", "subject.module", "Module"), Text("recordType", "subject.record_type", "Record type"),
            Text("documentCode", "subject.document_code", "Document no."), List("signers", "signers.name", "Signers"), .. Audit
        ],
        "requested_at");


    // ── Other modules (all in the shared Asset360 database, read only) ─────────
    public const string AssetsModule = "Assets";
    public const string MaintenanceModule = "Maintenance";
    public const string InspectionModule = "Inspection";
    public const string MasterDataModule = "Master Data Management";

    public static readonly ReportSource Assets = new(
        "assets", "Assets", AssetsModule, "AssetRegistration",
        "The asset register: identity, classification, location, custodian, purchase and warranty.",
        [
            Text("assetId", "asset_registration_id", "Asset id"), Text("assetTag", "basic_information.asset_tag", "Asset code"),
            Text("assetName", "basic_information.asset_name", "Asset name"),
            Text("assetStatus", "basic_information.status", "Status", "Active", "Inactive", "In Storage", "Under Maintenance", "In Repair", "Out of Service", "Lost", "Disposed"),
            Text("condition", "basic_information.condition", "Condition"), Text("criticality", "classification.criticality", "Criticality", "Low", "Medium", "High", "Critical"),
            Text("manufacturer", "basic_information.manufacturer", "Manufacturer"), Text("model", "basic_information.model", "Model"),
            Text("serialNumber", "basic_information.serial_number", "Serial no."), Text("category", "classification.category", "Category"),
            Text("subCategory", "classification.sub_category", "Sub-category"), Text("assetType", "classification.asset_type", "Asset type"),
            Text("department", "classification.department", "Department"), Text("costCenter", "classification.cost_center", "Cost centre"),
            Text("businessUnit", "classification.business_unit", "Business unit"),
            Text("lifecycleStage", "classification.lifecycle_stage", "Lifecycle stage", "Planned", "Procured", "Received", "Installed", "Commissioned", "In Use",
                "Under Maintenance", "Idle", "Retired", "Disposed"),
            Text("utilization", "additional_information.operational.utilization", "Utilization", "Primary", "Standby", "Backup", "Shared", "Idle"),
            Text("siteId", "location_assignment.location.site_id", "Site id"), Text("site", "location_assignment.location.site_name", "Site"),
            Text("building", "location_assignment.location.building_name", "Building"), Text("location", "location_assignment.location.location_path", "Location"),
            Number("latitude", "location_assignment.location.latitude", "Latitude"), Number("longitude", "location_assignment.location.longitude", "Longitude"),
            Text("assignedTo", "location_assignment.assignment.assigned_to_name", "Assigned to"),
            Text("custodianDepartment", "location_assignment.assignment.custodian_department", "Custodian department"),
            Date("purchaseDate", "purchase_warranty.purchase.purchase_date", "Purchase date"), Number("purchaseCost", "purchase_warranty.purchase.purchase_cost", "Purchase cost"),
            Number("totalCost", "purchase_warranty.purchase.total_cost", "Total cost"), Text("currency", "purchase_warranty.purchase.currency", "Currency"),
            Text("supplier", "purchase_warranty.purchase.supplier_vendor", "Supplier"), Date("warrantyEnd", "purchase_warranty.warranty.warranty_end_date", "Warranty ends"),
            Date("lastMaintenance", "additional_information.operational.last_maintenance_date", "Last maintenance"),
            Date("nextMaintenance", "additional_information.operational.next_maintenance_date", "Next maintenance"), .. Audit
        ],
        "basic_information.asset_tag",
        ["location_assignment.location.site_id", "location_assignment.location.site_name"]) { DateField = "createdAt" };

    public static readonly ReportSource WorkOrders = new(
        "work-orders", "Work orders", MaintenanceModule, "work_orders",
        "Maintenance work orders: type, priority, status, technician, schedule and progress.",
        [
            Text("workOrderId", "work_order_id", "Work order no."), Text("title", "title", "Title"), Text("assetId", "asset_id", "Asset id"),
            Text("assetName", "asset_name", "Asset"), Text("workType", "work_type", "Work type", "Preventive", "Corrective", "Predictive"),
            Text("priority", "priority", "Priority", "Low", "Medium", "High"),
            Text("status", "status", "Status", "Open", "Scheduled", "In Progress", "On Hold", "Completed", "Closed", "Cancelled"),
            Text("technician", "assigned_technician", "Technician"), Text("category", "category", "Category"), Text("source", "source", "Source"),
            Text("site", "site", "Site"), Text("building", "building", "Building"), Text("department", "department", "Department"), Text("team", "team", "Team"),
            Text("vendor", "vendor", "Vendor"), Date("scheduledDate", "scheduled_date", "Scheduled"), Date("dueDate", "due_date", "Due"),
            Date("actualStart", "actual_start_date", "Started"), Date("completedAt", "actual_end_date", "Completed"),
            Number("estimatedHours", "estimated_hours", "Estimated hours"), Number("progress", "progress", "Progress %"),
            Number("additionalCost", "additional_cost", "Additional cost"), .. Audit
        ],
        "created_at",
        ["site"]) { DateField = "createdAt" };

    public static readonly ReportSource Inspections = new(
        "inspections", "Inspections", InspectionModule, "inspections",
        "Inspections: type, plan, asset, inspector, result and findings. (Dates are kept as text by the Inspection module.)",
        [
            Text("inspectionCode", "inspection_code", "Inspection no."), Text("title", "title", "Title"), Text("inspectionType", "inspection_type_name", "Type"),
            Text("priority", "priority", "Priority"), Text("status", "status", "Status", "Draft", "Scheduled", "In Progress", "Completed", "Overdue", "Cancelled"),
            Text("result", "overall_result", "Result", "Pass", "Fail"), Number("findings", "findings_count", "Findings"),
            Text("site", "site_name", "Site"), Text("department", "department", "Department"), Text("planCode", "plan_code", "Plan no."),
            Text("planName", "plan_name", "Plan"), Text("trigger", "trigger", "Trigger", "Scheduled", "Manual"), Text("category", "category", "Category"),
            Text("assetCode", "asset_code", "Asset code"), Text("assetName", "asset_name", "Asset"), Text("location", "location", "Location"),
            Text("inspector", "assigned_to", "Inspector"), Text("team", "assigned_team", "Team"), Text("checklist", "checklist_name", "Checklist"),
            Text("dueDate", "due_date", "Due (text)"), Text("scheduledStart", "scheduled_start", "Scheduled (text)"), Text("completedOn", "completed_at", "Completed (text)"),
            .. Audit
        ],
        "created_at",
        ["site_name"]) { DateField = "createdAt" };

    public static readonly ReportSource InventoryItems = new(
        "inventory-items", "Inventory items", MasterDataModule, "master_items",
        "Stock items: quantity on hand against the reorder level.",
        [
            Text("itemCode", "item_code", "Item code"), Text("itemName", "item_name", "Item"), Text("partNumber", "part_number", "Part no."),
            Text("category", "category.name", "Category"), Text("uom", "uom.name", "Unit"), Number("currentStock", "current_stock", "On hand"),
            Number("reorderLevel", "reorder_level", "Reorder level"), Text("status", "status", "Status"), .. Audit
        ],
        "item_code") { Area = "Inventory", DateField = "createdAt" };

    public static readonly ReportSource SpareParts = new(
        "spare-parts", "Spare parts", MaintenanceModule, "spare_parts",
        "Maintenance spare parts: stock, minimum level and unit cost.",
        [
            Text("partId", "part_id", "Part id"), Text("partName", "part_name", "Part"), Text("category", "category", "Category"),
            Text("assetId", "asset_id", "Asset id"), Text("assetName", "asset_name", "Asset"), Number("quantityInStock", "quantity_in_stock", "In stock"),
            Number("minimumStock", "minimum_stock_level", "Minimum stock"), Number("unitCost", "unit_cost", "Unit cost"), Text("supplier", "supplier", "Supplier"),
            Text("status", "status", "Status"), .. Audit
        ],
        "part_name") { Area = "Inventory", DateField = "createdAt" };

    public static readonly ReportSource Employees = new(
        "employees", "People", MasterDataModule, "master_employees",
        "Registered people (employees): department, designation and status.",
        [
            Text("employeeId", "employee_id", "Employee id"), Text("employeeName", "employee_name", "Name"), Text("department", "department.name", "Department"),
            Text("designation", "designation", "Designation"), Text("email", "email", "Email"), Text("status", "status", "Status"), .. Audit
        ],
        "employee_name") { Area = "People360", DateField = "createdAt" };

    public static readonly ReportSource Alerts = new(
        "alerts", "Alerts", PlatformAccess.PermissionModule, "notifications",
        "Alerts and notifications raised by every module (one row per recipient).",
        [
            Text("eventType", "event_type", "Event"), Text("category", "source_module", "Category"), Text("title", "title", "Title"),
            Text("severity", "severity", "Severity", "Info", "Low", "Medium", "High", "Critical"), Text("reference", "reference", "Reference"),
            Text("assetId", "asset_id", "Asset id"), Text("recipientType", "recipient_type", "Recipient type", "User", "Role"),
            Text("recipient", "recipient", "Recipient"), Date("occurredAt", "occurred_at", "Occurred at"), .. Audit
        ],
        "occurred_at") { Area = "Alerts", DateField = "occurredAt" };

    public static readonly IReadOnlyList<ReportSource> All = [CustodyRecords, AssetMovements, AssetCheckOuts, CustodyExceptions, Documents, SignatureRequests,
        Assets, WorkOrders, Inspections, InventoryItems, SpareParts, Employees, Alerts];

    /// <summary>The library modules (Assets, Maintenance … ) in display order.</summary>
    public static IReadOnlyList<string> Libraries => All.Select(s => s.Library).Distinct().ToList();

    public static ReportSource? Find(string? key) =>
        key is null ? null : All.FirstOrDefault(s => s.Key.Equals(key.Trim(), StringComparison.OrdinalIgnoreCase));

    public static ReportSource Get(string? key) =>
        Find(key) ?? throw PlatformException.Invalid($"Unknown data source '{key}'. Sources: {string.Join(", ", All.Select(s => s.Key))}");
}
