using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.Wip.Domain.Entities;

// ============================================================================================================
// Job Planning & Scheduling
// ============================================================================================================

/// <summary>A job order scheduled on a work center (one bar of the schedule).</summary>
public class ScheduleBar : BaseEntity
{
    [BsonElement("bar_no")]
    public string BarNo { get; set; } = null!;

    [BsonElement("job_order_id")]
    public string JobOrderId { get; set; } = null!;

    [BsonElement("job_order_no")]
    public string JobOrderNo { get; set; } = null!;

    [BsonElement("job_name")]
    public string? JobName { get; set; }

    [BsonElement("work_center_code")]
    public string WorkCenterCode { get; set; } = null!;

    [BsonElement("start")]
    public DateTime Start { get; set; }

    [BsonElement("duration_hours")]
    public double DurationHours { get; set; }

    /// <summary>Resource master ids (assets and operators) reserved for the window.</summary>
    [BsonElement("resource_ids")]
    public List<string> ResourceIds { get; set; } = [];

    /// <summary>Finish-to-start predecessor job order no.</summary>
    [BsonElement("predecessor_job_no")]
    public string? PredecessorJobNo { get; set; }

    /// <summary>Permit-to-work number (Permit &amp; Compliance) that must cover the window.</summary>
    [BsonElement("permit_no")]
    public string? PermitNo { get; set; }

    /// <summary>FE when planned here, EXT when it came from ERP / MES / WMS.</summary>
    [BsonElement("source")]
    public string Source { get; set; } = "FE";

    [BsonElement("external_ref")]
    public string? ExternalRef { get; set; }

    [BsonElement("remarks")]
    public string? Remarks { get; set; }
}

/// <summary>Time a resource cannot be planned: leave (People) or maintenance (Assets).</summary>
public class ResourceBlock : BaseEntity
{
    [BsonElement("resource_id")]
    public string ResourceId { get; set; } = null!;

    [BsonElement("resource_name")]
    public string? ResourceName { get; set; }

    [BsonElement("from")]
    public DateTime From { get; set; }

    [BsonElement("to")]
    public DateTime To { get; set; }

    /// <summary>Leave or Maintenance.</summary>
    [BsonElement("reason")]
    public string Reason { get; set; } = "Maintenance";

    /// <summary>Leave no. / maintenance work order, e.g. "PM WO-4471".</summary>
    [BsonElement("reference")]
    public string? Reference { get; set; }
}

// ============================================================================================================
// Material Requirements / BOM
// ============================================================================================================

/// <summary>One BOM line of a job order with its stock, reservation, issue and consumption figures.</summary>
public class JobBomLine : BaseEntity
{
    [BsonElement("job_order_id")]
    public string JobOrderId { get; set; } = null!;

    [BsonElement("job_order_no")]
    public string JobOrderNo { get; set; } = null!;

    [BsonElement("sequence")]
    public int Sequence { get; set; }

    /// <summary>1 = direct child of the job's product.</summary>
    [BsonElement("level")]
    public int Level { get; set; } = 1;

    [BsonElement("parent_line_id")]
    public string? ParentLineId { get; set; }

    [BsonElement("material_id")]
    public string? MaterialId { get; set; }

    [BsonElement("material_code")]
    public string MaterialCode { get; set; } = null!;

    [BsonElement("description")]
    public string? Description { get; set; }

    [BsonElement("uom")]
    public string? Uom { get; set; }

    [BsonElement("category")]
    public string? Category { get; set; }

    /// <summary>Quantity per unit of the parent (the job's product for level 1).</summary>
    [BsonElement("qty_per_unit")]
    public double QtyPerUnit { get; set; }

    [BsonElement("scrap_percent")]
    public double ScrapPercent { get; set; }

    /// <summary>Unrestricted stock in the source warehouse, not yet reserved for this job.</summary>
    [BsonElement("on_hand")]
    public double OnHand { get; set; }

    [BsonElement("reserved")]
    public double Reserved { get; set; }

    [BsonElement("issued")]
    public double Issued { get; set; }

    [BsonElement("consumed")]
    public double Consumed { get; set; }

    [BsonElement("warehouse")]
    public string? Warehouse { get; set; }

