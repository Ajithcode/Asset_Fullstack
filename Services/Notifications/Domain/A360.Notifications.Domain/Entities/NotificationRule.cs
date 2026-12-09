using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.Notifications.Domain.Entities;

/// <summary>
/// Who else hears about an event: for the event types (none: all) from the source modules (none: all) at or above
/// <see cref="MinSeverity"/>, these roles and users are notified on these channels. Status (BaseEntity) Active/Inactive.
/// </summary>
[BsonIgnoreExtraElements]
public sealed class NotificationRule : BaseEntity
{
    [BsonElement("name")]
    public string Name { get; set; } = string.Empty;

    [BsonElement("event_types")]
    public List<string> EventTypes { get; set; } = [];

    [BsonElement("source_modules")]
    public List<string> SourceModules { get; set; } = [];

    [BsonElement("min_severity")]
    public string MinSeverity { get; set; } = "Info";

    [BsonElement("recipient_roles")]
    public List<string> RecipientRoles { get; set; } = [];

    [BsonElement("recipient_users")]
    public List<string> RecipientUsers { get; set; } = [];

    /// <summary>InApp, Email.</summary>
    [BsonElement("channels")]
    public List<string> Channels { get; set; } = [NotificationChannels.InApp];

    [BsonElement("enabled")]
    public bool Enabled { get; set; } = true;
}
