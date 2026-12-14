using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.NumberingEngine.AutoNumbering;

/// <summary>
/// A number issued through the Numbering Engine's API (for the record it was given to), kept so numbers can be looked
/// up, checked for gaps and voided with a reason. Numbers modules take directly through the shared numbering service are
/// counted in the catalogue (All Modules) instead. Status (BaseEntity) Issued / Voided.
/// </summary>
public sealed class IssuedNumber : BaseEntity
{
    [BsonElement("number")]
    public string Number { get; set; } = null!;

    [BsonElement("module")]
    public string Module { get; set; } = null!;

    [BsonElement("record_type")]
    public string RecordType { get; set; } = null!;

    /// <summary>The module's id of the record that got the number.</summary>
    [BsonElement("reference")]
    public string? Reference { get; set; }

    /// <summary>Format, Sequence or Default.</summary>
    [BsonElement("source")]
    public string Source { get; set; } = null!;

    [BsonElement("rule_code")]
    public string? RuleCode { get; set; }

    [BsonElement("context")]
    public Dictionary<string, string> Context { get; set; } = [];

    [BsonElement("issued_at")]
    public DateTime IssuedAt { get; set; }

    [BsonElement("issued_by")]
    public string IssuedBy { get; set; } = null!;

    [BsonElement("void_reason")]
    public string? VoidReason { get; set; }

    [BsonElement("voided_by")]
    public string? VoidedBy { get; set; }

    [BsonElement("voided_at")]
    public DateTime? VoidedAt { get; set; }
}

public static class IssuedNumberStatus
{
    public const string Issued = "Issued";
    public const string Voided = "Voided";

    public static readonly string[] All = [Issued, Voided];
}
