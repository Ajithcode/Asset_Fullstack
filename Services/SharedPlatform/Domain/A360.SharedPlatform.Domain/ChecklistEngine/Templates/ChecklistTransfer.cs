using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.ChecklistEngine.Templates;

/// <summary>An import or export of checklist templates (Import / Export › Recent Jobs). Status: Completed or Failed; who and when are CreatedBy / CreatedAt.</summary>
public sealed class ChecklistTransfer : BaseEntity
{
    [BsonElement("file")]
    public string File { get; set; } = null!;

    /// <summary>Import or Export.</summary>
    [BsonElement("direction")]
    public string Direction { get; set; } = null!;

    [BsonElement("rows")]
    public int Rows { get; set; }
}