    [BsonElement("bin")]
    public string? Bin { get; set; }

    /// <summary>Process stage that consumes the material.</summary>
    [BsonElement("stage")]
    public string? Stage { get; set; }

    [BsonElement("alternate_code")]
    public string? AlternateCode { get; set; }

    [BsonElement("alternate_description")]
    public string? AlternateDescription { get; set; }

    [BsonElement("alternate_on_hand")]
    public double AlternateOnHand { get; set; }

    [BsonElement("alternate_warehouse")]
    public string? AlternateWarehouse { get; set; }

    [BsonElement("alternate_bin")]
    public string? AlternateBin { get; set; }

    [BsonElement("alternate_note")]
    public string? AlternateNote { get; set; }

    [BsonElement("substituted_from")]
    public string? SubstitutedFrom { get; set; }

    /// <summary>Open purchase order / expected receipt for a shortage.</summary>
    [BsonElement("purchase_order")]
    public string? PurchaseOrder { get; set; }

    [BsonElement("purchase_order_eta")]
    public DateTime? PurchaseOrderEta { get; set; }

    [BsonElement("supplier")]
    public string? Supplier { get; set; }

    [BsonElement("purchase_requisition")]
    public string? PurchaseRequisition { get; set; }

    [BsonElement("issue_request_no")]
    public string? IssueRequestNo { get; set; }

    [BsonElement("bom_revision")]
    public string? BomRevision { get; set; }

    /// <summary>Batches the warehouse issued for this line (filled when a material issue request is issued).</summary>
    [BsonElement("issued_batches")]
    public List<IssuedBatch> IssuedBatches { get; set; } = [];
}

/// <summary>A batch / lot issued to the job for a BOM line, and how much of it has been consumed.</summary>
public class IssuedBatch
{
    [BsonElement("batch_no")]
    public string? BatchNo { get; set; }

    [BsonElement("qty")]
    public double Quantity { get; set; }

    [BsonElement("consumed")]
    public double Consumed { get; set; }

    [BsonElement("request_no")]
    public string? RequestNo { get; set; }

    [BsonElement("issued_at")]
    public DateTime? IssuedAt { get; set; }
}

/// <summary>A material issue request (MIR) sent to the warehouse for lines of a job's BOM.</summary>
public class MaterialIssueRequest : BaseEntity
{
    [BsonElement("request_no")]
    public string RequestNo { get; set; } = null!;

    [BsonElement("job_order_id")]
    public string JobOrderId { get; set; } = null!;

    [BsonElement("job_order_no")]
    public string JobOrderNo { get; set; } = null!;

    [BsonElement("stage")]
    public string? Stage { get; set; }

    [BsonElement("deliver_to")]
    public string DeliverTo { get; set; } = null!;

    [BsonElement("needed_by")]
    public DateTime NeededBy { get; set; }

    /// <summary>Normal or Urgent.</summary>
    [BsonElement("priority")]
    public string Priority { get; set; } = "Normal";

    [BsonElement("remarks")]
    public string? Remarks { get; set; }

    [BsonElement("lines")]
    public List<MaterialIssueRequestLine> Lines { get; set; } = [];

    /// <summary>Sent, Issued or Cancelled.</summary>
    [BsonElement("request_status")]
    public string RequestStatus { get; set; } = "Sent";

    [BsonElement("requested_by")]
    public string? RequestedBy { get; set; }
}

public class MaterialIssueRequestLine
{
    [BsonElement("bom_line_id")]
    public string BomLineId { get; set; } = null!;

    [BsonElement("material_code")]
    public string MaterialCode { get; set; } = null!;

    [BsonElement("description")]
    public string? Description { get; set; }

    [BsonElement("uom")]
    public string? Uom { get; set; }

    [BsonElement("quantity")]
    public double Quantity { get; set; }

    /// <summary>Batch / lot the warehouse picked for the line (given on the request or when issuing).</summary>
    [BsonElement("batch_no")]
    public string? BatchNo { get; set; }
}

// ============================================================================================================
// Quality Gate & Rework
// ============================================================================================================

