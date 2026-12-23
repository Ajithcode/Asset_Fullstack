using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.NumberingEngine.AutoNumbering;

/// <summary>A prefix (and suffix) agreed for a module's numbers (Prefixes &amp; Suffixes tab): a reference list for people making formats.</summary>
public sealed class NumberPrefix : BaseEntity
{
    [BsonElement("module")]
    public string Module { get; set; } = null!;

    [BsonElement("prefix")]
    public string Prefix { get; set; } = null!;

    [BsonElement("suffix")]
    public string Suffix { get; set; } = "";

    /// <summary>"-", "/", "_" or none.</summary>
    [BsonElement("separator")]
    public string Separator { get; set; } = "-";
}

/// <summary>A client's Numbering Settings tab (one per client): what the forms for new rules start with, and the client's numbering policy.</summary>
public sealed class NumberingSettings : BaseEntity
{
    [BsonElement("padding_length")]
    public int PaddingLength { get; set; } = 6;

    [BsonElement("reset_policy")]
    public string ResetPolicy { get; set; } = "Yearly";

    [BsonElement("sequence_scope")]
    public string SequenceScope { get; set; } = "By Site";

    /// <summary>Series Utilisation Alert (%).</summary>
    [BsonElement("alert_percent")]
    public int AlertPercent { get; set; } = 90;

    [BsonElement("allow_manual_override")]
    public bool AllowManualOverride { get; set; }

    [BsonElement("lock_after_generation")]
    public bool LockAfterGeneration { get; set; } = true;

    [BsonElement("gap_free")]
    public bool GapFree { get; set; }

    [BsonElement("notify_on_reset")]
    public bool NotifyOnReset { get; set; }
}

/// <summary>A line of the Reset &amp; Audit tab: a change to a rule, sequence, prefix or the settings (CreatedAt / CreatedBy: when and who).</summary>
public sealed class NumberingAuditEntry : BaseEntity
{
    /// <summary>e.g. "Rule Created", "Format Updated", "Sequence Reset".</summary>
    [BsonElement("action")]
    public string Action { get; set; } = null!;

    /// <summary>The rule's name, or the module of a prefix.</summary>
    [BsonElement("target")]
    public string Target { get; set; } = null!;

    [BsonElement("detail")]
    public string Detail { get; set; } = "";
}
