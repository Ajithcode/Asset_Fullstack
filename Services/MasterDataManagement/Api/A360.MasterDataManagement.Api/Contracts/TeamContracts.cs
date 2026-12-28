using A360.MasterDataManagement.Domain.ValueObjects;
using TeamEntity = A360.MasterDataManagement.Domain.Entities.Team;

namespace A360.MasterDataManagement.Api.Contracts;

public static class TeamOptions
{
    public static readonly string[] AssignmentMethods = ["Manual", "Round Robin", "Least Workload", "Skill Based"];
}

/// <summary>A role inside the team. Send its Id to keep an existing one; leave it out for a new one.</summary>
public sealed record TeamRoleDto(
    string? Id,
    string? RoleName,
    string? Responsibilities,
    List<MasterDataReferenceDto>? Members)
{
    public static List<TeamRole> ToEntities(IEnumerable<TeamRoleDto>? roles, IEnumerable<TeamRole>? existing = null)
    {
        var existingIds = existing?.Select(role => role.Id).ToHashSet() ?? [];

        return (roles ?? [])
            .Select(role => new TeamRole
            {
                Id = AssetMasterText.KeepOrNewId(role.Id, existingIds),
                RoleName = role.RoleName!.Trim(),
                Responsibilities = AssetMasterText.TrimOrNull(role.Responsibilities),
                Members = PeopleContractText.References(role.Members)
            })
            .ToList();
    }

    public static List<TeamRoleDto> FromEntities(IEnumerable<TeamRole>? roles)
    {
        return (roles ?? [])
            .Select(role => new TeamRoleDto(role.Id, role.RoleName, role.Responsibilities, PeopleContractText.ReferenceDtos(role.Members)))
            .ToList();
    }
}

public sealed record TeamSettingsDto(
    MasterDataReferenceDto? Shift,
    MasterDataReferenceDto? Site,
    MasterDataReferenceDto? Location,
    bool AutoAssignWorkOrders,
    string? AssignmentMethod,
    int? MaxOpenWorkOrders,
    string? TeamEmail,
    bool? NotifyMembersOnAssignment)
{
    public TeamSettings ToEntity()
    {
        return new TeamSettings
        {
            Shift = AssetMasterText.ReferenceOrNull(Shift),
            Site = AssetMasterText.ReferenceOrNull(Site),
            Location = AssetMasterText.ReferenceOrNull(Location),
            AutoAssignWorkOrders = AutoAssignWorkOrders,
            AssignmentMethod = PeopleOptions.Match(TeamOptions.AssignmentMethods, AssignmentMethod) ?? (AutoAssignWorkOrders ? "Round Robin" : "Manual"),
            MaxOpenWorkOrders = MaxOpenWorkOrders,
            TeamEmail = AssetMasterText.TrimOrNull(TeamEmail),
            NotifyMembersOnAssignment = NotifyMembersOnAssignment ?? true
        };
    }

    public static TeamSettingsDto? FromEntity(TeamSettings? entity)
    {
        return entity is null
            ? null
            : new TeamSettingsDto(
                AssetMasterText.ReferenceDtoOrNull(entity.Shift),
                AssetMasterText.ReferenceDtoOrNull(entity.Site),
                AssetMasterText.ReferenceDtoOrNull(entity.Location),
                entity.AutoAssignWorkOrders,
                entity.AssignmentMethod,
                entity.MaxOpenWorkOrders,
                entity.TeamEmail,
                entity.NotifyMembersOnAssignment);
    }
}