/// <summary>An inspection checkpoint on a process stage, with its checklist and rework route.</summary>
public class QualityGate : BaseEntity
{
    [BsonElement("gate_code")]
    public string GateCode { get; set; } = null!;

    [BsonElement("gate_name")]
    public string GateName { get; set; } = null!;

    [BsonElement("stage")]
    public string? Stage { get; set; }

    [BsonElement("station")]
    public string? Station { get; set; }

    [BsonElement("work_center_code")]
    public string? WorkCenterCode { get; set; }

    /// <summary>Steps a failed item follows when dispositioned to Rework (the last one is the re-inspection).</summary>
    [BsonElement("rework_route")]
    public List<string> ReworkRoute { get; set; } = [];

    [BsonElement("checks")]
    public List<GateCheck> Checks { get; set; } = [];
}

/// <summary>One checklist parameter. Numeric checks are judged against Min / Max; visual ones by the inspector.</summary>
public class GateCheck
{
    [BsonElement("parameter")]
    public string Parameter { get; set; } = null!;

    [BsonElement("spec")]
    public string? Spec { get; set; }

    /// <summary>Numeric or Visual.</summary>
    [BsonElement("kind")]
    public string Kind { get; set; } = "Numeric";

    [BsonElement("min")]
    public double? Min { get; set; }

    [BsonElement("max")]
    public double? Max { get; set; }

    [BsonElement("unit")]
    public string? Unit { get; set; }

    /// <summary>Who supplies the value: FD (gauge / test rig), FE (inspector), EXT, CM.</summary>
    [BsonElement("source")]
    public string? Source { get; set; }

    /// <summary>Defect code suggested for the NCR when this check fails.</summary>
    [BsonElement("defect_code")]
    public string? DefectCode { get; set; }

    /// <summary>On an inspection: the measured value (numeric).</summary>
    [BsonElement("measured")]
    public string? Measured { get; set; }

    /// <summary>On an inspection: Pass / Fail (visual).</summary>
    [BsonElement("visual")]
    public string? Visual { get; set; }
}

public class DefectCode : BaseEntity
{
    [BsonElement("code")]
    public string Code { get; set; } = null!;

    [BsonElement("name")]
    public string Name { get; set; } = null!;

    [BsonElement("category")]
    public string? Category { get; set; }
}

/// <summary>A WIP item (or job lot) waiting at / inspected at a quality gate.</summary>
public class GateInspection : BaseEntity
{
    [BsonElement("inspection_no")]
    public string InspectionNo { get; set; } = null!;

    [BsonElement("gate_code")]
    public string GateCode { get; set; } = null!;

    [BsonElement("job_order_id")]
    public string? JobOrderId { get; set; }

    [BsonElement("job_order_no")]
    public string JobOrderNo { get; set; } = null!;

    [BsonElement("wip_item_no")]
    public string? WipItemNo { get; set; }

    [BsonElement("product")]
    public string? Product { get; set; }

    [BsonElement("quantity")]
    public double Quantity { get; set; } = 1;

    [BsonElement("uom")]
    public string? Uom { get; set; }

    [BsonElement("inspector")]
    public string? Inspector { get; set; }

    [BsonElement("arrived_at")]
    public DateTime ArrivedAt { get; set; }

    /// <summary>Pending, Pass, Fail, Hold, Conditional Pass.</summary>
    [BsonElement("result")]
    public string Result { get; set; } = "Pending";

    /// <summary>The item's quality status after the decision (see WipQualityStatuses; Not Tested while pending).</summary>
    [BsonElement("quality_status")]
    public string QualityStatus { get; set; } = "Not Tested";

    [BsonElement("remarks")]
    public string? Remarks { get; set; }

    [BsonElement("decided_at")]
    public DateTime? DecidedAt { get; set; }

    [BsonElement("decided_by")]
    public string? DecidedBy { get; set; }

    [BsonElement("ncr_no")]
    public string? NcrNo { get; set; }

    [BsonElement("evidence")]
    public List<string> Evidence { get; set; } = [];

    [BsonElement("checks")]
    public List<GateCheck> Checks { get; set; } = [];

    /// <summary>True for a re-inspection after rework (not counted as first pass).</summary>
    [BsonElement("is_reinspection")]
    public bool IsReinspection { get; set; }
}

