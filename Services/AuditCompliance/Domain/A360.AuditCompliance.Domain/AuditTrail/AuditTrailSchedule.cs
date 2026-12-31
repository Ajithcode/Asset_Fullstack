using A360.AuditCompliance.Domain.ComplianceManagement;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.AuditCompliance.Domain.AuditTrail;

/// <summary>The Schedule Report dialog: what to report, how often and to whom.</summary>
[BsonIgnoreExtraElements]
public sealed class AuditTrailSchedule : ComplianceRecord
{
    [BsonElement("name")] public string Name { get; set; } = string.Empty;
    [BsonElement("frequency")] public string Frequency { get; set; } = string.Empty;
    [BsonElement("format")] public string Format { get; set; } = string.Empty;
    [BsonElement("recipients")] public List<string> Recipients { get; set; } = [];

    // The screen's filters when it was scheduled
    [BsonElement("tab")] public string Tab { get; set; } = "log";
    [BsonElement("search")] public string? Search { get; set; }
    [BsonElement("module")] public string? Module { get; set; }
    [BsonElement("action")] public string? Action { get; set; }
    [BsonElement("user")] public string? User { get; set; }
    [BsonElement("from")] public DateTime? From { get; set; }
    [BsonElement("to")] public DateTime? To { get; set; }

    [BsonIgnore] public override string Title => Name;
}
