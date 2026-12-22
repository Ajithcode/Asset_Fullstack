using MongoDB.Bson.Serialization.Attributes;
using A360.Domain.Entities;

namespace A360.Wip.Domain.Entities;

/// <summary>
/// A material consumption record (e.g. MC-000784) against a Job Order: one or more material lines issued at a
/// process stage and location. Status is Pending, Posted or Rejected (see <see cref="MaterialConsumptionStatuses"/>).
/// </summary>
/// <remarks>
/// Report Analytics reads job_id, asset_id, quantity_used, quantity_planned and cost from this collection as the
/// material booked to a job. Those fields are therefore filled from the lines only while the record is Posted
/// (0 when Pending or Rejected), so unposted or rejected issues never count as job cost.
/// </remarks>
[BsonIgnoreExtraElements]
public class MaterialConsumption : BaseEntity
{
    /// <summary>MC-NNNNNN.</summary>
    [BsonElement("consumption_ref")]
    public string? ConsumptionRef { get; set; }

    // ---- Job / process context ----

    /// <summary>The Job Order's id (job_masters collection); read by Report Analytics.</summary>
    [BsonElement("job_id")]
    public string? JobId { get; set; }

    [BsonElement("job_order_no")]
    public string? JobOrderNo { get; set; }

    [BsonElement("job_order_name")]
    public string? JobOrderName { get; set; }

    [BsonElement("task_id")]
    public string? TaskId { get; set; }

    [BsonElement("process_master_id")]
    public string? ProcessMasterId { get; set; }

    /// <summary>e.g. Production, Quality, Logistics.</summary>
    [BsonElement("process_name")]
    public string? ProcessName { get; set; }

    [BsonElement("stage_id")]
    public string? StageId { get; set; }

    [BsonElement("stage_name")]
    public string? StageName { get; set; }

    [BsonElement("location_id")]
    public string? LocationId { get; set; }

    [BsonElement("location_name")]
    public string? LocationName { get; set; }

    [BsonElement("asset_id")]
    public string? AssetId { get; set; }

    [BsonElement("asset_name")]
    public string? AssetName { get; set; }

    // ---- Who / how / when ----

    [BsonElement("consumed_by_id")]
    public string? ConsumedById { get; set; }

    [BsonElement("consumed_by_name")]
    public string? ConsumedByName { get; set; }

    /// <summary>Against Job, Against Stage, Rework, Scrap / Wastage, Return.</summary>
    [BsonElement("issue_type")]
    public string IssueType { get; set; } = MaterialConsumptionDefaults.AgainstJob;

    [BsonElement("consumed_on")]
    public DateTime? ConsumedOn { get; set; }

    [BsonElement("remarks")]
    public string? Remarks { get; set; }

    // ---- Materials ----

    [BsonElement("lines")]
    public List<MaterialConsumptionLine> Lines { get; set; } = [];

    [BsonElement("total_quantity")]
    public double TotalQuantity { get; set; }

    [BsonElement("total_cost")]
    public double TotalCost { get; set; }

    [BsonElement("currency")]
    public string Currency { get; set; } = MaterialConsumptionDefaults.Currency;

    // ---- Posting ----

    [BsonElement("posted_by")]
    public string? PostedBy { get; set; }

    [BsonElement("posted_at")]
    public DateTime? PostedAt { get; set; }

    [BsonElement("rejected_by")]
    public string? RejectedBy { get; set; }

    [BsonElement("rejected_at")]
    public DateTime? RejectedAt { get; set; }

    [BsonElement("rejection_reason")]
    public string? RejectionReason { get; set; }

    [BsonElement("deleted_at")]
    public DateTime? DeletedAt { get; set; }

    // ---- Workflow (Requested -> Approved -> Issued -> Posted). Status stays Pending until posted. ----

    [BsonElement("approved_by")]
    public string? ApprovedBy { get; set; }

    [BsonElement("approved_at")]
    public DateTime? ApprovedAt { get; set; }

    [BsonElement("issued_by")]
    public string? IssuedBy { get; set; }

    [BsonElement("issued_at")]
    public DateTime? IssuedAt { get; set; }

    /// <summary>
    /// Reversal: the original stays Posted (its cost stays in the job's history) and points at a linked, posted
    /// negative Return record (ReversalOfId) that cancels it out, so analytics nets to zero.
    /// </summary>
    [BsonElement("reversed_by_id")]
    public string? ReversedById { get; set; }

    [BsonElement("reversed_at")]
    public DateTime? ReversedAt { get; set; }

    [BsonElement("reversal_reason")]
    public string? ReversalReason { get; set; }

    /// <summary>On a reversal (Return) record: the posted record it reverses.</summary>
    [BsonElement("reversal_of_id")]
    public string? ReversalOfId { get; set; }

    [BsonElement("history")]
    public List<MaterialConsumptionHistoryEntry> History { get; set; } = [];

    // ---- Shop-floor capture (execution engine). Inventory stays the owner of the stock ledger. ----

    /// <summary>The order's stage number in its pinned process version (engine-recorded consumption).</summary>
    [BsonElement("stage_no")]
    public int? StageNo { get; set; }

    [BsonElement("wip_item_id")]
    public string? WipItemId { get; set; }

    [BsonElement("warehouse_id")]
    public string? WarehouseId { get; set; }

    [BsonElement("bin_id")]
    public string? BinId { get; set; }

    [BsonElement("serial_no")]
    public string? SerialNo { get; set; }

    [BsonElement("quantity_returned")]
    public double? QuantityReturned { get; set; }

    [BsonElement("quantity_scrap")]
    public double? QuantityScrap { get; set; }

