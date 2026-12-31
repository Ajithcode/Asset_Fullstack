using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.AuditCompliance.Domain.AssetAudit;

/// <summary>Saved only when nobody else saved it in between (see the repositories' SaveAsync).</summary>
public abstract class VersionedEntity : BaseEntity
{
    [BsonElement("version")] public int Version { get; set; }
}

public static class CampaignStatuses
{
    public const string Planned = "Planned";
    public const string InProgress = "In Progress";
    public const string Completed = "Completed";
    public const string Draft = "Draft";

    /// <summary>Shown for a campaign in progress past its end date; never stored.</summary>
    public const string Overdue = "Overdue";

    public static readonly string[] All = [Planned, InProgress, Completed, Overdue, Draft];
}

public static class ClosureStates
{
    public const string Pending = "Pending Approval";
    public const string Closed = "Closed";
    public const string Rejected = "Rejected";
}

/// <summary>An audit campaign: what is audited, where, when and by whom, and how it was closed.</summary>
[BsonIgnoreExtraElements]
public sealed class AuditCampaign : VersionedEntity
{
    /// <summary>e.g. "AUD-2026-003".</summary>
    [BsonElement("code")] public string Code { get; set; } = string.Empty;
    [BsonElement("name")] public string Name { get; set; } = string.Empty;
    [BsonElement("type")] public string Type { get; set; } = string.Empty;

    /// <summary>Asset categories as typed on the form, e.g. "IT, Office, AV" or "All Assets".</summary>
    [BsonElement("scope")] public string Scope { get; set; } = string.Empty;

    /// <summary>Sites as typed on the form, e.g. "Riverside Plant, Tech Park Office" or "All Locations".</summary>
    [BsonElement("locations")] public string Locations { get; set; } = string.Empty;
    [BsonElement("start")] public DateTime Start { get; set; }
    [BsonElement("end")] public DateTime End { get; set; }
    [BsonElement("owner")] public string? Owner { get; set; }
    [BsonElement("approvers")] public string? Approvers { get; set; }
    [BsonElement("notes")] public string? Notes { get; set; }

    /// <summary>Verified ÷ checked × 100 when completed; null when nothing was checked.</summary>
    [BsonElement("accuracy")] public double? Accuracy { get; set; }
    [BsonElement("started_at")] public DateTime? StartedAt { get; set; }
    [BsonElement("completed_at")] public DateTime? CompletedAt { get; set; }

    /// <summary>Who is verifying offline; nobody else may record results meanwhile.</summary>
    [BsonElement("checked_out_by")] public string? CheckedOutBy { get; set; }
    [BsonElement("checked_out_at")] public DateTime? CheckedOutAt { get; set; }

    [BsonElement("closure_state")] public string ClosureState { get; set; } = ClosureStates.Pending;
    [BsonElement("closure_remarks")] public string? ClosureRemarks { get; set; }
    [BsonElement("closed_by")] public string? ClosedBy { get; set; }
    [BsonElement("closed_at")] public DateTime? ClosedAt { get; set; }
    [BsonElement("closed_assets")] public int ClosedAssets { get; set; }
    [BsonElement("closed_matched")] public int ClosedMatched { get; set; }
    [BsonElement("closed_variances")] public int ClosedVariances { get; set; }
}

public static class FindingStatuses
{
    public const string Open = "Open";
    public const string InProgress = "In Progress";
    public const string Resolved = "Resolved";
    public static readonly string[] All = [Open, InProgress, Resolved];
    public static readonly string[] Severities = ["High", "Medium", "Low"];
}

/// <summary>Something found by a campaign that needs action. Status is <see cref="BaseEntity.Status"/>.</summary>
[BsonIgnoreExtraElements]
public sealed class AuditFinding : VersionedEntity
{
    [BsonElement("number")] public string Number { get; set; } = string.Empty;
    [BsonElement("campaign_id")] public string CampaignId { get; set; } = string.Empty;
    [BsonElement("campaign_code")] public string CampaignCode { get; set; } = string.Empty;
    [BsonElement("finding")] public string Finding { get; set; } = string.Empty;
    [BsonElement("severity")] public string Severity { get; set; } = "Medium";
    [BsonElement("action")] public string? Action { get; set; }
    [BsonElement("owner")] public string? Owner { get; set; }
    [BsonElement("due")] public DateTime Due { get; set; }

    /// <summary>What raised it, for findings the service adds itself; one per campaign.</summary>
    [BsonElement("source")] public string? Source { get; set; }
}

/// <summary>The Settings dialogs of Audit Campaigns and Approval / Closure; one record per client.</summary>
[BsonIgnoreExtraElements]
public sealed class AssetAuditSettings : VersionedEntity
{
    [BsonElement("reminders")] public bool Reminders { get; set; } = true;
    [BsonElement("photo_evidence")] public bool PhotoEvidence { get; set; } = true;
    [BsonElement("auto_close")] public bool AutoClose { get; set; }
    [BsonElement("tolerance")] public double Tolerance { get; set; } = 2;
    [BsonElement("require_remarks")] public bool RequireRemarks { get; set; }
    [BsonElement("notify_owners")] public bool NotifyOwners { get; set; } = true;
    [BsonElement("auto_adjust")] public bool AutoAdjust { get; set; } = true;
}
