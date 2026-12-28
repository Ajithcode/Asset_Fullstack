using System.Text.Json.Serialization;
using A360.MasterDataManagement.Domain.ValueObjects;
using SkillEntity = A360.MasterDataManagement.Domain.Entities.Skill;

namespace A360.MasterDataManagement.Api.Contracts;

public static class SkillOptions
{
    public static readonly string[] Categories = ["Technical", "Operational", "Software", "Safety", "Management", "Soft Skill"];

    public static readonly string[] Types = ["Hard Skill", "Soft Skill"];

    /// <summary>The levels a new skill gets when none are sent.</summary>
    public static List<SkillProficiencyLevel> DefaultLevels() =>
        PeopleOptions.ProficiencyLevels
            .Select((level, index) => new SkillProficiencyLevel { Level = level, Rank = index + 1 })
            .ToList();
}

public sealed record SkillProficiencyLevelDto(
    string? Level,
    int? Rank,
    string? Description,
    double? MinExperienceYears)
{
    /// <summary>Keeps the order sent (or the given ranks) and renumbers the ranks 1, 2, 3...</summary>
    public static List<SkillProficiencyLevel> ToEntities(IEnumerable<SkillProficiencyLevelDto>? levels)
    {
        return (levels ?? [])
            .Select((level, index) => (level, order: level.Rank ?? index + 1, index))
            .OrderBy(item => item.order)
            .ThenBy(item => item.index)
            .Select((item, index) => new SkillProficiencyLevel
            {
                Level = item.level.Level!.Trim(),
                Rank = index + 1,
                Description = AssetMasterText.TrimOrNull(item.level.Description),
                MinExperienceYears = item.level.MinExperienceYears
            })
            .ToList();
    }

    public static List<SkillProficiencyLevelDto> FromEntities(IEnumerable<SkillProficiencyLevel>? levels)
    {
        return (levels ?? [])
            .OrderBy(level => level.Rank)
            .Select(level => new SkillProficiencyLevelDto(level.Level, level.Rank, level.Description, level.MinExperienceYears))
            .ToList();
    }
}

public sealed record SkillSettingsDto(
    bool RequiresCertification,
    MasterDataReferenceDto? CertificationType,
    bool AssessmentRequired,
    int? ReassessmentMonths,
    bool? UseForWorkOrderAssignment,
    bool? ShowOnMobile)
{
    public SkillSettings ToEntity()
    {
        return new SkillSettings
        {
            RequiresCertification = RequiresCertification,
            CertificationType = RequiresCertification ? AssetMasterText.ReferenceOrNull(CertificationType) : null,
            AssessmentRequired = AssessmentRequired,
            ReassessmentMonths = AssessmentRequired ? ReassessmentMonths : null,
            UseForWorkOrderAssignment = UseForWorkOrderAssignment ?? true,
            ShowOnMobile = ShowOnMobile ?? true
        };
    }

    public static SkillSettingsDto? FromEntity(SkillSettings? entity)
    {
        return entity is null
            ? null
            : new SkillSettingsDto(
                entity.RequiresCertification,
                AssetMasterText.ReferenceDtoOrNull(entity.CertificationType),
                entity.AssessmentRequired,
                entity.ReassessmentMonths,
                entity.UseForWorkOrderAssignment,
                entity.ShowOnMobile);
    }
}

/// <summary>
/// Proficiency levels: left out on create, the skill gets Beginner to Expert; send an empty list for none.
/// On update, a tab left out (null) is kept as it is.
/// </summary>
public sealed record CreateSkillRequest(
    string? SkillName,
    string? Code,
    string? Category,
    string? Type,
    string? Description,
    string? Icon,
    string? Status,
    List<SkillProficiencyLevelDto>? ProficiencyLevels,
    [property: JsonConverter(typeof(ReferenceListConverter))] List<MasterDataReferenceDto>? RelatedRoles,
    SkillSettingsDto? Settings,
    string? CreatedBy,
    string? ClientId,
    string? TenantId) : SkillScreenFields
{
    public SkillEntity ToEntity()
    {
        var skill = new SkillEntity
        {
            SkillName = SkillName!.Trim(),
            Code = Code!.Trim(),
            Category = PeopleOptions.Match(SkillOptions.Categories, Category) ?? AssetMasterText.TrimOrNull(Category),
            Type = PeopleOptions.Match(SkillOptions.Types, Type),
            Description = AssetMasterText.TrimOrNull(Description),
            Icon = AssetMasterText.TrimOrNull(Icon),
            ProficiencyLevels = ProficiencyLevels is null
                ? SkillOptions.DefaultLevels()
                : SkillProficiencyLevelDto.ToEntities(ProficiencyLevels),
            RelatedRoles = PeopleContractText.References(RelatedRoles),
            Settings = (Settings ?? new SkillSettingsDto(false, null, false, null, true, true)).ToEntity(),

            CreatedBy = CreatedBy,
            ClientId = ClientId,
            TenantId = TenantId,
            Status = string.IsNullOrWhiteSpace(Status)
                ? MasterDataStatuses.Active
                : PeopleContractText.ActiveInactive(Status),

            CreatedAt = DateTime.UtcNow,
            IsDeleted = false
        };

        Apply(skill);

        return skill;
    }
}

