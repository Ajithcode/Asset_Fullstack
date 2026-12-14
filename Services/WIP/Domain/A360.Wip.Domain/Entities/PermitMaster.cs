using MongoDB.Bson.Serialization.Attributes;
using A360.Domain.Entities;

namespace A360.Wip.Domain.Entities;

/// <summary>
/// A work permit (e.g. PRM-2026-0145 Hot Work – Pipe Welding) for a Job Order, at a location, valid between two times.
/// Its compliance checklist (gas test, fire watch, LOTO, …) gives the Compliance %: the share of checks done.
/// Lifecycle: Pending → In Progress (checks under way) → Active (issued; needs every check done) ⇄ Suspended → Closed;
/// it can be Cancelled while open. An open permit past its Valid To shows as Expired.
/// </summary>
[BsonIgnoreExtraElements]
public class PermitMaster : BaseEntity
{
    /// <summary>Permit No., PRM-YYYY-NNNN.</summary>
    [BsonElement("permit_id")]
    public string PermitId { get; set; } = null!;

    [BsonElement("permit_title")]
    public string? PermitTitle { get; set; }

    /// <summary>Hot Work Permit, Work at Height, Confined Space, Electrical Permit, Lifting Permit, …</summary>
    [BsonElement("permit_type")]
    public string? PermitType { get; set; }

    /// <summary>Health &amp; Safety, HSE / Site Safety, Regulatory, Safety / LOTO, Operations / HSE, …</summary>
    [BsonElement("compliance_category")]
    public string? ComplianceCategory { get; set; }

    /// <summary>The Job Order's id.</summary>
    [BsonElement("job_id")]
    public string? JobId { get; set; }

    [BsonElement("job_order_no")]
    public string? JobOrderNo { get; set; }

    [BsonElement("job_name")]
    public string? JobName { get; set; }

    [BsonElement("location_id")]
    public string? LocationId { get; set; }

    [BsonElement("location_name")]
    public string? LocationName { get; set; }

    [BsonElement("valid_from")]
    public DateTime? ValidFrom { get; set; }

    [BsonElement("valid_to")]
    public DateTime? ValidTo { get; set; }

    [BsonElement("permit_owner_id")]
    public string? PermitOwnerId { get; set; }

    [BsonElement("permit_owner_name")]
    public string? PermitOwnerName { get; set; }

    [BsonElement("description")]
    public string? Description { get; set; }

    [BsonElement("checklist")]
    public List<PermitCheck> Checklist { get; set; } = [];

    /// <summary>Checks done ÷ checks (100 when there are none); kept up to date on every save.</summary>
    [BsonElement("compliance_percent")]
    public double CompliancePercent { get; set; }

    [BsonElement("issued_by")]
    public string? IssuedBy { get; set; }

    [BsonElement("approved_by")]
    public string? ApprovedBy { get; set; }

    [BsonElement("activated_at")]
    public DateTime? ActivatedAt { get; set; }

    [BsonElement("closed_by")]
    public string? ClosedBy { get; set; }

    [BsonElement("closed_at")]
    public DateTime? ClosedAt { get; set; }

    [BsonElement("closure_remarks")]
    public string? ClosureRemarks { get; set; }

    [BsonElement("history")]
    public List<PermitHistoryEntry> History { get; set; } = [];

    [BsonElement("document_attachment")]
    public string? DocumentAttachment { get; set; }

    [BsonElement("asset_id")]
    public string? AssetId { get; set; }

    [BsonElement("asset_name")]
    public string? AssetName { get; set; }

    [BsonElement("deleted_at")]
    public DateTime? DeletedAt { get; set; }
}

[BsonIgnoreExtraElements]
public class PermitCheck
{
    [BsonElement("sequence")]
    public int Sequence { get; set; }

    [BsonElement("item")]
    public string Item { get; set; } = null!;

    [BsonElement("is_done")]
    public bool IsDone { get; set; }

    [BsonElement("done_by")]
    public string? DoneBy { get; set; }

    [BsonElement("done_at")]
    public DateTime? DoneAt { get; set; }

    [BsonElement("remarks")]
    public string? Remarks { get; set; }
}

