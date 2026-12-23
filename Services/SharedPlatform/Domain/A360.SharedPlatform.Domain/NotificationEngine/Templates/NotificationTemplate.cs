using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.NotificationEngine.Templates;

/// <summary>
/// The wording of a notification for each channel, with {{placeholders}} filled from the event, e.g.
/// "Asset {{assetCode}} is overdue since {{dueAt}}". Status (BaseEntity) Active, Draft or Inactive; only Active ones are sent.
/// </summary>
public sealed class NotificationTemplate : BaseEntity
{
    [BsonElement("code")]
    public string Code { get; set; } = null!;

    [BsonElement("name")]
    public string Name { get; set; } = null!;

    [BsonElement("description")]
    public string? Description { get; set; }

    /// <summary>The event type it is written for (a hint for rule builders; any rule may use it).</summary>
    [BsonElement("event_type")]
    public string? EventType { get; set; }

    [BsonElement("category")]
    public string? Category { get; set; }

    [BsonElement("email")]
    public NotificationEmailContent? Email { get; set; }

    [BsonElement("sms")]
    public NotificationSmsContent? Sms { get; set; }

    [BsonElement("in_app")]
    public NotificationInAppContent? InApp { get; set; }

    /// <summary>Example values for the placeholders, used by the preview.</summary>
    [BsonElement("sample_data")]
    public Dictionary<string, string> SampleData { get; set; } = [];

    [BsonElement("revision")]
    public int Revision { get; set; } = 1;

    /// <summary>The channels this template has wording for.</summary>
    public IReadOnlyList<string> Channels() =>
        new[] { InApp is null ? null : NotificationChannelNames.InApp, Email is null ? null : NotificationChannelNames.Email, Sms is null ? null : NotificationChannelNames.Sms }
            .OfType<string>().ToList();
}

public sealed class NotificationEmailContent
{
    [BsonElement("subject")]
    public string Subject { get; set; } = null!;

    /// <summary>HTML; placeholder values are HTML-encoded when filled in.</summary>
    [BsonElement("body")]
    public string Body { get; set; } = null!;
}

public sealed class NotificationSmsContent
{
    /// <summary>A label for the template list (the Templates screen asks for a subject on every channel); SMS carry no subject.</summary>
    [BsonElement("subject")]
    public string? Subject { get; set; }

    [BsonElement("text")]
    public string Text { get; set; } = null!;
}

public sealed class NotificationInAppContent
{
    [BsonElement("title")]
    public string Title { get; set; } = null!;

    [BsonElement("message")]
    public string? Message { get; set; }
}

public static class NotificationChannelNames
{
    /// <summary>The bell / inbox, kept by the Notifications module.</summary>
    public const string InApp = "InApp";
    public const string Email = "Email";
    public const string Sms = "Sms";

    public static readonly string[] All = [InApp, Email, Sms];

    public static string? Canonical(string? value) => All.FirstOrDefault(c => c.Equals(value?.Trim(), StringComparison.OrdinalIgnoreCase));
}

public static class NotificationTemplateStatus
{
    public const string Active = "Active";
    /// <summary>Being written: listed and previewed, never sent (rules using it fall back to the event's own wording).</summary>
    public const string Draft = "Draft";
    public const string Inactive = "Inactive";

    /// <summary>Put away: kept with its versions, never sent.</summary>
    public const string Archived = "Archived";

    public static readonly string[] All = [Active, Draft, Inactive, Archived];

    /// <summary>Only active templates (or older ones saved without a status) are used to send.</summary>
    public static bool Usable(string? status) => status is null or Active;
}