/// <summary>Non-conformance report raised when an item fails a gate.</summary>
public class NonConformance : BaseEntity
{
    [BsonElement("ncr_no")]
    public string NcrNo { get; set; } = null!;

    [BsonElement("inspection_no")]
    public string? InspectionNo { get; set; }

    [BsonElement("job_order_no")]
    public string? JobOrderNo { get; set; }

    [BsonElement("wip_item_no")]
    public string? WipItemNo { get; set; }

    [BsonElement("gate_code")]
    public string? GateCode { get; set; }

    [BsonElement("defect_code")]
    public string DefectCode { get; set; } = null!;

    /// <summary>Minor, Major, Critical.</summary>
    [BsonElement("severity")]
    public string Severity { get; set; } = "Major";

    /// <summary>Man, Machine, Method, Material, Measurement, Environment.</summary>
    [BsonElement("root_cause")]
    public string? RootCause { get; set; }

    /// <summary>Rework, Scrap, Use-as-is, Return to supplier.</summary>
    [BsonElement("disposition")]
    public string Disposition { get; set; } = "Rework";

    [BsonElement("quantity")]
    public double Quantity { get; set; }

    [BsonElement("uom")]
    public string? Uom { get; set; }

    /// <summary>Open or Closed.</summary>
    [BsonElement("ncr_status")]
    public string NcrStatus { get; set; } = "Open";

    [BsonElement("raised_at")]
    public DateTime RaisedAt { get; set; }

    [BsonElement("raised_by")]
    public string? RaisedBy { get; set; }

    [BsonElement("closed_at")]
    public DateTime? ClosedAt { get; set; }

    [BsonElement("remarks")]
    public string? Remarks { get; set; }
}

/// <summary>Rework of a failed item along its gate's rework route, ending in re-inspection.</summary>
public class ReworkOrder : BaseEntity
{
    [BsonElement("rework_no")]
    public string ReworkNo { get; set; } = null!;

    [BsonElement("wip_item_no")]
    public string? WipItemNo { get; set; }

    [BsonElement("job_order_no")]
    public string? JobOrderNo { get; set; }

    [BsonElement("ncr_no")]
    public string? NcrNo { get; set; }

    [BsonElement("gate_code")]
    public string GateCode { get; set; } = null!;

    [BsonElement("reason")]
    public string? Reason { get; set; }

    [BsonElement("steps")]
    public List<string> Steps { get; set; } = [];

    /// <summary>Index of the current step; Steps.Count when the route is finished.</summary>
    [BsonElement("current_step")]
    public int CurrentStep { get; set; }

    [BsonElement("work_center_code")]
    public string? WorkCenterCode { get; set; }

    /// <summary>Open, In Progress, Awaiting Re-inspection, Closed, Escalated.</summary>
    [BsonElement("rework_status")]
    public string ReworkStatus { get; set; } = "Open";

    /// <summary>Pending, Pass, Fail, N/A.</summary>
    [BsonElement("reinspection")]
    public string Reinspection { get; set; } = "Pending";

    /// <summary>How many times the item has been sent to rework.</summary>
    [BsonElement("rework_count")]
    public int ReworkCount { get; set; } = 1;

    [BsonElement("rework_cost")]
    public double? ReworkCost { get; set; }
}

// ============================================================================================================
// Job Costing
// ============================================================================================================

/// <summary>Cost sheet of one job order: standards (estimate) and actuals per cost element.</summary>
public class JobCostSheet : BaseEntity
{
    [BsonElement("job_order_id")]
    public string JobOrderId { get; set; } = null!;

    [BsonElement("job_order_no")]
    public string JobOrderNo { get; set; } = null!;

    /// <summary>Accounting period, e.g. "Nov 2026".</summary>
    [BsonElement("period")]
    public string? Period { get; set; }

    /// <summary>Overrides the job's progress % for equivalent units, when set.</summary>
    [BsonElement("percent_complete")]
    public double? PercentComplete { get; set; }

    [BsonElement("completed_quantity")]
    public double? CompletedQuantity { get; set; }

