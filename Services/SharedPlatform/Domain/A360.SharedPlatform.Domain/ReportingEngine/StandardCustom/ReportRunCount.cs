using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.ReportingEngine.StandardCustom;

/// <summary>How often a client ran or exported a report (standard reports are shared by every client, so it is kept beside them).</summary>
public sealed class ReportRunCount : BaseEntity
{
    [BsonElement("report_code")]
    public string ReportCode { get; set; } = null!;

    [BsonElement("runs")]
    public long Runs { get; set; }

    [BsonElement("last_run_at")]
    public DateTime LastRunAt { get; set; }
}
