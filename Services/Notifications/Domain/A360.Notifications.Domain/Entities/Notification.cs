using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.Notifications.Domain.Entities;

/// <summary>
/// One in-app notification for one recipient: a user (by id or user name) or everyone holding a role. Read state is per
/// user (<see cref="ReadBy"/>), so a role notification is read separately by each holder.
/// </summary>
[BsonIgnoreExtraElements]
public sealed class Notification : BaseEntity
{
    /// <summary>{event id}:{recipient type}:{recipient}, unique: the same event never notifies a recipient twice.</summary>
    [BsonElement("notification_key")]
    public string NotificationKey { get; set; } = string.Empty;

    [BsonElement("event_id")]
    public string EventId { get; set; } = string.Empty;

    [BsonElement("event_type")]
    public string EventType { get; set; } = string.Empty;

    [BsonElement("source_module")]
    public string SourceModule { get; set; } = string.Empty;

    [BsonElement("title")]
    public string Title { get; set; } = string.Empty;

    [BsonElement("message")]
    public string? Message { get; set; }

    [BsonElement("severity")]
    public string Severity { get; set; } = "Info";

    [BsonElement("asset_id")]
    public string? AssetId { get; set; }

    [BsonElement("reference")]
    public string? Reference { get; set; }

    [BsonElement("link")]
    public string? Link { get; set; }

    /// <summary>User or Role.</summary>
    [BsonElement("recipient_type")]
    public string RecipientType { get; set; } = NotificationRecipientTypes.User;

    /// <summary>User id / user name, or role name.</summary>
    [BsonElement("recipient")]
    public string Recipient { get; set; } = string.Empty;

    [BsonElement("occurred_at")]
    public DateTime OccurredAt { get; set; }

    /// <summary>User ids (or names) that have read it.</summary>
    [BsonElement("read_by")]
    public List<string> ReadBy { get; set; } = [];

    /// <summary>When it is removed from the inbox (a TTL index does it); none: kept.</summary>
    [BsonElement("expires_at")]
    public DateTime? ExpiresAt { get; set; }
}

public static class NotificationRecipientTypes
{
    public const string User = "User";
    public const string Role = "Role";
}

public static class NotificationChannels
{
    public const string InApp = "InApp";
    public const string Email = "Email";

    public static readonly string[] All = [InApp, Email];
}
