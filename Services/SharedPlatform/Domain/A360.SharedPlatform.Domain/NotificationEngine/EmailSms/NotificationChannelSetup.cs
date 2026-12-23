using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.NotificationEngine.EmailSms;

/// <summary>
/// Email / SMS / In-App › Channels & Settings, one per client. The mail server, its sign-in and the SMS gateway stay in the
/// server's configuration (they hold secrets); this is what the business decides. Until saved, every channel is on, without
/// limits.
/// </summary>
public sealed class NotificationChannelSetup : BaseEntity
{
    [BsonElement("email_enabled")]
    public bool EmailEnabled { get; set; } = true;

    /// <summary>None: the server's sender.</summary>
    [BsonElement("sender_name")]
    public string? SenderName { get; set; }

    [BsonElement("sender_address")]
    public string? SenderAddress { get; set; }

    [BsonElement("sms_enabled")]
    public bool SmsEnabled { get; set; } = true;

    [BsonElement("sms_sender_id")]
    public string? SmsSenderId { get; set; }

    /// <summary>Most SMS a day (the client's day); none: no limit. More are recorded as skipped.</summary>
    [BsonElement("sms_daily_limit")]
    public int? SmsDailyLimit { get; set; }

    [BsonElement("in_app_enabled")]
    public bool InAppEnabled { get; set; } = true;

    /// <summary>In-app notifications leave the inbox after this many days; none: kept.</summary>
    [BsonElement("retention_days")]
    public int? RetentionDays { get; set; }

    /// <summary>"22:00" to "06:00": in-app notifications wait until it ends, except critical ones and escalations. None: no quiet hours.</summary>
    [BsonElement("quiet_start")]
    public string? QuietStart { get; set; }

    [BsonElement("quiet_end")]
    public string? QuietEnd { get; set; }
}
