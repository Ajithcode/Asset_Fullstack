using A360.MasterDataManagement.Api.Contracts;

namespace A360.MasterDataManagement.Api.Validation;

public static class TeamValidationExtensions
{
    public static Dictionary<string, string[]> Validate(
        this CreateTeamRequest request)
    {
        return request.CheckScreen(ValidateFields(request.TeamName, request.Code, request.Department, request.TeamLeader, request.Members, request.Description, request.Status, request.Roles, request.Settings));
    }

    public static Dictionary<string, string[]> Validate(
        this UpdateTeamRequest request)
    {
        return request.CheckScreen(ValidateFields(request.TeamName, request.Code, request.Department, request.TeamLeader, request.Members, request.Description, request.Status, request.Roles, request.Settings));
    }

    public static Dictionary<string, string[]> Validate(
        this UpdateTeamStatusRequest request)
    {
        var errors = new Dictionary<string, string[]>();

        TeamStatuses.Validate(errors, request.Status, required: true);

        return errors;
    }

    private static Dictionary<string, string[]> ValidateFields(
        string? teamName,
        string? code,
        MasterDataReferenceDto? department,
        MasterDataReferenceDto? teamLeader,
        List<MasterDataReferenceDto>? members,
        string? description,
        string? status,
        List<TeamRoleDto>? roles,
        TeamSettingsDto? settings)
    {
        var errors = new Dictionary<string, string[]>();

        if (string.IsNullOrWhiteSpace(teamName))
        {
            errors["TeamName"] =
                ["TeamName is required"];
        }

        if (string.IsNullOrWhiteSpace(code))
        {
            errors["Code"] =
                ["Code is required"];
        }

        // Department, leader and members are records in this service, so they are picked by id.
        AssetMasterSectionValidation.Reference(errors, "Department", department, "Department", required: true);
        AssetMasterSectionValidation.Description(errors, description);
        TeamStatuses.Validate(errors, status);

        if (teamLeader is not null && string.IsNullOrWhiteSpace(teamLeader.Id))
        {
            errors["TeamLeader"] =
                ["TeamLeader must have a technician id"];
        }

        if (members is not null)
        {
            if (members.Any(x => x is null || string.IsNullOrWhiteSpace(x.Id)))
            {
                errors["Members"] =
                    ["Every entry in Members needs a technician id"];
            }
            else if (members.GroupBy(x => x.Id!.Trim()).Any(x => x.Count() > 1))
            {
                errors["Members"] =
                    ["Members contains duplicate entries"];
            }
        }

        // Roles & Responsibilities
        if (roles is not null)
        {
            if (roles.Count > 50)
            {
                errors["Roles"] = ["A team can have at most 50 roles"];
            }

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (var i = 0; i < roles.Count && roles.Count <= 50; i++)
            {
                var role = roles[i];
                var prefix = $"Roles[{i}]";

                if (role is null || string.IsNullOrWhiteSpace(role.RoleName))
                {
                    errors[$"{prefix}.RoleName"] = ["Role name is required"];
                    continue;
                }

                PeopleValidation.MaxLength(errors, $"{prefix}.RoleName", role.RoleName, "Role name", 100);
                PeopleValidation.MaxLength(errors, $"{prefix}.Responsibilities", role.Responsibilities, "Responsibilities", 1000);

                if (!seen.Add(role.RoleName.Trim()))
                {
                    errors[$"{prefix}.RoleName"] = [$"Role '{role.RoleName.Trim()}' is listed more than once"];
                }

                if (role.Members?.Any(member => member is null || string.IsNullOrWhiteSpace(member.Id)) == true)
                {
                    errors[$"{prefix}.Members"] = ["Every member of a role needs a technician id"];
                }
            }
        }

        // Settings
        if (settings is not null)
        {
            AssetMasterSectionValidation.Reference(errors, "Settings.Shift", settings.Shift, "Shift", required: false);
            AssetMasterSectionValidation.Reference(errors, "Settings.Site", settings.Site, "Site", required: false);
            AssetMasterSectionValidation.Reference(errors, "Settings.Location", settings.Location, "Location", required: false);

            if (!string.IsNullOrWhiteSpace(settings.AssignmentMethod)
                && PeopleOptions.Match(TeamOptions.AssignmentMethods, settings.AssignmentMethod) is null)
            {
                errors["Settings.AssignmentMethod"] =
                    [$"Assignment method must be one of: {string.Join(", ", TeamOptions.AssignmentMethods)}"];
            }

            if (settings.MaxOpenWorkOrders is < 1 or > 5000)
            {
                errors["Settings.MaxOpenWorkOrders"] = ["Maximum open work orders must be between 1 and 5000"];
            }

            AssetMasterSectionValidation.Email(errors, "Settings.TeamEmail", settings.TeamEmail, "Team email");
        }

        return errors;
    }
}