// Members are technicians picked by id; each one's assigned team is set to this team. The team leader is
// always made a member. On update, leaving Members out keeps the current members, while an empty list
// removes them all (except the leader). Roles and Settings left out on update are kept as they are.
public sealed record CreateTeamRequest(
    string? TeamName,
    string? Code,
    MasterDataReferenceDto? Department,
    MasterDataReferenceDto? TeamLeader,
    string? Description,
    List<MasterDataReferenceDto>? Members,
    List<TeamRoleDto>? Roles,
    TeamSettingsDto? Settings,
    string? Status,
    string? CreatedBy,
    string? ClientId,
    string? TenantId) : TeamScreenFields
{
    public TeamEntity ToEntity()
    {
        var team = new TeamEntity
        {
            TeamName = TeamName!.Trim(),
            Code = Code!.Trim(),
            Department = Department?.ToReference(),
            TeamLeader = TeamLeader?.ToReference(),
            Description = string.IsNullOrWhiteSpace(Description) ? null : Description.Trim(),
            Roles = TeamRoleDto.ToEntities(Roles),
            Settings = (Settings ?? new TeamSettingsDto(null, null, null, false, null, null, null, true)).ToEntity(),

            CreatedBy = CreatedBy,
            ClientId = ClientId,
            TenantId = TenantId,
            Status = string.IsNullOrWhiteSpace(Status) ? MasterDataStatuses.Active : TeamStatuses.Normalize(Status),

            CreatedAt = DateTime.UtcNow,
            IsDeleted = false
        };

        Apply(team);

        return team;
    }
}

public sealed record UpdateTeamRequest(
    string? TeamName,
    string? Code,
    MasterDataReferenceDto? Department,
    MasterDataReferenceDto? TeamLeader,
    string? Description,
    List<MasterDataReferenceDto>? Members,
    List<TeamRoleDto>? Roles,
    TeamSettingsDto? Settings,
    string? Status,
    string? UpdatedBy) : TeamScreenFields
{
    public void ApplyTo(TeamEntity team)
    {
        team.TeamName = TeamName!.Trim();
        team.Code = Code!.Trim();
        team.Department = Department?.ToReference();
        team.TeamLeader = TeamLeader?.ToReference();
        team.Description = string.IsNullOrWhiteSpace(Description) ? null : Description.Trim();

        if (Roles is not null)
        {
            team.Roles = TeamRoleDto.ToEntities(Roles, team.Roles);
        }

        if (Settings is not null)
        {
            team.Settings = Settings.ToEntity();
        }

        team.UpdatedBy = UpdatedBy;
        team.UpdatedAt = DateTime.UtcNow;

        if (!string.IsNullOrWhiteSpace(Status))
        {
            team.Status = TeamStatuses.Normalize(Status);
        }

        Apply(team);
    }
}

public sealed record UpdateTeamStatusRequest(
    string? Status,
    string? UpdatedBy);

public sealed record TeamResponse(
    string Id,
    string TeamName,
    string Code,
    MasterDataReferenceDto? Department,
    MasterDataReferenceDto? TeamLeader,
    string? Description,
    IReadOnlyList<MasterDataReferenceDto> Members,
    int MemberCount,
    List<TeamRoleDto> Roles,
    TeamSettingsDto? Settings,
    string? CreatedBy,
    DateTime? CreatedAt,
    string? UpdatedBy,
    DateTime? UpdatedAt,
    string? ClientId,
    string? TenantId,
    string? Status,
    bool IsDeleted) : TeamScreenFields
{
    public static TeamResponse FromEntity(
        TeamEntity team,
        IReadOnlyList<MasterDataReferenceDto> members)
    {
        var response = new TeamResponse(
            team.Id ?? string.Empty,
            team.TeamName ?? string.Empty,
            team.Code ?? string.Empty,
            team.Department is null
                ? null
                : MasterDataReferenceDto.FromReference(team.Department),
            team.TeamLeader is null
                ? null
                : MasterDataReferenceDto.FromReference(team.TeamLeader),
            team.Description,
            members,
            members.Count,
            TeamRoleDto.FromEntities(team.Roles),
            TeamSettingsDto.FromEntity(team.Settings),
            team.CreatedBy,
            team.CreatedAt,
            team.UpdatedBy,
            team.UpdatedAt,
            team.ClientId,
            team.TenantId,
            team.Status,
            team.IsDeleted
        );

        response.Fill(team);

        return response;
    }
}

public sealed record TeamOptionsResponse(
    string[] AssignmentMethods,
    string[] Statuses);
