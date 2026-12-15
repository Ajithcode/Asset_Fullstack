using A360.Domain.Entities;
using MongoDB.Bson.Serialization.Attributes;

namespace A360.SharedPlatform.Domain.ChecklistEngine.Categories;

/// <summary>
/// A checklist category (Maintenance, Compliance, Safety …) used by templates and library items, which store its name.
/// Status Active or Inactive. Shared categories (no client) are seeded; clients add their own.
/// </summary>
public sealed class ChecklistCategory : BaseEntity
{
    [BsonElement("name")]
    public string Name { get; set; } = null!;

    [BsonElement("description")]
    public string? Description { get; set; }

    /// <summary>Optional colour for the category chip, e.g. "#7C3AED".</summary>
    [BsonElement("color")]
    public string? Color { get; set; }
}

public static class ChecklistCategoryStatus
{
    public const string Active = "Active";
    public const string Inactive = "Inactive";

    public static readonly string[] All = [Active, Inactive];
}
