using MongoDB.Bson.Serialization.Attributes;
using A360.Domain.Entities;

namespace A360.Inspection.Domain.Entities;

[BsonIgnoreExtraElements]
public sealed class InspectionPlan : BaseEntity
{
    [BsonElement("plan_code")]
    public string PlanCode { get; set; } = string.Empty;

    [BsonElement("plan_name")]
    public string PlanName { get; set; } = string.Empty;

    [BsonElement("inspection_type_name")]
    public string InspectionTypeName { get; set; } = string.Empty;

    [BsonElement("category")]
    public string Category { get; set; } = string.Empty;

    [BsonElement("frequency")]
    public string Frequency { get; set; } = string.Empty;

    [BsonElement("asset_count")]
    public int AssetCount { get; set; }

    [BsonElement("next_due_date")]
    public string? NextDueDate { get; set; }

    [BsonElement("inspector_name")]
    public string InspectorName { get; set; } = string.Empty;

    [BsonElement("checklist_code")]
    public string ChecklistCode { get; set; } = string.Empty;

    [BsonElement("checklist_name")]
    public string ChecklistName { get; set; } = string.Empty;

    [BsonElement("lead_time_days")]
    public int LeadTimeDays { get; set; }

    [BsonElement("auto_generate")]
    public bool AutoGenerate { get; set; }

    [BsonElement("is_active")]
    public bool IsActive { get; set; } = true;

    [BsonElement("inspection_type_code")]
    public string InspectionTypeCode { get; set; } = string.Empty;

    /// <summary>First due date (yyyy-MM-dd); occurrences repeat from it by <see cref="Frequency"/>.</summary>
    [BsonElement("start_date")]
    public string? StartDate { get; set; }

    /// <summary>Last date an occurrence may fall on (yyyy-MM-dd); none: open-ended.</summary>
    [BsonElement("end_date")]
    public string? EndDate { get; set; }

    /// <summary>Asset (asset / asset group), Location (location / facility), Department (organization / department) or Custom; see <see cref="PlanScopeTypes"/>.</summary>
    [BsonElement("scope_type")]
    public string ScopeType { get; set; } = PlanScopeTypes.Asset;

    /// <summary>What the scope names: assets or asset groups, locations, departments, or a custom mix.</summary>
    [BsonElement("scope_items")]
    public List<PlanScopeItem> ScopeItems { get; set; } = [];
}

[BsonIgnoreExtraElements]
public sealed class PlanScopeItem
{
    /// <summary>Asset, AssetGroup, Location, Department.</summary>
    [BsonElement("kind")]
    public string Kind { get; set; } = string.Empty;

    [BsonElement("code")]
    public string Code { get; set; } = string.Empty;

    [BsonElement("name")]
    public string Name { get; set; } = string.Empty;
}

public static class PlanScopeTypes
{
    public const string Asset = "Asset";
    public const string Location = "Location";
    public const string Department = "Department";
    public const string Custom = "Custom";

    public static readonly string[] All = [Asset, Location, Department, Custom];
}
