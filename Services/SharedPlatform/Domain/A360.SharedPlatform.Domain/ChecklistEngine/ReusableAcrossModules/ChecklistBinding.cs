using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.ChecklistEngine.ReusableAcrossModules;

/// <summary>
/// Which template a module uses at one point of its process, e.g. Movement &amp; Custody › "Check-Out" for asset category
/// "Vehicle" → template CHK-0003. The most specific active link wins (a category match before a link for every category).
/// </summary>
public sealed class ChecklistBinding : BaseEntity
{
    /// <summary>The module using the checklist, e.g. "Movement &amp; Custody", "Maintenance".</summary>
    [BsonElement("module")]
    public string Module { get; set; } = null!;

    /// <summary>The point in the module's process, e.g. "Check-Out", "Check-In", "Work Order Close", "Handover".</summary>
    [BsonElement("context")]
    public string Context { get; set; } = null!;

    /// <summary>Only for assets of this category; empty = every category.</summary>
    [BsonElement("asset_category")]
    public string? AssetCategory { get; set; }

    [BsonElement("template_id")]
    public string TemplateId { get; set; } = null!;

    [BsonElement("template_code")]
    public string TemplateCode { get; set; } = null!;

    /// <summary>The module must not go on until the checklist is completed (the module enforces this).</summary>
    [BsonElement("mandatory")]
    public bool Mandatory { get; set; } = true;

    /// <summary>The module must not go on unless the result is Pass (the module enforces this).</summary>
    [BsonElement("must_pass")]
    public bool MustPass { get; set; }

    [BsonElement("active")]
    public bool Active { get; set; } = true;

    [BsonElement("notes")]
    public string? Notes { get; set; }
}
