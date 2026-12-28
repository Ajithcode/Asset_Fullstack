using MongoDB.Bson.Serialization.Attributes;
using A360.Domain.Entities;

namespace A360.Inventory.Domain.Entities;

/// <summary>
/// A Stock Management document: a Stock Receipt (SR-000568), Stock Issue (SI-000784), Stock Transfer (ST-000186), Stock
/// Adjustment (ADJ-000237) or Reservation (RSV-000430). It is drafted, optionally approved, then posted: posting writes
/// one ledger entry (or ledger reservation) per line, so the ledger stays the only place stock changes.
/// </summary>
public class StockDocument : BaseEntity
{
    /// <summary>Receipt, Issue, Transfer, Adjustment or Reservation (<see cref="StockDocumentKinds"/>).</summary>
    [BsonElement("kind")]
    public string Kind { get; set; } = null!;

    [BsonElement("document_number")]
    public string DocumentNumber { get; set; } = null!;

    [BsonElement("document_date")]
    public DateTime DocumentDate { get; set; }

    /// <summary>The form's type: Receipt Type, Issue Type, Transfer Type, Adjustment Type or Reservation Type.</summary>
    [BsonElement("document_type")]
    public string? DocumentType { get; set; }

    /// <summary>Adjustment: Reason Category (Damage, Loss / Theft, Physical Count Variance …).</summary>
    [BsonElement("reason_category")]
    public string? ReasonCategory { get; set; }

    /// <summary>PO Reference (receipt) or Reference No. (other forms).</summary>
    [BsonElement("reference_no")]
    public string? ReferenceNo { get; set; }

    [BsonElement("supplier")]
    public string? Supplier { get; set; }

    [BsonElement("warehouse")]
    public StockPlace? Warehouse { get; set; }

    /// <summary>Transfer: the destination.</summary>
    [BsonElement("to_warehouse")]
    public StockPlace? ToWarehouse { get; set; }

    /// <summary>Issue: Work Order, Department, Employee, Project, Asset.</summary>
    [BsonElement("issue_to_type")]
    public string? IssueToType { get; set; }

    [BsonElement("issue_to")]
    public string? IssueTo { get; set; }

    [BsonElement("requested_by")]
    public string? RequestedBy { get; set; }

    [BsonElement("department")]
    public string? Department { get; set; }

    /// <summary>Project / Work Order the issue or reservation is for.</summary>
    [BsonElement("project")]
    public string? Project { get; set; }

    /// <summary>Reservation: Required From / Required To.</summary>
    [BsonElement("required_from")]
    public DateTime? RequiredFrom { get; set; }

    [BsonElement("required_to")]
    public DateTime? RequiredTo { get; set; }

    [BsonElement("remarks")]
    public string? Remarks { get; set; }

    [BsonElement("lines")]
    public List<StockDocumentLine> Lines { get; set; } = [];

    [BsonElement("attachments")]
    public List<StockDocumentAttachment> Attachments { get; set; } = [];

    /// <summary>Approval trail: Created, Submitted, Approved / Rejected, Posted, Cancelled ….</summary>
    [BsonElement("history")]
    public List<StockDocumentEvent> History { get; set; } = [];

    /// <summary>Draft, Pending Approval, Approved, Posted, Reserved, Issued, Rejected, Cancelled, Reversed (<see cref="StockDocumentStatuses"/>).</summary>
    [BsonElement("document_status")]
    public string DocumentStatus { get; set; } = StockDocumentStatuses.Draft;

    [BsonElement("posted_at")]
    public DateTime? PostedAt { get; set; }

    [BsonElement("posted_by")]
    public string? PostedBy { get; set; }

    /// <summary>Counts posting attempts, so a retried post is idempotent but a post after a failed one is not mistaken for it.</summary>
    [BsonElement("post_attempts")]
    public int PostAttempts { get; set; }

    /// <summary>Receipt: checked by the supervisor after posting.</summary>
    [BsonElement("verified_at")]
    public DateTime? VerifiedAt { get; set; }

    [BsonElement("verified_by")]
    public string? VerifiedBy { get; set; }

    /// <summary>Receipt: signed off by Inventory after verification.</summary>
    [BsonElement("signed_off_at")]
    public DateTime? SignedOffAt { get; set; }

    [BsonElement("signed_off_by")]
    public string? SignedOffBy { get; set; }