    /// <summary>Stock already left the ledger at material issue: consumption is recorded for cost and genealogy only, never deducted again.</summary>
    [BsonElement("stock_deducted_at_issue")]
    public bool StockDeductedAtIssue { get; set; }

    /// <summary>Inventory posting: Pending (queued), Posted, Rejected, Reversed, or Not Required (stock deducted at issue).</summary>
    [BsonElement("inventory_posting_status")]
    public string? InventoryPostingStatus { get; set; }

    [BsonElement("inventory_transaction_id")]
    public string? InventoryTransactionId { get; set; }

    [BsonElement("inventory_posting_message")]
    public string? InventoryPostingMessage { get; set; }

    [BsonElement("substitution_for")]
    public string? SubstitutionFor { get; set; }

    [BsonElement("substitution_reason")]
    public string? SubstitutionReason { get; set; }

    /// <summary>FE (screen), FD (scale / flow meter / scan), BE, EXT.</summary>
    [BsonElement("source")]
    public string? Source { get; set; }

    [BsonElement("device_id")]
    public string? DeviceId { get; set; }

    // ---- Fields Report Analytics reads (kept from the original one-material record) ----

    /// <summary>The first line's material.</summary>
    [BsonElement("material_id")]
    public string? MaterialId { get; set; }

    [BsonElement("item_name")]
    public string? ItemName { get; set; }

    [BsonElement("item_code")]
    public string? ItemCode { get; set; }

    [BsonElement("quantity_planned")]
    public double? QuantityPlanned { get; set; }

    /// <summary>Total quantity while Posted, else 0.</summary>
    [BsonElement("quantity_used")]
    public double? QuantityUsed { get; set; }

    [BsonElement("unit")]
    public string? Unit { get; set; }

    /// <summary>Total cost while Posted, else 0.</summary>
    [BsonElement("cost")]
    public double? Cost { get; set; }

    [BsonElement("vendor_id")]
    public string? VendorId { get; set; }
}

[BsonIgnoreExtraElements]
public class MaterialConsumptionLine
{
    [BsonElement("sequence")]
    public int Sequence { get; set; }

    [BsonElement("material_id")]
    public string? MaterialId { get; set; }

    [BsonElement("material_code")]
    public string? MaterialCode { get; set; }

    [BsonElement("material_name")]
    public string MaterialName { get; set; } = null!;

    [BsonElement("quantity")]
    public double Quantity { get; set; }

    [BsonElement("uom")]
    public string? Uom { get; set; }

    [BsonElement("unit_cost")]
    public double UnitCost { get; set; }

    [BsonElement("line_cost")]
    public double LineCost { get; set; }

    [BsonElement("batch_no")]
    public string? BatchNo { get; set; }

    [BsonElement("planned_quantity")]
    public double? PlannedQuantity { get; set; }

    [BsonElement("remarks")]
    public string? Remarks { get; set; }

    /// <summary>Stock left after posting, when Inventory reports it.</summary>
    [BsonElement("inventory_after")]
    public double? InventoryAfter { get; set; }
}

/// <summary>One step of the Approvals &amp; History tab.</summary>
[BsonIgnoreExtraElements]
public class MaterialConsumptionHistoryEntry
{
    [BsonElement("at")]
    public DateTime At { get; set; }

    [BsonElement("by")]
    public string? By { get; set; }

    /// <summary>Requested, Edited, Approved, Issued, Posted, Rejected, Reopened, Reversed.</summary>
    [BsonElement("action")]
    public string Action { get; set; } = null!;

    [BsonElement("remarks")]
    public string? Remarks { get; set; }
}

public static class MaterialConsumptionStatuses
{
    public const string Pending = "Pending";
    public const string Posted = "Posted";
    public const string Rejected = "Rejected";

    public static readonly string[] All = [Pending, Posted, Rejected];

    public static string? Normalize(string? value) =>
        All.FirstOrDefault(s => string.Equals(s, value?.Trim(), StringComparison.OrdinalIgnoreCase));
}

public static class MaterialConsumptionDefaults
{
    public const string RefPrefix = "MC-";
    public const string Currency = "AED";
    public const string AgainstJob = "Against Job";

    public const string Return = "Return";

    public static readonly string[] IssueTypes = [AgainstJob, "Against Work Order", "Against Task", "Production Order", "Against Stage", "Rework", "Scrap / Wastage", Return];

    /// <summary>Workflow steps shown on the record page.</summary>
    public static readonly string[] WorkflowSteps = ["Requested", "Approved", "Issued", "Posted"];

    public static readonly string[] Processes = ["Production", "Quality", "Logistics", "Packaging", "Maintenance"];

    /// <summary>Recomputes line costs and totals, and the analytics fields from the status.</summary>
    public static void Recalculate(MaterialConsumption record)
    {
        var sequence = 1;

        foreach (var line in record.Lines)
        {
            line.Sequence = sequence++;
            line.LineCost = Math.Round(line.Quantity * line.UnitCost, 2);
        }

        record.TotalQuantity = record.Lines.Sum(l => l.Quantity);
        record.TotalCost = Math.Round(record.Lines.Sum(l => l.LineCost), 2);

        var first = record.Lines.FirstOrDefault();
        record.MaterialId = first?.MaterialId;
        record.ItemName = first?.MaterialName;
        record.ItemCode = first?.MaterialCode;
        record.Unit = record.Lines.Select(l => l.Uom).Distinct().Count() == 1 ? first?.Uom : null;

        var posted = record.Status == MaterialConsumptionStatuses.Posted;
        record.QuantityUsed = posted ? record.TotalQuantity : 0;
        record.Cost = posted ? record.TotalCost : 0;
    }
}
