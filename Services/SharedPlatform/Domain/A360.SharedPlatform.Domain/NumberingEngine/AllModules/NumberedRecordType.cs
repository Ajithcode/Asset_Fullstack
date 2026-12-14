using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.NumberingEngine.AllModules;

/// <summary>
/// A record type some module numbers, in the catalogue of all modules: registered (built in, or by the module) and/or
/// seen when numbers were issued (the shared numbering service notes each one). Id: "{client or *}|{module}|{record type}"
/// in lower case. Field names are written by A360.Repository.Sequences.NumberingService: keep them in step.
/// </summary>
[BsonIgnoreExtraElements]
public sealed class NumberedRecordType
{
    [BsonId]
    [BsonRepresentation(BsonType.String)]
    public string Id { get; set; } = null!;

    [BsonElement("module")]
    public string Module { get; set; } = null!;

    [BsonElement("record_type")]
    public string RecordType { get; set; } = null!;

    [BsonElement("client_id")]
    public string? ClientId { get; set; }

    [BsonElement("description")]
    public string? Description { get; set; }

    /// <summary>What the module's own numbers look like, e.g. "WO-2026-001".</summary>
    [BsonElement("example")]
    public string? Example { get; set; }

    /// <summary>Counter of the module's built-in default (to show how far it got).</summary>
    [BsonElement("default_counter")]
    public string? DefaultCounter { get; set; }

    [BsonElement("registered_by")]
    public string? RegisteredBy { get; set; }

    [BsonElement("first_issued_at")]
    public DateTime? FirstIssuedAt { get; set; }

    [BsonElement("last_issued_at")]
    public DateTime? LastIssuedAt { get; set; }

    [BsonElement("last_number")]
    public string? LastNumber { get; set; }

    /// <summary>Format, Sequence or Default: where the last number came from.</summary>
    [BsonElement("last_source")]
    public string? LastSource { get; set; }

    [BsonElement("last_rule_code")]
    public string? LastRuleCode { get; set; }

    [BsonElement("issued_count")]
    public long IssuedCount { get; set; }
}
