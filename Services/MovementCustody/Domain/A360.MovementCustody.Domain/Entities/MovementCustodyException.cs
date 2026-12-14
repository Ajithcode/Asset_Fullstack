using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.MovementCustody.Domain.Entities;

/// <summary>
/// Something about an asset's movement or custody that needs a person: it left through an exit gate without an
/// approved movement, crossed a geofence, was lost by tracking, or was not found in an audit. Raised automatically
/// from other modules' signals; acknowledged and resolved (with a reason) by people. One open exception per
/// <see cref="DedupeKey"/>: the same signal again only counts another occurrence.
/// </summary>
[BsonIgnoreExtraElements]
public sealed class MovementCustodyException : BaseEntity
{
    [BsonElement("exception_number")]
    public string ExceptionNumber { get; set; } = string.Empty;

    [BsonElement("exception_type")]
    public string ExceptionType { get; set; } = string.Empty;

    [BsonElement("severity")]
    public string Severity { get; set; } = MovementCustodyExceptionSeverity.Medium;

    [BsonElement("asset_id")]
    public string AssetId { get; set; } = string.Empty;

    // Snapshot at detection time, as for other history records.
    [BsonElement("asset_code")]
    public string? AssetCode { get; set; }

    [BsonElement("asset_name")]
    public string? AssetName { get; set; }

    [BsonElement("title")]
    public string Title { get; set; } = string.Empty;

    [BsonElement("details")]
    public string? Details { get; set; }

    /// <summary>The module whose signal raised it, e.g. Tracking &amp; IoT, Audit &amp; Compliance.</summary>
    [BsonElement("source_module")]
    public string SourceModule { get; set; } = string.Empty;

    /// <summary>The signal: an IoT alert id, gateway / reader name, audit id.</summary>
    [BsonElement("source_reference")]
    public string? SourceReference { get; set; }

    [BsonElement("location")]
    public string? Location { get; set; }

    [BsonElement("detected_at")]
    public DateTime DetectedAt { get; set; }

    [BsonElement("last_detected_at")]
    public DateTime LastDetectedAt { get; set; }

    [BsonElement("occurrences")]
    public int Occurrences { get; set; } = 1;

    /// <summary>Open exceptions with the same key are one exception.</summary>
    [BsonElement("dedupe_key")]
    public string DedupeKey { get; set; } = string.Empty;

    /// <summary>True while Open or Acknowledged (unique per dedupe key).</summary>
    [BsonElement("active")]
    public bool Active { get; set; } = true;

    [BsonElement("related_movement_id")]
    public string? RelatedMovementId { get; set; }

    [BsonElement("related_custody_id")]
    public string? RelatedCustodyId { get; set; }

    [BsonElement("acknowledged_by")]
    public string? AcknowledgedBy { get; set; }

    [BsonElement("acknowledged_at")]
    public DateTime? AcknowledgedAt { get; set; }

    [BsonElement("resolved_by")]
    public string? ResolvedBy { get; set; }

    [BsonElement("resolved_at")]
    public DateTime? ResolvedAt { get; set; }

    [BsonElement("resolution")]
    public string? Resolution { get; set; }

    [BsonElement("site_id")]
    public string? SiteId { get; set; }

    [BsonElement("site_name")]
    public string? SiteName { get; set; }

    // e.g. "GPS tracker GPS-1A22B0", "Check-Out service", "Cycle count (handheld RFID)".
    [BsonElement("detected_by")]
    public string? DetectedBy { get; set; }

    // FD (field device), BE (backend), FE (user entered), LM (linked module).
    [BsonElement("sources")]
    public List<string> Sources { get; set; } = [];

    // Where the asset should be (assigned / authorized) and where it was seen; Location keeps the observed one too.
    [BsonElement("expected_location")]
    public string? ExpectedLocation { get; set; }

    [BsonElement("observed_location")]
    public string? ObservedLocation { get; set; }

    // The transaction behind the exception: Gate Pass, Check-Out, Reservation, Asset Movement, Custody Record, Temporary Transfer.
    [BsonElement("linked_type")]
    public string? LinkedType { get; set; }

    [BsonElement("linked_id")]
    public string? LinkedId { get; set; }

    [BsonElement("linked_number")]
    public string? LinkedNumber { get; set; }

    // e.g. "expired".
    [BsonElement("linked_note")]
    public string? LinkedNote { get; set; }

    [BsonElement("current_custodian")]
    public Custodian? CurrentCustodian { get; set; }

    // A user (User Management) or a team / desk, e.g. "Security Desk – Riverside Plant".
    [BsonElement("assigned_to")]
    public ExceptionAssignee? AssignedTo { get; set; }

    [BsonElement("assigned_by")]
    public string? AssignedBy { get; set; }

    [BsonElement("assigned_at")]
    public DateTime? AssignedAt { get; set; }

