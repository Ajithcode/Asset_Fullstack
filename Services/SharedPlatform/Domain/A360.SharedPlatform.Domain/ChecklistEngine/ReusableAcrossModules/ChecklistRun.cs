using A360.Domain.Entities;
using A360.SharedPlatform.Domain.ChecklistEngine.ChecklistItems;
using A360.SharedPlatform.Domain.ChecklistEngine.Templates;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.ChecklistEngine.ReusableAcrossModules;

/// <summary>
/// One checklist being filled in for one record of a module (e.g. the check-out of asset DRL-1). It holds a copy of
/// the template version's items, so later template changes don't touch it. Status: InProgress, Completed (with a
/// Pass / Fail result) or Cancelled. <see cref="Revision"/> goes up with every save, so two people can't overwrite each other.
/// </summary>
public sealed class ChecklistRun : BaseEntity
{
    [BsonElement("number")]
    public string Number { get; set; } = null!;

    [BsonElement("template_id")]
    public string TemplateId { get; set; } = null!;

    [BsonElement("template_code")]
    public string TemplateCode { get; set; } = null!;

    [BsonElement("template_name")]
    public string TemplateName { get; set; } = null!;

    [BsonElement("version")]
    public int Version { get; set; }

    [BsonElement("settings")]
    public ChecklistSettings Settings { get; set; } = new();

    [BsonElement("source_module")]
    public string? SourceModule { get; set; }

    [BsonElement("context")]
    public string? Context { get; set; }

    [BsonElement("record_type")]
    public string? RecordType { get; set; }

    /// <summary>The record's id in its module; one open checklist per module + record + template.</summary>
    [BsonElement("source_id")]
    public string? SourceId { get; set; }

    [BsonElement("source_number")]
    public string? SourceNumber { get; set; }

    [BsonElement("asset_id")]
    public string? AssetId { get; set; }

    [BsonElement("asset_code")]
    public string? AssetCode { get; set; }

    [BsonElement("asset_category")]
    public string? AssetCategory { get; set; }

    [BsonElement("title")]
    public string? Title { get; set; }

    [BsonElement("link")]
    public string? Link { get; set; }

    /// <summary>Who is to fill it in (user id or user name); empty = whoever started it.</summary>
    [BsonElement("assigned_to")]
    public string? AssignedTo { get; set; }

    [BsonElement("due_at")]
    public DateTime? DueAt { get; set; }

    [BsonElement("started_by")]
    public string? StartedBy { get; set; }

    /// <summary>Lower-case keys of the starter and the assignee: the people who may fill it in.</summary>
    [BsonElement("participant_keys")]
    public List<string> ParticipantKeys { get; set; } = [];

    [BsonElement("started_at")]
    public DateTime StartedAt { get; set; }

    [BsonElement("items")]
    public List<ChecklistRunItem> Items { get; set; } = [];

    /// <summary>Pass or Fail once completed.</summary>
    [BsonElement("result")]
    public string? Result { get; set; }

    /// <summary>Weighted scoring: 0–100.</summary>
    [BsonElement("score")]
    public double? Score { get; set; }

    [BsonElement("failed_count")]
    public int FailedCount { get; set; }

    [BsonElement("critical_failed_count")]
    public int CriticalFailedCount { get; set; }

    [BsonElement("signature")]
    public ChecklistSignature? Signature { get; set; }

    [BsonElement("follow_ups")]
    public List<ChecklistFollowUp> FollowUps { get; set; } = [];

    [BsonElement("remarks")]
    public string? Remarks { get; set; }

    [BsonElement("completed_by")]
    public string? CompletedBy { get; set; }

    [BsonElement("completed_at")]
    public DateTime? CompletedAt { get; set; }

    [BsonElement("revision")]
    public long Revision { get; set; }
}

public sealed class ChecklistRunItem
{
    [BsonElement("key")]
    public string Key { get; set; } = null!;

    [BsonElement("section_key")]
    public string SectionKey { get; set; } = null!;

    [BsonElement("section_title")]
    public string SectionTitle { get; set; } = null!;

    [BsonElement("library_item_code")]
    public string? LibraryItemCode { get; set; }

    [BsonElement("definition")]
    public ChecklistItemDefinition Definition { get; set; } = new();

    /// <summary>The answer as text: Pass / Fail, Yes / No, a number, an option, a date, or a media id (photo / signature).</summary>
    [BsonElement("answer")]
    public string? Answer { get; set; }

    [BsonElement("not_applicable")]
    public bool NotApplicable { get; set; }

    [BsonElement("remarks")]
    public string? Remarks { get; set; }

    /// <summary>Photos / files (Media service ids).</summary>
    [BsonElement("attachments")]
    public List<string> Attachments { get; set; } = [];

    /// <summary>See <see cref="ChecklistItemOutcomes"/>; null until answered.</summary>
    [BsonElement("outcome")]
    public string? Outcome { get; set; }

    [BsonElement("answered_by")]
    public string? AnsweredBy { get; set; }

    [BsonElement("answered_at")]
    public DateTime? AnsweredAt { get; set; }

    [BsonIgnore]
    public bool IsAnswered => NotApplicable || !string.IsNullOrWhiteSpace(Answer);
}

public sealed class ChecklistSignature
{
    [BsonElement("signed_by")]
    public string SignedBy { get; set; } = null!;

    [BsonElement("signed_at")]
    public DateTime SignedAt { get; set; }

    /// <summary>The signature image (Media service id), when one was drawn.</summary>
    [BsonElement("media_id")]
    public string? MediaId { get; set; }
}

/// <summary>Work a failed item asks for (issue, work order, asset hold), for the module or engine that handles it.</summary>
public sealed class ChecklistFollowUp
{
    [BsonElement("item_key")]
    public string ItemKey { get; set; } = null!;

    [BsonElement("item_text")]
    public string ItemText { get; set; } = null!;

    [BsonElement("action")]
    public string Action { get; set; } = null!;

    [BsonElement("critical")]
    public bool Critical { get; set; }

    /// <summary>Pending until someone handles it, then Done (with a reference, e.g. a work order number).</summary>
    [BsonElement("status")]
    public string Status { get; set; } = ChecklistFollowUpStatus.Pending;

    [BsonElement("reference")]
    public string? Reference { get; set; }

    [BsonElement("handled_by")]
    public string? HandledBy { get; set; }

    [BsonElement("handled_at")]
    public DateTime? HandledAt { get; set; }
}

public static class ChecklistRunStatus
{
    public const string InProgress = "InProgress";
    public const string Completed = "Completed";
    public const string Cancelled = "Cancelled";

    public static readonly string[] All = [InProgress, Completed, Cancelled];
}

public static class ChecklistResults
{
    public const string Pass = "Pass";
    public const string Fail = "Fail";
}

public static class ChecklistItemOutcomes
{
    public const string Pass = "Pass";
    public const string Fail = "Fail";

    /// <summary>Answered, but the item can't pass or fail (text, date, photo, signature).</summary>
    public const string Recorded = "Recorded";

    public const string NotApplicable = "NotApplicable";
}

public static class ChecklistFollowUpStatus
{
    public const string Pending = "Pending";
    public const string Done = "Done";
}