    /// <summary>Allowance for rework &amp; scrap in the estimate.</summary>
    [BsonElement("quality_allowance")]
    public double QualityAllowance { get; set; }

    /// <summary>Open purchase orders / reservations still to be received.</summary>
    [BsonElement("committed")]
    public double Committed { get; set; }

    /// <summary>Open, Locked, Posted.</summary>
    [BsonElement("cost_status")]
    public string CostStatus { get; set; } = "Open";

    [BsonElement("last_calculated_at")]
    public DateTime? LastCalculatedAt { get; set; }

    [BsonElement("erp_document")]
    public string? ErpDocument { get; set; }

    [BsonElement("posted_at")]
    public DateTime? PostedAt { get; set; }

    [BsonElement("currency")]
    public string Currency { get; set; } = "INR";

    [BsonElement("lines")]
    public List<JobCostLine> Lines { get; set; } = [];

    [BsonElement("losses")]
    public List<JobCostLoss> Losses { get; set; } = [];

    [BsonElement("overhead")]
    public JobOverheadRule Overhead { get; set; } = new();
}

/// <summary>A material, labour or machine line: standard per unit of output × standard price, against actual qty × actual price.</summary>
public class JobCostLine
{
    [BsonElement("line_id")]
    public string LineId { get; set; } = Guid.NewGuid().ToString("N")[..12];

    /// <summary>Material, Labour or Machine.</summary>
    [BsonElement("element")]
    public string Element { get; set; } = "Material";

    /// <summary>Item code, operator / resource id or asset id.</summary>
    [BsonElement("reference")]
    public string Reference { get; set; } = null!;

    [BsonElement("description")]
    public string? Description { get; set; }

    /// <summary>Material: UoM. Labour: role.</summary>
    [BsonElement("uom_or_role")]
    public string? UomOrRole { get; set; }

    [BsonElement("stage")]
    public string? Stage { get; set; }

    /// <summary>Standard qty (material) or hours (labour / machine) per unit of output.</summary>
    [BsonElement("per_unit")]
    public double PerUnit { get; set; }

    [BsonElement("standard_price")]
    public double StandardPrice { get; set; }

    [BsonElement("actual_quantity")]
    public double ActualQuantity { get; set; }

    [BsonElement("actual_price")]
    public double ActualPrice { get; set; }

    /// <summary>Auto (rebuilt by Recalculate from consumption / allocations) or Manual (kept).</summary>
    [BsonElement("line_source")]
    public string LineSource { get; set; } = "Manual";
}

public class JobCostLoss
{
    [BsonElement("loss_id")]
    public string LossId { get; set; } = Guid.NewGuid().ToString("N")[..12];

    /// <summary>Rework or Scrap.</summary>
    [BsonElement("kind")]
    public string Kind { get; set; } = "Rework";

    /// <summary>WIP item / lot / NCR reference.</summary>
    [BsonElement("reference")]
    public string? Reference { get; set; }

    [BsonElement("stage")]
    public string? Stage { get; set; }

    [BsonElement("quantity")]
    public double Quantity { get; set; }

    [BsonElement("cost")]
    public double Cost { get; set; }

    [BsonElement("reason")]
    public string? Reason { get; set; }

    [BsonElement("line_source")]
    public string LineSource { get; set; } = "Manual";
}

/// <summary>Overhead absorbed on labour or machine hours.</summary>
public class JobOverheadRule
{
    /// <summary>Labour hours or Machine hours.</summary>
    [BsonElement("basis")]
    public string Basis { get; set; } = "Machine hours";

    [BsonElement("standard_rate")]
    public double StandardRate { get; set; }

    [BsonElement("actual_rate")]
    public double ActualRate { get; set; }

    [BsonElement("pool")]
    public string? Pool { get; set; }
}

// ============================================================================================================
// Asset Linking
// ============================================================================================================

/// <summary>A parent asset linked to child assets (system → component, assembly, dependency …).</summary>
public class AssetLink : BaseEntity
{
    [BsonElement("link_no")]
    public string LinkNo { get; set; } = null!;

    [BsonElement("primary")]
    public LinkedAssetRef Primary { get; set; } = new();

