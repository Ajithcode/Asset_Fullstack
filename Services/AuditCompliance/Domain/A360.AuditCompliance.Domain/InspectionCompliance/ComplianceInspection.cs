using A360.AuditCompliance.Domain.ComplianceManagement;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.AuditCompliance.Domain.InspectionCompliance;

/// <summary>What an inspection and an inspection plan have in common: which asset is looked at, where, how and by whom.</summary>
public abstract class InspectionRecord : ComplianceRecord
{
    [BsonElement("asset_id")] public string AssetId { get; set; } = string.Empty;

    /// <summary>The asset's tag, or its id when it has none.</summary>
    [BsonElement("asset_code")] public string AssetCode { get; set; } = string.Empty;
    [BsonElement("asset_name")] public string AssetName { get; set; } = string.Empty;
    [BsonElement("type")] public string Type { get; set; } = string.Empty;
    [BsonElement("location")] public string? Location { get; set; }
    [BsonElement("inspector")] public string? Inspector { get; set; }

    [BsonIgnore] public override string Title => $"{AssetName} – {Type}";
}

public static class CheckResult
{
    public const string Pass = "Pass";
    public const string Fail = "Fail";
    public const string NotApplicable = "N/A";
    public const string Pending = "Pending";
}

[BsonIgnoreExtraElements]
public sealed class InspectionCheck
{
    [BsonElement("item")] public string Item { get; set; } = string.Empty;
    [BsonElement("result")] public string Result { get; set; } = CheckResult.Pending;
}

/// <summary>
/// An inspection for the compliance record. Its result follows from the checklist. The corrective actions raised from it aren't kept here:
/// they are the ones of CAPA Management that name its number.
/// </summary>
[BsonIgnoreExtraElements]
public sealed class ComplianceInspection : InspectionRecord
{
    [BsonElement("planned")] public DateTime Planned { get; set; }

    /// <summary>The day it was performed; null until then.</summary>
    [BsonElement("actual")] public DateTime? Actual { get; set; }
    [BsonElement("checklist")] public List<InspectionCheck> Checklist { get; set; } = [];

    /// <summary>The number of the plan it was scheduled from.</summary>
    [BsonElement("plan_code")] public string? PlanCode { get; set; }

    [BsonIgnore] public bool HasFindings => Checklist.Exists(c => c.Result == CheckResult.Fail);
}

/// <summary>An inspection that comes back at a fixed interval.</summary>
[BsonIgnoreExtraElements]
public sealed class ComplianceInspectionPlan : InspectionRecord
{
    [BsonElement("frequency")] public string Frequency { get; set; } = string.Empty;
    [BsonElement("next_due")] public DateTime NextDue { get; set; }

    /// <summary>The day of the month it was planned for, so that the 31st comes back after a shorter month.</summary>
    [BsonElement("due_day")] public int DueDay { get; set; }
}