    /// <summary>Receipt: how far its goods received note is (<see cref="GrnStatuses"/>); null until first moved on.</summary>
    [BsonElement("grn_status")]
    public string? GrnStatus { get; set; }
}

/// <summary>A warehouse, and optionally a store and bin inside it, as chosen on a form.</summary>
public class StockPlace
{
    [BsonElement("warehouse_id")]
    public string WarehouseId { get; set; } = null!;

    [BsonElement("warehouse_code")]
    public string? WarehouseCode { get; set; }

    [BsonElement("warehouse_name")]
    public string? WarehouseName { get; set; }

    [BsonElement("store_id")]
    public string? StoreId { get; set; }

    [BsonElement("store_code")]
    public string? StoreCode { get; set; }

    [BsonElement("store_name")]
    public string? StoreName { get; set; }

    [BsonElement("bin_id")]
    public string? BinId { get; set; }

    [BsonElement("bin_code")]
    public string? BinCode { get; set; }

    [BsonElement("bin_name")]
    public string? BinName { get; set; }
}

public class StockDocumentLine
{
    [BsonElement("line_no")]
    public int LineNo { get; set; }

    [BsonElement("item_id")]
    public string ItemId { get; set; } = null!;

    [BsonElement("item_code")]
    public string ItemCode { get; set; } = null!;

    [BsonElement("item_name")]
    public string ItemName { get; set; } = null!;

    /// <summary>The grey line under the name: description, or brand / model.</summary>
    [BsonElement("specification")]
    public string? Specification { get; set; }

    [BsonElement("uom")]
    public string Uom { get; set; } = null!;

    /// <summary>Receipt: Ordered Qty from the PO.</summary>
    [BsonElement("ordered_qty")]
    public double? OrderedQty { get; set; }

    /// <summary>
    /// Received / Issue / Transfer / Reserve quantity (always positive). Adjustment: the signed Adjustment Qty (+ adds,
    /// − removes).
    /// </summary>
    [BsonElement("quantity")]
    public double Quantity { get; set; }

    /// <summary>Adjustment: System Qty when the line was last saved (recomputed at posting).</summary>
    [BsonElement("system_qty")]
    public double? SystemQty { get; set; }

    /// <summary>Adjustment by physical count: the counted quantity; Adjustment Qty becomes counted − system at posting.</summary>
    [BsonElement("counted_qty")]
    public double? CountedQty { get; set; }

    [BsonElement("unit_cost")]
    public double UnitCost { get; set; }

    /// <summary>A bin for this line instead of the header's.</summary>
    [BsonElement("bin_id")]
    public string? BinId { get; set; }

    [BsonElement("to_bin_id")]
    public string? ToBinId { get; set; }

    [BsonElement("batch_no")]
    public string? BatchNo { get; set; }

    /// <summary>Reservation lines: their own From / To within the document's period.</summary>
    [BsonElement("required_from")]
    public DateTime? RequiredFrom { get; set; }

    [BsonElement("required_to")]
    public DateTime? RequiredTo { get; set; }

    [BsonElement("remarks")]
    public string? Remarks { get; set; }

    /// <summary>
    /// The ledger entries (or ledger reservations) the line made: one per bin it drew from, since a line taken from a
    /// store may come out of several bins.
    /// </summary>
    [BsonElement("postings")]
    public List<StockLinePosting> Postings { get; set; } = [];
}

public class StockLinePosting
{
    [BsonElement("transaction_id")]
    public string? TransactionId { get; set; }

    [BsonElement("transaction_number")]
    public string? TransactionNumber { get; set; }

    [BsonElement("reservation_id")]
    public string? ReservationId { get; set; }

    [BsonElement("reservation_number")]
    public string? ReservationNumber { get; set; }

    [BsonElement("warehouse_id")]
    public string WarehouseId { get; set; } = null!;

    [BsonElement("bin_id")]
    public string? BinId { get; set; }

    [BsonElement("bin_code")]
    public string? BinCode { get; set; }

    [BsonElement("quantity")]
    public double Quantity { get; set; }

    [BsonElement("reversed")]
    public bool Reversed { get; set; }
}

public class StockDocumentAttachment
{
    [BsonElement("id")]
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    [BsonElement("file_name")]
    public string FileName { get; set; } = null!;

    /// <summary>Where the file is kept (normally a Media service URL).</summary>
    [BsonElement("url")]
    public string? Url { get; set; }

