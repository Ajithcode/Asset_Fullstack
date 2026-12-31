using A360.AuditCompliance.Domain.AssetAudit;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.AuditCompliance.Domain.ComplianceManagement;

/// <summary>What every record of Compliance Management has: its number or code, where it belongs, its files and its history.</summary>
public abstract class ComplianceRecord : VersionedEntity
{
    /// <summary>The number or code people know it by, e.g. "PER-2026-0145" or "ISO 9001".</summary>
    [BsonElement("code")] public string Code { get; set; } = string.Empty;

    /// <summary>The code in capitals: unique per client whatever way it is typed.</summary>
    [BsonElement("code_key")] public string CodeKey { get; set; } = string.Empty;

    /// <summary>The site it belongs to; no site name means it concerns the whole company.</summary>
    [BsonElement("site_id")] public string? SiteId { get; set; }
    [BsonElement("site_name")] public string? SiteName { get; set; }

    /// <summary>The register's category of the asset it is about; null when that isn't a registered asset.</summary>
    [BsonElement("asset_category")] public string? AssetCategory { get; set; }
    [BsonElement("documents")] public List<ComplianceDocument> Documents { get; set; } = [];
    [BsonElement("assets")] public List<LinkedAsset> Assets { get; set; } = [];

    /// <summary>Newest first.</summary>
    [BsonElement("history")] public List<ComplianceEvent> History { get; set; } = [];

    /// <summary>The date and step the last reminder was about, so that each is sent once.</summary>
    [BsonElement("reminded")] public string? Reminded { get; set; }

    [BsonIgnore] public abstract string Title { get; }
}

[BsonIgnoreExtraElements]
public sealed class ComplianceEvent
{
    [BsonElement("at")] public DateTime At { get; set; }
    [BsonElement("text")] public string Text { get; set; } = string.Empty;
    [BsonElement("by")] public string? By { get; set; }
}

/// <summary>A file kept by the Media service.</summary>
[BsonIgnoreExtraElements]
public sealed class ComplianceDocument
{
    [BsonElement("id")] public string Id { get; set; } = string.Empty;
    [BsonElement("name")] public string Name { get; set; } = string.Empty;
    [BsonElement("url")] public string Url { get; set; } = string.Empty;
    [BsonElement("size")] public long? Size { get; set; }
    [BsonElement("uploaded_by")] public string? UploadedBy { get; set; }
    [BsonElement("uploaded_at")] public DateTime UploadedAt { get; set; }
}

/// <summary>An asset of the register an authority, standard or certificate applies to.</summary>
[BsonIgnoreExtraElements]
public sealed class LinkedAsset
{
    [BsonElement("asset_id")] public string AssetId { get; set; } = string.Empty;
    [BsonElement("status")] public string? Status { get; set; }
    [BsonElement("covered")] public bool Covered { get; set; } = true;
}

/// <summary>The Settings dialogs of the submodules; one record per client.</summary>
[BsonIgnoreExtraElements]
public sealed class ComplianceSettings : VersionedEntity
{
    [BsonElement("show_inactive")] public bool ShowInactive { get; set; } = true;
    [BsonElement("obligation_reminder_days")] public int ObligationReminderDays { get; set; } = 30;
    [BsonElement("email_digest")] public bool EmailDigest { get; set; } = true;

    [BsonElement("review_window")] public int ReviewWindow { get; set; } = 30;
    [BsonElement("hide_retired")] public bool HideRetired { get; set; }
    [BsonElement("auto_check")] public bool AutoCheck { get; set; } = true;

    [BsonElement("expiring_window")] public int ExpiringWindow { get; set; } = 90;
    [BsonElement("certificate_reminder_days")] public int CertificateReminderDays { get; set; } = 60;
    [BsonElement("auto_renewal_task")] public bool AutoRenewalTask { get; set; } = true;

    [BsonElement("lead_time")] public int LeadTime { get; set; } = 30;
    [BsonElement("frequency")] public string Frequency { get; set; } = "30, 15, 7 Days";
    [BsonElement("team")] public string Team { get; set; } = "Facilities & Compliance";
    [BsonElement("auto_renewal")] public bool AutoRenewal { get; set; } = true;

    /// <summary>Expiry reminder, auto-create renewal request, notify owner and team, escalate when overdue.</summary>
    [BsonElement("alerts")] public List<bool> Alerts { get; set; } = [true, true, true, true];

    [BsonElement("corrective_reminder_days")] public int CorrectiveReminderDays { get; set; } = 3;
    [BsonElement("preventive_reminder_days")] public int PreventiveReminderDays { get; set; } = 7;
    [BsonElement("inspection_reminder_days")] public int InspectionReminderDays { get; set; } = 7;

    [BsonElement("trail_retention")] public string TrailRetention { get; set; } = "7 years";
    [BsonElement("trail_alert_security")] public bool TrailAlertSecurity { get; set; } = true;
    [BsonElement("trail_alert_failed_login")] public bool TrailAlertFailedLogin { get; set; } = true;
    [BsonElement("trail_mask_ip")] public bool TrailMaskIp { get; set; }

    [BsonElement("report_format")] public string ReportFormat { get; set; } = "PDF";
    [BsonElement("report_logo")] public bool ReportLogo { get; set; } = true;
    [BsonElement("report_email")] public bool ReportEmail { get; set; } = true;
    [BsonElement("report_keep")] public string ReportKeep { get; set; } = "12 months";
}