public sealed record UpdateSkillRequest(
    string? SkillName,
    string? Code,
    string? Category,
    string? Type,
    string? Description,
    string? Icon,
    string? Status,
    List<SkillProficiencyLevelDto>? ProficiencyLevels,
    [property: JsonConverter(typeof(ReferenceListConverter))] List<MasterDataReferenceDto>? RelatedRoles,
    SkillSettingsDto? Settings,
    string? UpdatedBy) : SkillScreenFields
{
    public void ApplyTo(SkillEntity skill)
    {
        skill.SkillName = SkillName!.Trim();
        skill.Code = Code!.Trim();
        skill.Category = PeopleOptions.Match(SkillOptions.Categories, Category) ?? AssetMasterText.TrimOrNull(Category);
        skill.Type = PeopleOptions.Match(SkillOptions.Types, Type);
        skill.Description = AssetMasterText.TrimOrNull(Description);
        skill.Icon = AssetMasterText.TrimOrNull(Icon);

        if (ProficiencyLevels is not null)
        {
            skill.ProficiencyLevels = SkillProficiencyLevelDto.ToEntities(ProficiencyLevels);
        }

        if (RelatedRoles is not null)
        {
            // A role given by name only keeps the id already stored for it.
            skill.RelatedRoles = PeopleContractText.References(RelatedRoles)
                .Select(role => role.Id is null ? ScreenText.Named(role.Name, skill.RelatedRoles.FirstOrDefault(known => ScreenText.Same(known.Name, role.Name)))! : role)
                .ToList();
        }

        if (Settings is not null)
        {
            skill.Settings = Settings.ToEntity();
        }

        skill.UpdatedBy = UpdatedBy;
        skill.UpdatedAt = DateTime.UtcNow;

        if (!string.IsNullOrWhiteSpace(Status))
        {
            skill.Status = PeopleContractText.ActiveInactive(Status);
        }

        Apply(skill);
    }
}

public sealed record UpdateSkillStatusRequest(
    string? Status,
    string? UpdatedBy);

public sealed record SkillOptionsResponse(
    string[] Categories,
    string[] Types,
    string[] Statuses,
    string[] DefaultProficiencyLevels);

/// <summary>ProficiencyRange is the list column, e.g. "Beginner - Expert"; null when the skill has no levels.</summary>
public sealed record SkillResponse(
    string Id,
    string SkillName,
    string Code,
    string? Category,
    string? Type,
    string? Description,
    string? Icon,
    List<SkillProficiencyLevelDto> ProficiencyLevels,
    string? ProficiencyRange,
    List<string> RelatedRoles,
    List<MasterDataReferenceDto> RelatedRoleDetails,
    SkillSettingsDto? Settings,
    string? CreatedBy,
    DateTime? CreatedAt,
    string? UpdatedBy,
    DateTime? UpdatedAt,
    string? ClientId,
    string? TenantId,
    string? Status,
    bool IsDeleted) : SkillScreenFields
{
    public static SkillResponse FromEntity(SkillEntity skill)
    {
        var levels = SkillProficiencyLevelDto.FromEntities(skill.ProficiencyLevels);

        var response = new SkillResponse(
            skill.Id ?? string.Empty,
            skill.SkillName ?? string.Empty,
            skill.Code ?? string.Empty,
            skill.Category,
            skill.Type,
            skill.Description,
            skill.Icon,
            levels,
            levels.Count switch
            {
                0 => null,
                1 => levels[0].Level,
                _ => $"{levels[0].Level} - {levels[^1].Level}"
            },
            (skill.RelatedRoles ?? []).Select(role => role.Name).ToList(),
            PeopleContractText.ReferenceDtos(skill.RelatedRoles),
            SkillSettingsDto.FromEntity(skill.Settings),
            skill.CreatedBy,
            skill.CreatedAt,
            skill.UpdatedBy,
            skill.UpdatedAt,
            skill.ClientId,
            skill.TenantId,
            skill.Status,
            skill.IsDeleted
        );

        response.Fill(skill);

        return response;
    }
}
