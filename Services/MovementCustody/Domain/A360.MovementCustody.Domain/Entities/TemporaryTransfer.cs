using MongoDB.Bson.Serialization.Attributes;
using A360.Domain.Entities;

namespace A360.MovementCustody.Domain.Entities;

/// <summary>
/// A temporary asset transfer (short-term loan): one asset lent to a site, department, project or external party
/// until an expected return date. Saving it creates a linked Movement Request (MR-…) that carries the approval;
/// the transfer follows that request: Requested → Approved (or Rejected) → Active (issued) → Return Initiated →
/// Returned. The status is BaseEntity.Status (see <see cref="TemporaryTransferStatus"/>); "Overdue" is worked out when read.
/// </summary>
[BsonIgnoreExtraElements]
public sealed class TemporaryTransfer : BaseEntity
{
    // e.g. "TT-2026-0153": the count restarts every year.
    [BsonElement("transfer_number")]
    public string TransferNumber { get; set; } = string.Empty;

    // Inter-site, Intra-site, Department, Project, External (see TemporaryTransferTypes).
    [BsonElement("transfer_type")]
    public string TransferType { get; set; } = string.Empty;

    // Snapshot of the asset (Assets module) when requested.
    [BsonElement("asset")]
    public TransferAsset Asset { get; set; } = new();

    // Where the asset was when requested (Current Location, else the asset register).
    [BsonElement("from_location")]
    public TransferLocation FromLocation { get; set; } = new();

    [BsonElement("destination")]
    public TransferDestination Destination { get; set; } = new();

    [BsonElement("borrower")]
    public TransferBorrower Borrower { get; set; } = new();

    // Dates only (midnight UTC); the loan runs to the end of ExpectedReturnDate.
    [BsonElement("start_date")]
    public DateTime StartDate { get; set; }

    [BsonElement("expected_return_date")]
    public DateTime ExpectedReturnDate { get; set; }

    [BsonElement("purpose")]
    public string Purpose { get; set; } = string.Empty;

    [BsonElement("generate_gate_pass")]
    public bool GenerateGatePass { get; set; }

    // Issued with the asset when GenerateGatePass is set.
    [BsonElement("gate_pass")]
    public TransferGatePass? GatePass { get; set; }

    // The Movement Request that carries the approval (Asset Movement).
    [BsonElement("movement_id")]
    public string MovementId { get; set; } = string.Empty;

    [BsonElement("movement_number")]
    public string MovementNumber { get; set; } = string.Empty;

    [BsonElement("movement_type")]
    public string MovementType { get; set; } = string.Empty;

    [BsonElement("requested_by")]
    public string? RequestedBy { get; set; }

    [BsonElement("requested_at")]
    public DateTime? RequestedAt { get; set; }

    [BsonElement("approved_by")]
    public string? ApprovedBy { get; set; }

    [BsonElement("approved_at")]
    public DateTime? ApprovedAt { get; set; }

    [BsonElement("rejection_reason")]
    public string? RejectionReason { get; set; }

    [BsonElement("issued_by")]
    public string? IssuedBy { get; set; }

    [BsonElement("issued_at")]
    public DateTime? IssuedAt { get; set; }

    [BsonElement("condition_out")]
    public string? ConditionOut { get; set; }

    [BsonElement("return_initiated_by")]
    public string? ReturnInitiatedBy { get; set; }

    [BsonElement("return_initiated_at")]
    public DateTime? ReturnInitiatedAt { get; set; }

    [BsonElement("returned_by")]
    public string? ReturnedBy { get; set; }

    [BsonElement("returned_at")]
    public DateTime? ReturnedAt { get; set; }

    [BsonElement("condition_in")]
    public string? ConditionIn { get; set; }

    [BsonElement("return_remarks")]
    public string? ReturnRemarks { get; set; }

    [BsonElement("cancelled_by")]
    public string? CancelledBy { get; set; }

    [BsonElement("cancelled_at")]
    public DateTime? CancelledAt { get; set; }

    [BsonElement("cancel_reason")]
    public string? CancelReason { get; set; }

    // The extension asked for and not yet decided ("Ext. requested").
    [BsonElement("pending_extension")]
    public TransferExtension? PendingExtension { get; set; }

    // Decided extensions, oldest first.
    [BsonElement("extensions")]
    public List<TransferExtension> Extensions { get; set; } = [];
}

public sealed class TransferAsset
{
    [BsonElement("asset_id")]
    public string AssetId { get; set; } = string.Empty;

    [BsonElement("asset_code")]
    public string? AssetCode { get; set; }

    [BsonElement("asset_tag")]
    public string? AssetTag { get; set; }

    [BsonElement("asset_name")]
    public string? AssetName { get; set; }

    [BsonElement("serial_number")]
    public string? SerialNumber { get; set; }

    [BsonElement("category")]
    public string? Category { get; set; }

    [BsonElement("asset_type")]
    public string? AssetType { get; set; }
}

public sealed class TransferLocation
{
    [BsonElement("site_id")]
    public string? SiteId { get; set; }

    [BsonElement("site_name")]
    public string? SiteName { get; set; }

    [BsonElement("building_name")]
    public string? BuildingName { get; set; }

    [BsonElement("floor_name")]
    public string? FloorName { get; set; }

    [BsonElement("zone_id")]
    public string? ZoneId { get; set; }

    [BsonElement("zone_name")]
    public string? ZoneName { get; set; }

    [BsonElement("location_path")]
    public string? LocationPath { get; set; }

    // Tracking (live position), Verification or Asset Register.
    [BsonElement("source")]
    public string? Source { get; set; }
}