    [BsonElement("size_bytes")]
    public long? SizeBytes { get; set; }

    [BsonElement("content_type")]
    public string? ContentType { get; set; }

    [BsonElement("uploaded_by")]
    public string? UploadedBy { get; set; }

    [BsonElement("uploaded_at")]
    public DateTime UploadedAt { get; set; }
}

public class StockDocumentEvent
{
    [BsonElement("action")]
    public string Action { get; set; } = null!;

    [BsonElement("status")]
    public string Status { get; set; } = null!;

    [BsonElement("by")]
    public string? By { get; set; }

    [BsonElement("at")]
    public DateTime At { get; set; }

    [BsonElement("comment")]
    public string? Comment { get; set; }
}

public static class StockDocumentKinds
{
    public const string Receipt = "Receipt";
    public const string Issue = "Issue";
    public const string Transfer = "Transfer";
    public const string Adjustment = "Adjustment";
    public const string Reservation = "Reservation";

    /// <summary>Record type (for numbering), built-in prefix, and whether it needs approval before stock moves.</summary>
    public static (string RecordType, string Prefix, bool NeedsApproval) Of(string kind) => kind switch
    {
        Receipt => ("Stock Receipt", "SR", false),
        Issue => ("Stock Issue", "SI", false),
        Transfer => ("Stock Transfer", "ST", true),
        Adjustment => ("Stock Adjustment", "ADJ", true),
        _ => ("Stock Reservation", "RSV", true),
    };

    public static readonly string[] ReceiptTypes = ["Purchase Receipt", "Transfer Receipt", "Return Receipt", "Opening Stock", "Production Receipt", "Other Receipt"];
    public static readonly string[] IssueTypes = ["General Issue", "Work Order Issue", "Maintenance Issue", "Project Issue", "Department Issue", "Consumption", "Scrap / Write-off"];
    public static readonly string[] IssueToTypes = ["Work Order", "User", "Department", "Employee", "Project", "Asset"];
    public static readonly string[] TransferTypes = ["Internal Transfer", "Inter-Warehouse Transfer", "Inter-Site Transfer", "Site Transfer", "Return to Main Store", "Bin Relocation"];
    public static readonly string[] AdjustmentTypes =
        ["Quantity Adjustment", "Value Adjustment", "Write-off", "Physical Count Variance", "Increase", "Decrease", "Physical Count"];
    public static readonly string[] AdjustmentReasons =
        ["Physical Count Variance", "Damage / Expiry", "Theft / Loss", "Obsolete Stock", "Damage", "Expiry", "Loss / Theft", "Found Stock", "Data Entry Correction", "Quality Rejection", "Other"];
    public static readonly string[] ReservationTypes = ["Work Order", "Project", "Preventive Maintenance", "Shutdown / Overhaul", "Emergency", "Emergency Stock", "Other"];
    public static readonly string[] Departments = ["Maintenance", "Facilities", "HSE", "Production", "Operations", "Engineering", "Quality", "Utilities", "Safety", "Stores", "Projects"];
}

/// <summary>The GRN (Inbound) tab's stages of a posted receipt.</summary>
public static class GrnStatuses
{
    public const string PendingQc = "Pending QC";
    public const string Inspected = "Inspected";
    public const string Completed = "Completed";

    public static readonly string[] All = [PendingQc, Inspected, Completed];
}

public static class StockDocumentStatuses
{
    public const string Draft = "Draft";
    public const string PendingApproval = "Pending Approval";
    public const string Approved = "Approved";
    public const string Rejected = "Rejected";
    public const string Posted = "Posted";
    /// <summary>Reservation approved: stock is held.</summary>
    public const string Reserved = "Reserved";
    /// <summary>Reservation whose stock was issued by Stores.</summary>
    public const string Issued = "Issued";
    /// <summary>Reservation whose held stock was let go without issuing it.</summary>
    public const string Released = "Released";
    public const string Cancelled = "Cancelled";
    /// <summary>Posted document whose ledger entries were all reversed.</summary>
    public const string Reversed = "Reversed";

    public static readonly string[] All = [Draft, PendingApproval, Approved, Rejected, Posted, Reserved, Issued, Released, Cancelled, Reversed];

    /// <summary>Statuses whose content can still be edited or deleted.</summary>
    public static bool IsEditable(string status) => status is Draft or Rejected;
}