    [BsonElement("linked")]
    public List<LinkedAssetRef> Linked { get; set; } = [];

    [BsonElement("relationship_type")]
    public string RelationshipType { get; set; } = "Parent → Child";

    /// <summary>E.g. "Level 1", "Level 2".</summary>
    [BsonElement("link_level")]
    public string? LinkLevel { get; set; }

    /// <summary>Active or Inactive.</summary>
    [BsonElement("link_status")]
    public string LinkStatus { get; set; } = "Active";

    [BsonElement("effective_from")]
    public DateTime? EffectiveFrom { get; set; }

    [BsonElement("effective_to")]
    public DateTime? EffectiveTo { get; set; }

    [BsonElement("description")]
    public string? Description { get; set; }

    /// <summary>Where the link is used (job templates, processes, maintenance plans …).</summary>
    [BsonElement("used_in")]
    public List<string> UsedIn { get; set; } = [];

    /// <summary>What depends on the link, e.g. "Line stops if the drive fails".</summary>
    [BsonElement("dependency")]
    public string? Dependency { get; set; }

    [BsonElement("history")]
    public List<LinkHistoryEntry> History { get; set; } = [];
}

public class LinkedAssetRef
{
    [BsonElement("code")]
    public string Code { get; set; } = null!;

    [BsonElement("name")]
    public string? Name { get; set; }

    [BsonElement("type")]
    public string? Type { get; set; }

    [BsonElement("location")]
    public string? Location { get; set; }

    [BsonElement("relationship")]
    public string? Relationship { get; set; }

    [BsonElement("status")]
    public string Status { get; set; } = "Active";
}

public class LinkHistoryEntry
{
    [BsonElement("at")]
    public DateTime At { get; set; }

    [BsonElement("by")]
    public string? By { get; set; }

    [BsonElement("action")]
    public string Action { get; set; } = null!;
}

// ============================================================================================================
// Issues & Delays (extra detail kept on IssueMaster)
// ============================================================================================================

public class IssueActionItem
{
    [BsonElement("item_no")]
    public int ItemNo { get; set; }

    [BsonElement("item")]
    public string Item { get; set; } = null!;

    [BsonElement("owner")]
    public string? Owner { get; set; }

    [BsonElement("target")]
    public DateTime? Target { get; set; }

    /// <summary>Pending, In Progress, Completed.</summary>
    [BsonElement("status")]
    public string Status { get; set; } = "Pending";

    /// <summary>Preliminary (raised with the issue) or Resolution (plan to fix).</summary>
    [BsonElement("plan")]
    public string Plan { get; set; } = "Resolution";
}

public class IssueUpdate
{
    [BsonElement("at")]
    public DateTime At { get; set; }

    [BsonElement("by")]
    public string? By { get; set; }

    [BsonElement("text")]
    public string Text { get; set; } = null!;

    /// <summary>The status the issue moved to with this update, if any.</summary>
    [BsonElement("status")]
    public string? Status { get; set; }
}

// ============================================================================================================
// Live WIP › Find: commands sent to carrier trackers (blink LED, RFID read) and their acknowledgement
// ============================================================================================================

[BsonIgnoreExtraElements]
public class WipDeviceCommand : BaseEntity
{
    [BsonElement("command_no")]
    public string CommandNo { get; set; } = null!;

    /// <summary>Blink or Read.</summary>
    [BsonElement("command")]
    public string Command { get; set; } = "Blink";

    [BsonElement("carrier_id")]
    public string CarrierId { get; set; } = null!;

    [BsonElement("tracker_id")]
    public string? TrackerId { get; set; }

    /// <summary>Sent, Acknowledged, No Response or Not Supported (no IoT command service).</summary>
    [BsonElement("state")]
    public string State { get; set; } = "Sent";

    [BsonElement("sent_at")]
    public DateTime SentAt { get; set; }

    [BsonElement("acknowledged_at")]
    public DateTime? AcknowledgedAt { get; set; }

    [BsonElement("note")]
    public string? Note { get; set; }

    /// <summary>Station / location reported by an acknowledged RFID read.</summary>
    [BsonElement("reported_location")]
    public string? ReportedLocation { get; set; }
}
