using A360.Wip.Api.Contracts;
using A360.Wip.Domain.Entities;

namespace A360.Wip.Api.Validation;

public static class ResourceMasterValidationExtensions
{
    /// <summary>Name and Role / Skill are the dialog's mandatory fields; the rest are checked when sent.</summary>
    public static Dictionary<string, string[]> Validate(this SaveResourceMasterRequest request, bool isCreate)
    {
        var errors = new Dictionary<string, string[]>();

        if (isCreate || request.ResourceName is not null)
        {
            if (string.IsNullOrWhiteSpace(request.ResourceName))
            {
                errors["ResourceName"] = ["Name is required."];
            }
            else if (request.ResourceName.Trim().Length > 150)
            {
                errors["ResourceName"] = ["Name must be 150 characters or fewer."];
            }
        }

        if ((isCreate || request.RoleSkill is not null) && string.IsNullOrWhiteSpace(request.RoleSkill))
        {
            errors["RoleSkill"] = ["Role / Skill is required."];
        }

        if (request.ResourceId is { Length: > 30 })
        {
            errors["ResourceId"] = ["Resource ID must be 30 characters or fewer."];
        }

        if (!string.IsNullOrWhiteSpace(request.ResourceType) && ResourceTypes.Normalize(request.ResourceType) is null)
        {
            errors["ResourceType"] = [$"Type must be one of: {string.Join(", ", ResourceTypes.All)}."];
        }

        if (!string.IsNullOrWhiteSpace(request.Availability) && ResourceAvailability.Normalize(request.Availability) is null)
        {
            errors["Availability"] = [$"Availability must be one of: {string.Join(", ", ResourceAvailability.All)}."];
        }

        if (!string.IsNullOrWhiteSpace(request.Status) && ResourceStatuses.Normalize(request.Status) is null)
        {
            errors["Status"] = [$"Status must be one of: {string.Join(", ", ResourceStatuses.All)}."];
        }

        if (request.HourlyRate is < 0 or > 100000)
        {
            errors["HourlyRate"] = ["Hourly Rate must be between 0 and 100,000 AED."];
        }

        if (request.UtilizationPercent is < 0 or > 100)
        {
            errors["UtilizationPercent"] = ["Utilization must be between 0 and 100%."];
        }

        if (!string.IsNullOrWhiteSpace(request.Email) && !request.Email.Contains('@'))
        {
            errors["Email"] = ["Email is not valid."];
        }

        if (request.Description is { Length: > 1000 })
        {
            errors["Description"] = ["Description must be 1000 characters or fewer."];
        }

        return errors;
    }
}
