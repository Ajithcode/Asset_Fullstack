using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.WorkflowEngine.Approvals;

/// <summary>
/// Approvals › Delegation: between two days someone else may act on the tasks of <see cref="FromUser"/>, of every workflow
/// or one. The tasks stay with their assignees; the history says who acted for whom.
/// </summary>
public sealed class WorkflowDelegation : BaseEntity
{
    /// <summary>Who hands over: their sign-in name.</summary>
    [BsonElement("from_user")]
    public string FromUser { get; set; } = null!;

    /// <summary>Every key they are known by, lower case.</summary>
    [BsonElement("from_keys")]
    public List<string> FromKeys { get; set; } = [];

    [BsonElement("to_user")]
    public string ToUser { get; set; } = null!;

    [BsonElement("to_name")]
    public string ToName { get; set; } = null!;

    /// <summary>Every key the delegate is known by, lower case.</summary>
    [BsonElement("to_keys")]
    public List<string> ToKeys { get; set; } = [];

    /// <summary>None = every workflow.</summary>
    [BsonElement("workflow_code")]
    public string? WorkflowCode { get; set; }

    [BsonElement("workflow_name")]
    public string? WorkflowName { get; set; }

    /// <summary>First and last day, yyyy-MM-dd, both included.</summary>
    [BsonElement("from_day")]
    public string FromDay { get; set; } = null!;

    [BsonElement("until_day")]
    public string UntilDay { get; set; } = null!;

    /// <summary>Those days as times (in the person's time zone when they saved it): from start, before end.</summary>
    [BsonElement("starts_at")]
    public DateTime StartsAt { get; set; }

    [BsonElement("ends_at")]
    public DateTime EndsAt { get; set; }

    [BsonElement("reason")]
    public string? Reason { get; set; }

    [BsonElement("ended_at")]
    public DateTime? EndedAt { get; set; }

    public string State(DateTime now) => EndedAt is not null || now >= EndsAt ? "Ended" : now < StartsAt ? "Scheduled" : "Active";
}
