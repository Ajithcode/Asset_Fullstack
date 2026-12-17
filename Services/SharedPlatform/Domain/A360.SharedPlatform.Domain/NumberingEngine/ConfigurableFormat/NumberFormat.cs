using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.NumberingEngine.ConfigurableFormat;

/// <summary>
/// How a record type of a module is numbered, as a pattern of tokens (see A360.Repository.Sequences.NumberFormatTemplate),
/// e.g. "WO-{YYYY}-{CTX:site}-{SEQ:5}". An active format wins over Administration's numbering sequence and the module's
/// built-in default, for every service (the shared numbering service reads it). One active format per module + record
/// type (per client; a shared one has no client). Status (BaseEntity) Active / Inactive.
/// Field names are read by A360.Repository.Sequences.NumberingService: keep them in step.
/// </summary>
public sealed class NumberFormat : BaseEntity
{
    [BsonElement("code")]
    public string Code { get; set; } = null!;

    [BsonElement("name")]
    public string Name { get; set; } = null!;

    [BsonElement("description")]
    public string? Description { get; set; }

    [BsonElement("module")]
    public string Module { get; set; } = null!;

    [BsonElement("record_type")]
    public string RecordType { get; set; } = null!;

    [BsonElement("pattern")]
    public string Pattern { get; set; } = null!;

    [BsonElement("prefix")]
    public string? Prefix { get; set; }

    [BsonElement("start_number")]
    public long StartNumber { get; set; } = 1;

    [BsonElement("increment_by")]
    public int IncrementBy { get; set; } = 1;

    /// <summary>Never, Yearly, Monthly or Daily.</summary>
    [BsonElement("reset_frequency")]
    public string ResetFrequency { get; set; } = NumberResetFrequencies.Never;

    /// <summary>Time zone of the date tokens and resets (IANA or Windows id); none: UTC.</summary>
    [BsonElement("time_zone")]
    public string? TimeZone { get; set; }

    /// <summary>Value of each {CTX:name} token when the module passes none.</summary>
    [BsonElement("context_defaults")]
    public Dictionary<string, string> ContextDefaults { get; set; } = [];

    /// <summary>One counter for all context values (otherwise each site / location … counts on its own).</summary>
    [BsonElement("shared_counter")]
    public bool SharedCounter { get; set; }

    /// <summary>Digits the sequence is padded to ("Padding Length"); none: as the pattern says ({####} = 4, {SEQ:5} = 5).</summary>
    [BsonElement("padding_length")]
    public int? PaddingLength { get; set; }

    /// <summary>
    /// How the counter is split ("Sequence Scope"): Global, By Site, By Warehouse, By Organization, By Department or By
    /// Type (A360.Repository.Sequences.NumberFormatTemplate.Scopes). None: each context value counts on its own unless
    /// <see cref="SharedCounter"/>.
    /// </summary>
    [BsonElement("sequence_scope")]
    public string? SequenceScope { get; set; }
}

public static class NumberResetFrequencies
{
    public const string Never = "Never";
    public const string Yearly = "Yearly";
    public const string Monthly = "Monthly";
    public const string Daily = "Daily";

    public static readonly string[] All = [Never, Yearly, Monthly, Daily];
}

public static class NumberFormatStatus
{
    public const string Active = "Active";
    public const string Inactive = "Inactive";

    public static readonly string[] All = [Active, Inactive];
}
