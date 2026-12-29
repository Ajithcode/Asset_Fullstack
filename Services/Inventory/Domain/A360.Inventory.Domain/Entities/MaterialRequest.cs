using MongoDB.Bson.Serialization.Attributes;
using A360.Domain.Entities;

namespace A360.Inventory.Domain.Entities;

/// <summary>
/// A request for material against a maintenance work order (MR-WO-0412) or a WIP job (MR-WIP-0217). Approving it
/// posts an Issue or a Reservation on the stock ledger against the work order / job.
/// </summary>
public class MaterialRequest : BaseEntity
{
    [BsonElement("request_number")]
    public string RequestNumber { get; set; } = null!;

    /// <summary>WO or WIP (<see cref="IntegrationSources"/>).</summary>
    [BsonElement("source")]
    public string Source { get; set; } = IntegrationSources.WorkOrder;

    /// <summary>WO-0032 / WIP-000352.</summary>
    [BsonElement("reference_number")]
    public string ReferenceNumber { get; set; } = null!;

    [BsonElement("reference_id")]
    public string? ReferenceId { get; set; }

    /// <summary>Work orders: the asset and job, e.g. "AST-0007 belt replacement".</summary>
    [BsonElement("asset_job")]
    public string? AssetJob { get; set; }

    /// <summary>WIP: the stage, e.g. "Stage 2".</summary>
    [BsonElement("stage")]
    public string? Stage { get; set; }

    /// <summary>WIP: the work cell, e.g. "Line 3 – Assembly".</summary>
    [BsonElement("work_cell")]
    public string? WorkCell { get; set; }

    [BsonElement("item_id")]
    public string ItemId { get; set; } = null!;

    [BsonElement("item_code")]
    public string ItemCode { get; set; } = null!;

    [BsonElement("item_name")]
    public string? ItemName { get; set; }

    [BsonElement("uom")]
    public string? Uom { get; set; }

    [BsonElement("quantity")]
    public double Quantity { get; set; }

    [BsonElement("unit_cost")]
    public double UnitCost { get; set; }

    /// <summary>Issue or Reservation (<see cref="MaterialPostTypes"/>).</summary>
    [BsonElement("post_as")]
    public string PostAs { get; set; } = MaterialPostTypes.Issue;

    /// <summary>Where to take it from; picked from the stock when left blank.</summary>
    [BsonElement("warehouse_id")]
    public string? WarehouseId { get; set; }

    [BsonElement("bin_id")]
    public string? BinId { get; set; }

    [BsonElement("batch_no")]
    public string? BatchNo { get; set; }

    [BsonElement("required_by")]
    public DateTime? RequiredBy { get; set; }

    [BsonElement("requested_by")]
    public string? RequestedBy { get; set; }

    [BsonElement("request_date")]
    public DateTime RequestDate { get; set; }

    /// <summary>Pending, Approved, Rejected (<see cref="MaterialRequestStatuses"/>).</summary>
    [BsonElement("request_status")]
    public string RequestStatus { get; set; } = MaterialRequestStatuses.Pending;

    [BsonElement("decided_by")]
    public string? DecidedBy { get; set; }

    [BsonElement("decided_at")]
    public DateTime? DecidedAt { get; set; }

    [BsonElement("decision_comment")]
    public string? DecisionComment { get; set; }

    [BsonElement("transaction_id")]
    public string? TransactionId { get; set; }

    [BsonElement("transaction_number")]
    public string? TransactionNumber { get; set; }

    [BsonElement("reservation_id")]
    public string? ReservationId { get; set; }

    [BsonElement("reservation_number")]
    public string? ReservationNumber { get; set; }

    /// <summary>Approved while automatic stock updates were off: nothing is posted until it is completed.</summary>
    [BsonElement("posting_pending")]
    public bool PostingPending { get; set; }

    /// <summary>The calling system's id for the request; the same one twice returns the first request.</summary>
    [BsonElement("external_reference")]
    public string? ExternalReference { get; set; }

    [BsonElement("remarks")]
    public string? Remarks { get; set; }
}

public static class IntegrationSources
{
    public const string WorkOrder = "WO";
    public const string Wip = "WIP";

    public static readonly string[] All = [WorkOrder, Wip];

    /// <summary>The ledger's reference type and source module for each source.</summary>
    public static (string ReferenceType, string SourceModule) Ledger(string source) =>
        source == Wip ? ("WIP Job", "WIP") : ("Work Order", "Maintenance");

    public static string? Parse(string? text)
    {
        var key = new string((text ?? "").Where(char.IsLetter).ToArray()).ToLowerInvariant();
        return key switch
        {
            "wo" or "workorder" or "maintenance" or "maintenanceworkorder" => WorkOrder,
            "wip" or "wipjob" or "joborder" or "job" or "workinprogress" or "operations" or "production" => Wip,
            _ => null,
        };
    }

    /// <summary>Which source a ledger entry belongs to, from its reference type, source module or reference number.</summary>
    public static string? Of(string? referenceType, string? sourceModule, string? referenceNumber) =>
        Parse(referenceType) ?? Parse(sourceModule)
        ?? (referenceNumber?.StartsWith("WIP-", StringComparison.OrdinalIgnoreCase) == true ? Wip
            : referenceNumber?.StartsWith("WO-", StringComparison.OrdinalIgnoreCase) == true ? WorkOrder : null);
}

public static class MaterialPostTypes
{
    public const string Issue = "Issue";
    public const string Reservation = "Reservation";

    public static readonly string[] All = [Issue, Reservation];
}

public static class MaterialRequestStatuses
{
    public const string Pending = "Pending";
    public const string Approved = "Approved";
    public const string Rejected = "Rejected";

    public static readonly string[] All = [Pending, Approved, Rejected];
}

/// <summary>The Integration Transactions tab's types and statuses.</summary>
public static class IntegrationTransactionTypes
{
    public const string Issue = "Issue";
    public const string Reservation = "Reservation";
    public const string Consumption = "Consumption";
    public const string Return = "Return (Unused)";

    public static readonly string[] All = [Issue, Reservation, Consumption, Return];
    public static readonly string[] Statuses = ["Pending", "Completed", "Reserved", "Issued", "Released", "Returned", "Reversed"];
}
