using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.WorkflowEngine.TasksInstances;

/// <summary>A file added to a run or task; its content is in the platform's file store.</summary>
public sealed class WorkflowAttachment
{
    [BsonElement("id")]
    public string Id { get; set; } = null!;

    [BsonElement("name")]
    public string Name { get; set; } = null!;

    [BsonElement("content_type")]
    public string ContentType { get; set; } = null!;

    [BsonElement("size")]
    public long Size { get; set; }

    [BsonElement("by")]
    public string By { get; set; } = null!;

    [BsonElement("at")]
    public DateTime At { get; set; }
}

public sealed class WorkflowComment
{
    [BsonElement("by")]
    public string By { get; set; } = null!;

    [BsonElement("at")]
    public DateTime At { get; set; }

    [BsonElement("text")]
    public string Text { get; set; } = null!;
}
