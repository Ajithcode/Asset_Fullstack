using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.Contracts.Domain.Entities;

/// <summary>A cost center, synced from the ERP (source ERP) or kept by hand (source Manual).</summary>
[BsonIgnoreExtraElements]
public sealed class CostCenter : BaseEntity
{
    [BsonElement("code")]
    public string Code { get; set; } = string.Empty;

    [BsonElement("name")]
    public string Name { get; set; } = string.Empty;

    [BsonElement("company")]
    public string? Company { get; set; }

    [BsonElement("is_active")]
    public bool IsActive { get; set; } = true;

    /// <summary>ERP or Manual.</summary>
    [BsonElement("source")]
    public string Source { get; set; } = CostCenterSources.Manual;

    [BsonElement("synced_at")]
    public DateTime? SyncedAt { get; set; }
}

public static class CostCenterSources
{
    public const string Erp = "ERP";
    public const string Manual = "Manual";
}