/// <summary>Where the asset goes: a site (and zone), a department, a project or an external party.</summary>
public sealed class TransferDestination
{
    // Site, Department, Project, External Party (see TransferDestinationTypes).
    [BsonElement("type")]
    public string Type { get; set; } = string.Empty;

    [BsonElement("site_id")]
    public string? SiteId { get; set; }

    [BsonElement("site_name")]
    public string? SiteName { get; set; }

    [BsonElement("zone_id")]
    public string? ZoneId { get; set; }

    [BsonElement("zone_name")]
    public string? ZoneName { get; set; }

    [BsonElement("department_id")]
    public string? DepartmentId { get; set; }

    [BsonElement("department_name")]
    public string? DepartmentName { get; set; }

    [BsonElement("project_id")]
    public string? ProjectId { get; set; }

    [BsonElement("project_code")]
    public string? ProjectCode { get; set; }

    [BsonElement("project_name")]
    public string? ProjectName { get; set; }

    // Supplier / contractor from Master Data, when the party is registered there.
    [BsonElement("party_id")]
    public string? PartyId { get; set; }

    [BsonElement("party_name")]
    public string? PartyName { get; set; }

    // "Central Warehouse › Zone A", "Project Orion", "Al Naboodah Contracting (Contractor)".
    [BsonElement("label")]
    public string Label { get; set; } = string.Empty;
}

public sealed class TransferBorrower
{
    // Employee (a user in User Management) or External.
    [BsonElement("type")]
    public string Type { get; set; } = string.Empty;

    [BsonElement("user_id")]
    public string? UserId { get; set; }

    [BsonElement("name")]
    public string Name { get; set; } = string.Empty;

    [BsonElement("department")]
    public string? Department { get; set; }

    [BsonElement("email")]
    public string? Email { get; set; }

    [BsonElement("phone")]
    public string? Phone { get; set; }

    [BsonElement("company")]
    public string? Company { get; set; }
}

/// <summary>A returnable gate pass: lets the asset leave and is closed when it comes back.</summary>
public sealed class TransferGatePass
{
    // e.g. "GP-2026-0042".
    [BsonElement("number")]
    public string Number { get; set; } = string.Empty;

    [BsonElement("issued_at")]
    public DateTime IssuedAt { get; set; }

    [BsonElement("valid_until")]
    public DateTime ValidUntil { get; set; }

    // Open while the asset is out, Closed when returned, Void when the transfer was cancelled.
    [BsonElement("status")]
    public string Status { get; set; } = TransferGatePassStatus.Open;

    [BsonElement("closed_at")]
    public DateTime? ClosedAt { get; set; }
}

public sealed class TransferExtension
{
    [BsonElement("previous_return_date")]
    public DateTime PreviousReturnDate { get; set; }

    [BsonElement("requested_return_date")]
    public DateTime RequestedReturnDate { get; set; }

    [BsonElement("reason")]
    public string Reason { get; set; } = string.Empty;

    [BsonElement("requested_by")]
    public string? RequestedBy { get; set; }

    [BsonElement("requested_at")]
    public DateTime RequestedAt { get; set; }

    // Pending, Approved, Rejected.
    [BsonElement("status")]
    public string Status { get; set; } = TransferExtensionStatus.Pending;

    [BsonElement("decided_by")]
    public string? DecidedBy { get; set; }

    [BsonElement("decided_at")]
    public DateTime? DecidedAt { get; set; }

    [BsonElement("remarks")]
    public string? Remarks { get; set; }
}

public static class TemporaryTransferStatus
{
    public const string Requested = "Requested";
    public const string Approved = "Approved";
    public const string Active = "Active";
    public const string ReturnInitiated = "Return Initiated";
    public const string Returned = "Returned";
    public const string Rejected = "Rejected";
    public const string Cancelled = "Cancelled";

    // Worked out when read: Active or Return Initiated past the expected return date.
    public const string Overdue = "Overdue";

    public static readonly IReadOnlyList<string> All = [Requested, Approved, Active, ReturnInitiated, Returned, Rejected, Cancelled];

    /// <summary>The asset is promised or out: no check-out, reservation or other transfer may take it.</summary>
    public static readonly IReadOnlyList<string> Holding = [Requested, Approved, Active, ReturnInitiated];

    /// <summary>The asset is with the borrower.</summary>
    public static readonly IReadOnlyList<string> Out = [Active, ReturnInitiated];

    public static bool IsClosed(string? status) => status is Returned or Rejected or Cancelled;
}

public static class TemporaryTransferTypes
{
    public const string InterSite = "Inter-site";
    public const string IntraSite = "Intra-site";
    public const string Department = "Department";
    public const string Project = "Project";
    public const string External = "External";

    public static readonly IReadOnlyList<string> All = [InterSite, IntraSite, Department, Project, External];
}

public static class TransferDestinationTypes
{
    public const string Site = "Site";
    public const string Department = "Department";
    public const string Project = "Project";
    public const string ExternalParty = "External Party";

    public static readonly IReadOnlyList<string> All = [Site, Department, Project, ExternalParty];
}

public static class TransferBorrowerTypes
{
    public const string Employee = "Employee";
    public const string External = "External";

    public static readonly IReadOnlyList<string> All = [Employee, External];
}

public static class TransferGatePassStatus
{
    public const string Open = "Open";
    public const string Closed = "Closed";
    public const string Void = "Void";
}

public static class TransferExtensionStatus
{
    public const string Pending = "Pending";
    public const string Approved = "Approved";
    public const string Rejected = "Rejected";
}
