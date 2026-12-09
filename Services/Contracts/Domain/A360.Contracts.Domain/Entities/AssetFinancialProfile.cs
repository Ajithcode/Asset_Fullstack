using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.Contracts.Domain.Entities;

/// <summary>An asset's legal owner and cost center, with the history of changes (each one is sent to the ERP).</summary>
[BsonIgnoreExtraElements]
public sealed class AssetFinancialProfile : BaseEntity
{
    /// <summary>Asset registration id (AR000001); one profile per asset.</summary>
    [BsonElement("asset_id")]
    public string AssetId { get; set; } = string.Empty;

    [BsonElement("legal_owner")]
    public string? LegalOwner { get; set; }

    [BsonElement("cost_center_code")]
    public string? CostCenterCode { get; set; }

    [BsonElement("history")]
    public List<FinancialChange> History { get; set; } = [];
}

[BsonIgnoreExtraElements]
public sealed class FinancialChange
{
    [BsonElement("at")]
    public DateTime At { get; set; }

    [BsonElement("by")]
    public string? By { get; set; }

    /// <summary>legal_owner or cost_center_code.</summary>
    [BsonElement("field")]
    public string Field { get; set; } = string.Empty;

    [BsonElement("from")]
    public string? From { get; set; }

    [BsonElement("to")]
    public string? To { get; set; }

    [BsonElement("effective_date")]
    public DateTime EffectiveDate { get; set; }

    [BsonElement("reason")]
    public string? Reason { get; set; }
}