    // Resolution SLA in hours, from the exception type unless set; DueAt = DetectedAt + SLA.
    [BsonElement("sla_hours")]
    public int? SlaHours { get; set; }

    [BsonElement("due_at")]
    public DateTime? DueAt { get; set; }

    [BsonElement("root_cause")]
    public string? RootCause { get; set; }

    [BsonElement("corrective_action")]
    public string? CorrectiveAction { get; set; }

    [BsonElement("closed_by")]
    public string? ClosedBy { get; set; }

    [BsonElement("closed_at")]
    public DateTime? ClosedAt { get; set; }

    // Raised by a person (POST), not by a module's signal.
    [BsonElement("manual")]
    public bool Manual { get; set; }

    // Each workflow step, oldest first.
    [BsonElement("history")]
    public List<ExceptionActivity> History { get; set; } = [];
}

public sealed class ExceptionAssignee
{
    // User or Team.
    [BsonElement("type")]
    public string Type { get; set; } = "User";

    [BsonElement("user_id")]
    public string? UserId { get; set; }

    [BsonElement("name")]
    public string Name { get; set; } = string.Empty;

    [BsonElement("department")]
    public string? Department { get; set; }

    [BsonElement("email")]
    public string? Email { get; set; }
}

public sealed class ExceptionActivity
{
    [BsonElement("at")]
    public DateTime At { get; set; }

    [BsonElement("by")]
    public string? By { get; set; }

    [BsonElement("action")]
    public string Action { get; set; } = string.Empty;

    [BsonElement("from_status")]
    public string? FromStatus { get; set; }

    [BsonElement("to_status")]
    public string? ToStatus { get; set; }

    [BsonElement("remarks")]
    public string? Remarks { get; set; }
}

/// <summary>
/// Workflow stage: Detected → Investigating → Assigned → Corrective Action → Resolved → Closed, or Dismissed (false
/// positive). "Open" and "Acknowledged", stored by earlier versions, read as Detected and Investigating.
/// </summary>
public static class MovementCustodyExceptionStatus
{
    public const string Detected = "Detected";
    public const string Investigating = "Investigating";
    public const string Assigned = "Assigned";
    public const string CorrectiveAction = "Corrective Action";
    public const string Resolved = "Resolved";
    public const string Closed = "Closed";
    public const string Dismissed = "Dismissed";

    // Earlier names, kept so existing callers compile.
    public const string Open = Detected;
    public const string Acknowledged = Investigating;

    public static readonly string[] All = [Detected, Investigating, Assigned, CorrectiveAction, Resolved, Closed, Dismissed];

    /// <summary>Stages still being worked ("All Open").</summary>
    public static readonly string[] OpenStages = [Detected, Investigating, Assigned, CorrectiveAction];

    public static readonly string[] Finished = [Resolved, Closed, Dismissed];

    /// <summary>The stage and the names it may be stored under.</summary>
    public static IReadOnlyList<string> StoredAs(string status) => status switch
    {
        Detected => [Detected, "Open"],
        Investigating => [Investigating, "Acknowledged"],
        _ => [status]
    };

    /// <summary>Standard spelling, legacy names mapped; null when not a stage.</summary>
    public static string? Normalize(string? status)
    {
        var value = status?.Trim();
        if (string.Equals(value, "Open", StringComparison.OrdinalIgnoreCase)) return Detected;
        if (string.Equals(value, "Acknowledged", StringComparison.OrdinalIgnoreCase)) return Investigating;
        return All.FirstOrDefault(item => string.Equals(item, value, StringComparison.OrdinalIgnoreCase));
    }
}

public static class MovementCustodyExceptionType
{
    public const string UnauthorizedMovement = "Unauthorized Movement";
    public const string LocationMismatch = "Location Mismatch";
    public const string RestrictedZoneEntry = "Restricted Zone Entry";
    public const string UnexpectedSiteExit = "Unexpected Site Exit";
    public const string MissingAsset = "Missing Asset";
    public const string StaleLocation = "Stale Location";
    public const string TransitDelay = "Transit Delay";
    public const string ReceiptDiscrepancy = "Receipt Discrepancy";
    public const string OverdueReturn = "Overdue Return";
    public const string UnacceptedCustody = "Unaccepted Custody";
    public const string InvalidCustodian = "Invalid Custodian";
    public const string ReservationConflict = "Reservation Conflict";
    public const string AssetDamage = "Asset Damage";
    public const string MaintenanceViolation = "Maintenance Violation";
    public const string TagMappingIssue = "Tag Mapping Issue";

    // Earlier names, kept so existing callers compile.
    public const string UnauthorizedExit = UnexpectedSiteExit;
    public const string GeofenceBreach = RestrictedZoneEntry;
    public const string LocationLost = StaleLocation;

    public static readonly string[] All = ExceptionTypeCatalogue.All.Select(item => item.Type).ToArray();