[BsonIgnoreExtraElements]
public class PermitHistoryEntry
{
    [BsonElement("action")]
    public string Action { get; set; } = null!;

    [BsonElement("status")]
    public string? Status { get; set; }

    [BsonElement("by")]
    public string? By { get; set; }

    [BsonElement("at")]
    public DateTime At { get; set; }

    [BsonElement("notes")]
    public string? Notes { get; set; }
}

public static class PermitStatuses
{
    public const string Pending = "Pending";
    public const string InProgress = "In Progress";
    public const string Active = "Active";
    public const string Suspended = "Suspended";
    public const string Closed = "Closed";
    public const string Cancelled = "Cancelled";

    /// <summary>Shown, never stored: an open permit past its Valid To.</summary>
    public const string Expired = "Expired";

    public static readonly string[] Stored = [Pending, InProgress, Active, Suspended, Closed, Cancelled];

    /// <summary>Statuses that can still expire.</summary>
    public static readonly string[] Open = [Pending, InProgress, Active, Suspended];

    public static readonly string[] All = [Pending, InProgress, Active, Suspended, Expired, Closed, Cancelled];

    public static string? Normalize(string? value)
    {
        var text = value?.Trim().Replace("_", " ").Replace("-", " ");
        return All.FirstOrDefault(s => string.Equals(s, text, StringComparison.OrdinalIgnoreCase)
            || string.Equals(s.Replace(" ", string.Empty), text, StringComparison.OrdinalIgnoreCase));
    }

    public static string Effective(PermitMaster permit, DateTime now)
    {
        var stored = Normalize(permit.Status) is { } s && Stored.Contains(s) ? s : Pending;
        return Open.Contains(stored) && permit.ValidTo is { } to && to < now ? Expired : stored;
    }
}

public static class PermitDefaults
{
    public const string NumberPrefix = "PRM-";

    public static readonly string[] Types =
        ["Hot Work Permit", "Work at Height", "Confined Space", "Electrical Permit", "Lifting Permit", "Cold Work Permit", "Excavation Permit"];

    public static readonly string[] Categories =
        ["Health & Safety", "HSE / Site Safety", "Regulatory", "Safety / LOTO", "Operations / HSE", "Environmental"];

    public const string DefaultType = "Hot Work Permit";

    public static string DefaultCategory(string? type) => type?.Trim().ToLowerInvariant() switch
    {
        "work at height" => "HSE / Site Safety",
        "confined space" => "Regulatory",
        "electrical permit" => "Safety / LOTO",
        "lifting permit" => "Operations / HSE",
        "excavation permit" => "HSE / Site Safety",
        _ => "Health & Safety"
    };

    /// <summary>The checks a new permit of this type starts with.</summary>
    public static string[] DefaultChecklist(string? type) => type?.Trim().ToLowerInvariant() switch
    {
        "hot work permit" => ["Gas test done", "Fire extinguisher at site", "Fire watch assigned", "Combustibles removed or covered"],
        "work at height" => ["Harness and lanyard inspected", "Anchor points verified", "Scaffold / ladder tagged safe", "Area below barricaded"],
        "confined space" => ["Atmosphere tested", "Ventilation in place", "Standby attendant assigned", "Rescue plan reviewed"],
        "electrical permit" => ["Isolation / LOTO applied", "Zero energy verified", "Locks and tags recorded", "Authorised electrician assigned"],
        "lifting permit" => ["Lift plan approved", "Crane and gear certified", "Exclusion zone set", "Banksman assigned"],
        "excavation permit" => ["Underground services located", "Shoring / sloping in place", "Barricades placed"],
        _ => ["Hazards identified", "PPE checked", "Work area isolated"]
    };

    /// <summary>Renumbers the checks and recomputes the Compliance %.</summary>
    public static void Recalculate(PermitMaster permit)
    {
        var sequence = 1;

        foreach (var check in permit.Checklist)
        {
            check.Sequence = sequence++;
        }

        permit.CompliancePercent = permit.Checklist.Count == 0
            ? 100
            : Math.Round(100.0 * permit.Checklist.Count(c => c.IsDone) / permit.Checklist.Count, 1);
    }
}
