using MongoDB.Bson.Serialization.Attributes;
using A360.Domain.Entities;
using A360.MasterDataManagement.Domain.ValueObjects;

namespace A360.MasterDataManagement.Domain.Entities;

public class Skill : BaseEntity
{
    [BsonElement("skill_name")]
    public string SkillName { get; set; } = null!;

    [BsonElement("code")]
    public string Code { get; set; } = null!;

    [BsonElement("category")]
    public string? Category { get; set; }

    [BsonElement("type")]
    public string? Type { get; set; }

    [BsonElement("description")]
    public string? Description { get; set; }

    // An icon name or an image URL (e.g. from /api/media/upload), stored as given.
    [BsonElement("icon")]
    public string? Icon { get; set; }

    [BsonElement("proficiency_levels")]
    public List<SkillProficiencyLevel> ProficiencyLevels { get; set; } = [];

    // Roles (Role master) or job titles this skill is expected of; a name without an id is a typed title.
    [BsonElement("related_roles")]
    public List<MasterDataReference> RelatedRoles { get; set; } = [];

    [BsonElement("settings")]
    public SkillSettings? Settings { get; set; }

    [BsonElement("certification_validity_months")]
    public int? CertificationValidityMonths { get; set; }
}