    /// <summary>Standard spelling, legacy names mapped ("Unauthorized Exit", "Geofence Breach", "Location Lost"); null when unknown.</summary>
    public static string? Normalize(string? type)
    {
        var value = type?.Trim();
        return value?.ToLowerInvariant() switch
        {
            "unauthorized exit" => UnexpectedSiteExit,
            "geofence breach" => RestrictedZoneEntry,
            "location lost" => StaleLocation,
            _ => All.FirstOrDefault(item => string.Equals(item, value, StringComparison.OrdinalIgnoreCase))
        };
    }

    /// <summary>The type and the names it may be stored under.</summary>
    public static IReadOnlyList<string> StoredAs(string type) => type switch
    {
        UnexpectedSiteExit => [UnexpectedSiteExit, "Unauthorized Exit"],
        RestrictedZoneEntry => [RestrictedZoneEntry, "Geofence Breach"],
        StaleLocation => [StaleLocation, "Location Lost"],
        _ => [type]
    };
}

/// <summary>One row of the Exception Trigger Reference.</summary>
public sealed record ExceptionTypeDefinition(
    string Type, string Trigger, IReadOnlyList<string> DetectedFrom, string DefaultSeverity, int SlaHours, bool ManualAllowed);

public static class ExceptionTypeCatalogue
{
    public static readonly IReadOnlyList<ExceptionTypeDefinition> All =
    [
        new(MovementCustodyExceptionType.UnauthorizedMovement, "Asset moved without an approved movement request or required authorization", ["FD", "BE"], MovementCustodyExceptionSeverity.Critical, 4, false),
        new(MovementCustodyExceptionType.LocationMismatch, "Observed location differs from the expected (assigned / authorized) location", ["FD", "BE", "LM"], MovementCustodyExceptionSeverity.High, 24, true),
        new(MovementCustodyExceptionType.RestrictedZoneEntry, "Asset tag detected inside a restricted zone / geofence", ["FD"], MovementCustodyExceptionSeverity.Critical, 4, false),
        new(MovementCustodyExceptionType.UnexpectedSiteExit, "Asset detected leaving the site (gate RFID portal / GPS geofence) without gate pass or dispatch", ["FD", "LM"], MovementCustodyExceptionSeverity.Critical, 4, false),
        new(MovementCustodyExceptionType.MissingAsset, "Asset not found during physical verification or audit scan", ["FE", "LM"], MovementCustodyExceptionSeverity.High, 24, true),
        new(MovementCustodyExceptionType.StaleLocation, "No valid location update within the configured freshness period", ["BE"], MovementCustodyExceptionSeverity.Medium, 48, false),
        new(MovementCustodyExceptionType.TransitDelay, "Expected arrival time of a dispatch exceeded", ["BE", "LM"], MovementCustodyExceptionSeverity.Medium, 48, false),
        new(MovementCustodyExceptionType.ReceiptDiscrepancy, "Dispatched assets differ from received assets (quantity, serial or condition)", ["FE", "LM"], MovementCustodyExceptionSeverity.High, 24, true),
        new(MovementCustodyExceptionType.OverdueReturn, "Check-out expected return time exceeded", ["BE", "LM"], MovementCustodyExceptionSeverity.Medium, 48, false),
        new(MovementCustodyExceptionType.UnacceptedCustody, "Receiver has not accepted the custody handover within the acceptance window", ["BE"], MovementCustodyExceptionSeverity.Medium, 48, false),
        new(MovementCustodyExceptionType.InvalidCustodian, "Custodian is inactive, terminated or not eligible for the asset category", ["BE", "LM"], MovementCustodyExceptionSeverity.High, 24, false),
        new(MovementCustodyExceptionType.ReservationConflict, "Overlapping booking, or reserved asset unavailable / in use at reservation start", ["BE", "LM"], MovementCustodyExceptionSeverity.Low, 72, false),
        new(MovementCustodyExceptionType.AssetDamage, "Damage recorded during handover, check-in or receipt inspection", ["FE"], MovementCustodyExceptionSeverity.High, 24, true),
        new(MovementCustodyExceptionType.MaintenanceViolation, "Asset under maintenance / locked out was issued, checked out or moved", ["BE", "LM"], MovementCustodyExceptionSeverity.Critical, 4, false),
        new(MovementCustodyExceptionType.TagMappingIssue, "Tracking tag not mapped, mapped to a retired asset, or shared by several assets", ["FD", "BE"], MovementCustodyExceptionSeverity.Medium, 48, true)
    ];

    public static ExceptionTypeDefinition? Find(string? type) =>
        MovementCustodyExceptionType.Normalize(type) is { } name ? All.FirstOrDefault(item => item.Type == name) : null;
}

public static class MovementCustodyExceptionSeverity
{
    public const string Low = "Low";
    public const string Medium = "Medium";
    public const string High = "High";
    public const string Critical = "Critical";

    public static readonly string[] All = [Low, Medium, High, Critical];
}


