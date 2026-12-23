using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.WorkflowEngine.WorkflowBuilder;

/// <summary>
/// A workflow as edited in the Workflow Builder. The draft can change freely; publishing copies it into a numbered,
/// read-only <see cref="WorkflowVersion"/> that new runs use. Status: Draft, Published or Archived (no new runs).
/// </summary>
public sealed class WorkflowDefinition : BaseEntity
{
    [BsonElement("code")]
    public string Code { get; set; } = null!;

    [BsonElement("name")]
    public string Name { get; set; } = null!;

    [BsonElement("description")]
    public string? Description { get; set; }

    /// <summary>The module whose records run through it, e.g. "Movement &amp; Custody".</summary>
    [BsonElement("module")]
    public string? Module { get; set; }

    /// <summary>The record type, e.g. "Asset Movement".</summary>
    [BsonElement("record_type")]
    public string? RecordType { get; set; }

    /// <summary>The module event that starts it, e.g. "movement.requested" (used by POST .../instances with Module + TriggerEvent).</summary>
    [BsonElement("trigger_event")]
    public string? TriggerEvent { get; set; }

    /// <summary>Default priority of its tasks (Low, Medium, High, Critical).</summary>
    [BsonElement("priority")]
    public string? Priority { get; set; }

    /// <summary>See <see cref="WorkflowTypes"/>: Approval Workflow (decisions) or Process Workflow (work steps).</summary>
    [BsonElement("workflow_type")]
    public string? WorkflowType { get; set; }

    [BsonElement("draft")]
    public WorkflowGraph Draft { get; set; } = new();

    [BsonElement("draft_updated_at")]
    public DateTime? DraftUpdatedAt { get; set; }

    /// <summary>The version new runs use; null until first published.</summary>
    [BsonElement("published_version")]
    public int? PublishedVersion { get; set; }

    [BsonElement("latest_version")]
    public int LatestVersion { get; set; }

    [BsonElement("published_at")]
    public DateTime? PublishedAt { get; set; }

    [BsonElement("published_by")]
    public string? PublishedBy { get; set; }

    [BsonIgnore]
    public bool HasUnpublishedChanges => PublishedAt is null || (DraftUpdatedAt is { } updated && updated > PublishedAt);
}

/// <summary>A published, never-changed copy of a workflow; a run keeps the version it started on.</summary>
public sealed class WorkflowVersion : BaseEntity
{
    [BsonElement("definition_id")]
    public string DefinitionId { get; set; } = null!;

    [BsonElement("code")]
    public string Code { get; set; } = null!;

    [BsonElement("name")]
    public string Name { get; set; } = null!;

    [BsonElement("module")]
    public string? Module { get; set; }

    [BsonElement("record_type")]
    public string? RecordType { get; set; }

    [BsonElement("trigger_event")]
    public string? TriggerEvent { get; set; }

    [BsonElement("priority")]
    public string? Priority { get; set; }

    /// <summary>See <see cref="WorkflowTypes"/>: Approval Workflow (decisions) or Process Workflow (work steps).</summary>
    [BsonElement("workflow_type")]
    public string? WorkflowType { get; set; }

    [BsonElement("version")]
    public int Version { get; set; }

    [BsonElement("graph")]
    public WorkflowGraph Graph { get; set; } = new();

    [BsonElement("notes")]
    public string? Notes { get; set; }

    [BsonElement("published_by")]
    public string? PublishedBy { get; set; }

    [BsonElement("published_at")]
    public DateTime PublishedAt { get; set; }
}

public static class WorkflowDefinitionStatus
{
    public const string Draft = "Draft";
    public const string Published = "Published";
    public const string Archived = "Archived";
}

public static class WorkflowTypes
{
    public const string Approval = "Approval Workflow";
    public const string Process = "Process Workflow";

    public const string Notification = "Notification Workflow";
    public const string Integration = "Integration Workflow";

    public static readonly string[] All = [Approval, Process, Notification, Integration];

    /// <summary>Workflows saved before the type existed count as approval workflows.</summary>
    public static string Of(string? type) => type ?? Approval;
}
