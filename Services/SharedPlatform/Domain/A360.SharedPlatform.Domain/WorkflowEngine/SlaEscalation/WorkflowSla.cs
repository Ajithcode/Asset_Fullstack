using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.WorkflowEngine.SlaEscalation;

/// <summary>An escalation level of one task: when it applies, what it does and to whom (resolved when the task was made).</summary>
public sealed class WorkflowTaskEscalation
{
    [BsonElement("level")]
    public int Level { get; set; }

    [BsonElement("after_hours")]
    public double AfterHours { get; set; }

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
