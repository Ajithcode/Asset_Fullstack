using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.NotificationEngine.Templates;

/// <summary>What a template said at one version, who changed it and why (Version History tab). Never changed once written.</summary>
public sealed class NotificationTemplateVersion : BaseEntity
{
    [BsonElement("template_id")]
    public string TemplateId { get; set; } = null!;

    [BsonElement("code")]
    public string Code { get; set; } = null!;

    [BsonElement("version")]
    public int Version { get; set; }

    [BsonElement("note")]
    public string Note { get; set; } = null!;

    [BsonElement("name")]
    public string Name { get; set; } = null!;

    [BsonElement("category")]
    public string? Category { get; set; }

    [BsonElement("email")]
    public NotificationEmailContent? Email { get; set; }

    [BsonElement("sms")]
    public NotificationSmsContent? Sms { get; set; }

    [BsonElement("in_app")]
    public NotificationInAppContent? InApp { get; set; }
}

/// <summary>A category templates are filed under (Categories tab).</summary>
public sealed class NotificationTemplateCategory : BaseEntity
{
    [BsonElement("name")]
    public string Name { get; set; } = null!;

    [BsonElement("description")]
    public string? Description { get; set; }
}
