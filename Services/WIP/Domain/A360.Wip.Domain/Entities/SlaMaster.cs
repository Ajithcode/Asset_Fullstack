using MongoDB.Bson.Serialization.Attributes;
using A360.Domain.Entities;

namespace A360.Wip.Domain.Entities;

/// <summary>
/// An SLA (e.g. SLA-BKD-002 Breakdown Response SLA): response and resolution targets for a type of work, the assets it
/// applies to and its priority. Status is Active or Inactive; an SLA past its expiry date shows as Expired.
/// Job templates (Job Master) point at an SLA; the job orders made from them are measured against it.
/// </summary>
/// <remarks>
/// Report Analytics reads work_type, priority, response_time_minutes and resolution_time_minutes to judge maintenance
/// work orders. work_type is therefore kept as its own optional field (e.g. Corrective, Preventive); the screen's
/// SLA Type lives in sla_type.
/// </remarks>
[BsonIgnoreExtraElements]
public class SlaMaster : BaseEntity
{
    /// <summary>The SLA Code, e.g. SLA-MNT-001.</summary>
    [BsonElement("sla_id")]
    public string SlaId { get; set; } = null!;

    [BsonElement("sla_name")]
    public string SlaName { get; set; } = null!;

    /// <summary>Maintenance, Inspection, Operations, Service Request, Safety, Quality.</summary>
    [BsonElement("sla_type")]
    public string? SlaType { get; set; }

    /// <summary>e.g. All Assets, Critical Assets, Regulatory Assets, All Equipment, Production Lines.</summary>
    [BsonElement("applicable_to")]
    public string? ApplicableTo { get; set; }

    /// <summary>The Owner department, e.g. Maintenance.</summary>
    [BsonElement("department")]
    public string? Department { get; set; }

    /// <summary>Critical, High, Medium, Low.</summary>
    [BsonElement("priority")]
    public string? Priority { get; set; }

    [BsonElement("response_time_minutes")]
    public int? ResponseTimeMinutes { get; set; }

    [BsonElement("resolution_time_minutes")]
    public int? ResolutionTimeMinutes { get; set; }

    /// <summary>The maintenance work type Report Analytics matches on; filled from the name / type on create when not sent.</summary>
    [BsonElement("work_type")]
    public string? WorkType { get; set; }

    [BsonElement("effective_from")]
    public DateTime? EffectiveFrom { get; set; }

    /// <summary>Counted under Expiring (30 Days) while Active and within 30 days.</summary>
    [BsonElement("expires_on")]
    public DateTime? ExpiresOn { get; set; }

    [BsonElement("description")]
    public string? Description { get; set; }

    [BsonElement("escalation_level_1")]
    public string? EscalationLevel1 { get; set; }

    [BsonElement("escalation_level_2")]
    public string? EscalationLevel2 { get; set; }

    [BsonElement("escalation_level_3")]
    public string? EscalationLevel3 { get; set; }

    [BsonElement("asset_id")]
    public string? AssetId { get; set; }

    [BsonElement("asset_name")]
    public string? AssetName { get; set; }

    [BsonElement("deleted_at")]
    public DateTime? DeletedAt { get; set; }
}

public static class SlaStatuses
{
    public const string Active = "Active";
    public const string Inactive = "Inactive";

    /// <summary>Shown, never stored: an SLA whose expiry date has passed.</summary>
    public const string Expired = "Expired";

    public static readonly string[] Stored = [Active, Inactive];

    public static readonly string[] All = [Active, Inactive, Expired];

    public static string? Normalize(string? value) =>
        All.FirstOrDefault(s => string.Equals(s, value?.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>The status to show: Expired once the expiry date has passed, else the stored status (Active when unset).</summary>
    public static string Effective(SlaMaster sla, DateTime now) =>
        sla.ExpiresOn is { } expires && expires < now
            ? Expired
            : Stored.FirstOrDefault(s => string.Equals(s, sla.Status?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? Active;
}

public static class SlaDefaults
{
    public const string Prefix = "SLA-";

    public static readonly string[] Types = ["Maintenance", "Inspection", "Operations", "Service Request", "Safety", "Quality"];

    public static readonly string[] ApplicableTo = ["All Assets", "Critical Assets", "Regulatory Assets", "All Equipment", "Production Lines"];

    public static readonly string[] Priorities = ["Critical", "High", "Medium", "Low"];

    public static readonly string[] Departments = ["Maintenance", "Operations", "Quality", "Production", "HSE", "Customer Service"];

    public const string DefaultType = "Maintenance";
    public const string DefaultApplicableTo = "All Assets";
    public const string DefaultPriority = "Medium";
    public const string DefaultDepartment = "Maintenance";
    public const int DefaultResponseMinutes = 60;
    public const int DefaultResolutionMinutes = 480;

    public static string? NormalizePriority(string? value) =>
        Priorities.FirstOrDefault(p => string.Equals(p, value?.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>The code's middle part: BKD for a breakdown SLA, else from the type (MNT, INSP, OPS, SRV, SAF, QLT).</summary>
    public static string Abbreviation(string? type, string? name)
    {
        if (name?.Contains("breakdown", StringComparison.OrdinalIgnoreCase) == true)
        {
            return "BKD";
        }

        return type?.Trim().ToLowerInvariant() switch
        {
            "inspection" => "INSP",
            "operations" => "OPS",
            "service request" => "SRV",
            "safety" => "SAF",
            "quality" => "QLT",
            "maintenance" => "MNT",
            { Length: > 0 } other => new string(other.Where(char.IsLetter).Take(3).ToArray()).ToUpperInvariant(),
            _ => "GEN"
        };
    }

    /// <summary>
    /// The work type stored when none is given, so Report Analytics applies the SLA only to matching maintenance work
    /// orders (it treats a missing work type as "every work order"): Breakdown, Preventive, Inspection or Corrective
    /// when the name or type says so, else the SLA type itself.
    /// </summary>
    public static string DefaultWorkType(string? type, string? name)
    {
        var text = $"{name} {type}".ToLowerInvariant();

        if (text.Contains("breakdown") || text.Contains("emergenc"))
        {
            return "Breakdown";
        }

        if (text.Contains("preventive") || text.Contains("planned"))
        {
            return "Preventive";
        }

        if (text.Contains("inspect"))
        {
            return "Inspection";
        }

        if (text.Contains("corrective") || text.Contains("repair"))
        {
            return "Corrective";
        }

        return string.IsNullOrWhiteSpace(type) ? DefaultType : type.Trim();
    }

    /// <summary>15 min, 1 hr, 2 hrs, 1 hr 30 min, 2 days.</summary>
    public static string FormatMinutes(int? minutes)
    {
        if (minutes is not { } m || m <= 0)
        {
            return "–";
        }

        if (m < 60)
        {
            return $"{m} min";
        }

        if (m % 1440 == 0)
        {
            var days = m / 1440;
            return days == 1 ? "1 day" : $"{days} days";
        }

        var hours = m / 60;
        var rest = m % 60;
        var hourText = hours == 1 ? "1 hr" : $"{hours} hrs";

        return rest == 0 ? hourText : $"{hourText} {rest} min";
    }
}
