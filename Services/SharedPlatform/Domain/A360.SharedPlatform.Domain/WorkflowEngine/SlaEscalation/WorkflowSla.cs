using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.WorkflowEngine.SlaEscalation;

/// <summary>An escalation level of one task: when it applies, what it does and to whom (resolved when the task was made).</summary>
public sealed class WorkflowTaskEscalation
{
    [BsonElement("level")]
    public int Level { get; set; }

    /// <summary>e.g. "Team Lead" (from an escalation template); null for a step's own levels.</summary>
    [BsonElement("name")]
    public string? Name { get; set; }

    /// <summary>Hours after the due time; or, when <see cref="FromAssignment"/>, after the task was assigned.</summary>
    [BsonElement("after_hours")]
    public double AfterHours { get; set; }

    /// <summary>The level comes from an SLA rule's escalation template: its hours count from assignment, not from the due time.</summary>
    [BsonElement("from_assignment")]
    public bool FromAssignment { get; set; }

    /// <summary>
    /// When the level applies, worked out when the task was made (in its working calendar when it has one). Always set
    /// for template levels; null for a 24×7 step level, which applies at due time + <see cref="AfterHours"/>.
    /// </summary>
    [BsonElement("escalate_at")]
    public DateTime? EscalateAt { get; set; }

    [BsonElement("action")]
    public string Action { get; set; } = null!;

    [BsonElement("users")]
    public List<string> Users { get; set; } = [];

    [BsonElement("roles")]
    public List<string> Roles { get; set; } = [];

    [BsonElement("applied_at")]
    public DateTime? AppliedAt { get; set; }
}

public static class WorkflowSlaStates
{
    /// <summary>The step has no SLA.</summary>
    public const string None = "None";
    public const string OnTrack = "OnTrack";
    public const string AtRisk = "AtRisk";
    public const string Breached = "Breached";

    public static readonly string[] All = [None, OnTrack, AtRisk, Breached];
}
