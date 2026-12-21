using MongoDB.Bson.Serialization.Attributes;
using A360.Domain.Entities;

namespace A360.MasterDataManagement.Domain.Entities;

/// <summary>
/// A stage of Asset Lifecycle Configuration (Planning → Acquisition → … → Disposed): where an asset may move next,
/// and what moving into the stage needs. Previous stages are not stored; they are the stages listing this one as next.
/// </summary>
public class AssetLifecycleStageDefinition : BaseEntity
{
    // Upper-case key, e.g. IN_SERVICE.
    [BsonElement("code")]
    public string Code { get; set; } = null!;

    [BsonElement("name")]
    public string Name { get; set; } = null!;

    [BsonElement("sequence")]
    public int Sequence { get; set; }

    [BsonElement("color")]
    public string Color { get; set; } = null!;

    [BsonElement("description")]
    public string? Description { get; set; }

    // A terminal stage ends the lifecycle: assets in it cannot move to another stage.
    [BsonElement("is_terminal")]
    public bool IsTerminal { get; set; }

    // Transitions tab: codes of the stages an asset may move to from here.
    [BsonElement("next_stages")]
    public List<string> NextStages { get; set; } = [];

    // Rules & Actions tab.
    [BsonElement("approval_required")]
    public bool ApprovalRequired { get; set; }

    [BsonElement("approver_roles")]
    public List<string> ApproverRoles { get; set; } = [];

    // Asset fields that must be filled before an asset can enter this stage, e.g. purchase_order_number.
    [BsonElement("mandatory_fields")]
    public List<string> MandatoryFields { get; set; } = [];

    [BsonElement("required_documents")]
    public List<string> RequiredDocuments { get; set; } = [];

    // What happens on entering the stage.
    [BsonElement("notify_roles")]
    public List<string> NotifyRoles { get; set; } = [];

    [BsonElement("create_work_order")]
    public bool CreateWorkOrder { get; set; }

    // Asset status to set on entering the stage (e.g. Active, Inactive, Disposed); null leaves it.
    [BsonElement("set_asset_status")]
    public string? SetAssetStatus { get; set; }

    [BsonElement("stop_depreciation")]
    public bool StopDepreciation { get; set; }
}
