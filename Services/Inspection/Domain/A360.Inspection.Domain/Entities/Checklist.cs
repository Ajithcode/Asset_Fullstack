using MongoDB.Bson.Serialization.Attributes;
using A360.Domain.Entities;

namespace A360.Inspection.Domain.Entities;

[BsonIgnoreExtraElements]
public sealed class ChecklistTaskItem
{
    [BsonElement("task_id")]
    public string TaskId { get; set; } = string.Empty;

    [BsonElement("task_title")]
    public string TaskTitle { get; set; } = string.Empty;

    [BsonElement("is_mandatory")]
    public bool IsMandatory { get; set; }

    [BsonElement("order")]
    public int Order { get; set; }

    [BsonElement("task_code")]
    public string TaskCode { get; set; } = string.Empty;

    [BsonElement("response_type")]
    public string ResponseType { get; set; } = string.Empty;

    [BsonElement("weight")]
    public double Weight { get; set; }

    [BsonElement("acceptance_criteria")]
    public string AcceptanceCriteria { get; set; } = string.Empty;
}

[BsonIgnoreExtraElements]
public sealed class ChecklistSection
{
    [BsonElement("section_name")]
    public string SectionName { get; set; } = string.Empty;

    [BsonElement("order")]
    public int Order { get; set; }

    [BsonElement("tasks")]
    public List<ChecklistTaskItem> Tasks { get; set; } = [];
}

[BsonIgnoreExtraElements]
public sealed class Checklist : BaseEntity
{
    [BsonElement("checklist_code")]
    public string ChecklistCode { get; set; } = string.Empty;

    [BsonElement("template_name")]
    public string TemplateName { get; set; } = string.Empty;

    [BsonElement("inspection_type_id")]
    public string InspectionTypeId { get; set; } = string.Empty;

    [BsonElement("inspection_type_name")]
    public string InspectionTypeName { get; set; } = string.Empty;

    [BsonElement("asset_category")]
    public string AssetCategory { get; set; } = string.Empty;

    [BsonElement("asset_type")]
    public string AssetType { get; set; } = string.Empty;

    [BsonElement("sections")]
    public List<ChecklistSection> Sections { get; set; } = [];

    [BsonElement("version")]
    public int Version { get; set; } = 1;

    [BsonElement("effective_date")]
    public DateTime? EffectiveDate { get; set; }

    [BsonElement("is_active")]
    public bool IsActive { get; set; } = true;

    [BsonElement("modules")]
    public List<string> Modules { get; set; } = [];

    [BsonElement("scoring")]
    public string Scoring { get; set; } = string.Empty;

    [BsonElement("owner")]
    public string Owner { get; set; } = string.Empty;

    [BsonElement("version_label")]
    public string VersionLabel { get; set; } = string.Empty;

    [BsonElement("all_mandatory_required")]
    public bool AllMandatoryRequired { get; set; }

    [BsonElement("photo_on_failed_items")]
    public bool PhotoOnFailedItems { get; set; }

    [BsonElement("inspector_signature_required")]
    public bool InspectorSignatureRequired { get; set; }

    [BsonElement("critical_failure_overrides_score")]
    public bool CriticalFailureOverridesScore { get; set; }

    [BsonElement("create_finding_on_failure")]
    public bool CreateFindingOnFailure { get; set; }

    [BsonElement("route_corrective_action")]
    public bool RouteCorrectiveAction { get; set; }

    [BsonElement("description")]
    public string Description { get; set; } = string.Empty;

    [BsonElement("published_at")]
    public DateTime? PublishedAt { get; set; }

    [BsonElement("published_by")]
    public string? PublishedBy { get; set; }
}

public static class ChecklistStatuses
{
    public const string Draft = "Draft";
    public const string Published = "Published";
    public const string Archived = "Archived";

    public static readonly string[] All = [Draft, Published, Archived];

    /// <summary>The checklist modules the screen offers.</summary>
    public static readonly string[] Modules = ["Inspection", "Maintenance", "WIP", "Audit"];
}
