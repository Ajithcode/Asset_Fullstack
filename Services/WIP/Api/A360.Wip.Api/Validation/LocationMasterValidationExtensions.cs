using A360.Wip.Api.Contracts;
using A360.Wip.Domain.Entities;

namespace A360.Wip.Api.Validation;

public static class LocationMasterValidationExtensions
{
    /// <summary>
    /// Field checks. On create Name and Level are required, and Parent for anything below a site; on update only the
    /// fields sent are checked. Parent rules that need the other locations are checked by the endpoint.
    /// </summary>
    public static Dictionary<string, string[]> Validate(this SaveLocationRequest request, bool isCreate)
    {
        var errors = new Dictionary<string, string[]>();

        if (isCreate || request.Name is not null || request.LocationName is not null)
        {
            if (request.RequestedName is null)
            {
                errors["Name"] = ["Name is required."];
            }
            else if (request.RequestedName.Length > 150)
            {
                errors["Name"] = ["Name must be 150 characters or fewer."];
            }
        }

        var level = LocationLevels.Normalize(request.Level);

        if (isCreate)
        {
            if (level is null)
            {
                errors["Level"] = [$"Level must be one of: {string.Join(", ", LocationLevels.All)}."];
            }
            else if (level != LocationLevels.Site && string.IsNullOrWhiteSpace(request.ParentId))
            {
                errors["ParentId"] = ["Parent is required."];
            }
        }

        if (request.AreaSqm is < 0)
        {
            errors["AreaSqm"] = ["Area cannot be negative."];
        }

        if (request.Capacity is < 0)
        {
            errors["Capacity"] = ["Capacity cannot be negative."];
        }

        if (!string.IsNullOrWhiteSpace(request.Status) && LocationStatuses.Normalize(request.Status) is null)
        {
            errors["Status"] = ["Status must be Active or Inactive."];
        }

        if (SaveLocationRequest.Clean(request.LocationCode) is { } code)
        {
            if (code.Length > 30)
            {
                errors["LocationCode"] = ["Location code must be 30 characters or fewer."];
            }
            else if (!code.All(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.'))
            {
                errors["LocationCode"] = ["Location code may contain only letters, digits, '-', '_' and '.'."];
            }
        }

        return errors;
    }
}
