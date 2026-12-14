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
        "checked_out_at");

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
        ["from_location.site_id", "to_location.site_id"]);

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
        "checked_out_at");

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
        "detected_at");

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

    public static readonly IReadOnlyList<ReportSource> All = [CustodyRecords, AssetMovements, AssetCheckOuts, CustodyExceptions, Documents, SignatureRequests];

    public static ReportSource? Find(string? key) =>
        key is null ? null : All.FirstOrDefault(s => s.Key.Equals(key.Trim(), StringComparison.OrdinalIgnoreCase));

    public static ReportSource Get(string? key) =>
        Find(key) ?? throw PlatformException.Invalid($"Unknown data source '{key}'. Sources: {string.Join(", ", All.Select(s => s.Key))}");
}
