using A360.Domain.Entities;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.Financial.Domain.Entities;

/// <summary>
/// What Financial itself keeps about one register row: either a row entered here (Manual), or changes laid over a row that comes
/// from another module (Adjustment). The other module's record is never touched.
/// </summary>
[BsonIgnoreExtraElements]
public sealed class FinancialEntry : BaseEntity
{
    /// <summary>The register, e.g. "acquisition-cost".</summary>
    [BsonElement("register")]
    public string Register { get; set; } = string.Empty;

    /// <summary>The row's key in the register, e.g. an asset tag or a work order number.</summary>
    [BsonElement("key")]
    public string Key { get; set; } = string.Empty;

    /// <summary>Manual or Adjustment.</summary>
    [BsonElement("kind")]
    public string Kind { get; set; } = FinancialEntryKinds.Manual;

    /// <summary>Asset registration id (AR000001) when the row belongs to an asset.</summary>
    [BsonElement("asset_id")]
    public string? AssetId { get; set; }

    /// <summary>The currency the amounts were entered in.</summary>
    [BsonElement("currency")]
    public string? Currency { get; set; }

    /// <summary>Manual: every value. Adjustment: only the changed ones.</summary>
    [BsonElement("values")]
    public BsonDocument Values { get; set; } = [];

    /// <summary>Adjustment: what the source said when each value was changed, to notice later changes there.</summary>
    [BsonElement("source_values")]
    public BsonDocument SourceValues { get; set; } = [];

    /// <summary>Adjustment: the source row is left out of Financial.</summary>
    [BsonElement("removed")]
    public bool Removed { get; set; }

    [BsonElement("history")]
    public List<FinancialEntryChange> History { get; set; } = [];
}

public static class FinancialEntryKinds
{
    public const string Manual = "Manual";
    public const string Adjustment = "Adjustment";
}

[BsonIgnoreExtraElements]
public sealed class FinancialEntryChange
{
    [BsonElement("at")]
    public DateTime At { get; set; }

    [BsonElement("by")]
    public string? By { get; set; }

    /// <summary>Added, Changed, Removed or Reset.</summary>
    [BsonElement("action")]
    public string Action { get; set; } = string.Empty;

    [BsonElement("reason")]
    public string? Reason { get; set; }

    [BsonElement("from")]
    public BsonDocument From { get; set; } = [];

    [BsonElement("to")]
    public BsonDocument To { get; set; } = [];
}
