using A360.Wip.Api.Contracts;

namespace A360.Wip.Api.Validation;

public static class PermitMasterValidationExtensions
{
    /// <summary>On create Permit Title, Related Job, Valid From and Valid To are required; on update only the fields sent are checked.</summary>
    public static Dictionary<string, string[]> Validate(this SavePermitRequest request, bool isCreate)
    {
        var errors = new Dictionary<string, string[]>();

        if ((isCreate || request.PermitTitle is not null) && string.IsNullOrWhiteSpace(request.PermitTitle))
        {
            errors["PermitTitle"] = ["Permit Title is required."];
        }
        else if (request.PermitTitle?.Trim().Length > 200)
        {
            errors["PermitTitle"] = ["Permit Title must be 200 characters or fewer."];
        }

        if (isCreate && request.RequestedJob is null)
        {
            errors["RelatedJob"] = ["Related Job is required."];
        }

        if (isCreate && request.ValidFrom is null)
        {
            errors["ValidFrom"] = ["Valid From is required."];
        }

        if (isCreate && request.ValidTo is null)
        {
            errors["ValidTo"] = ["Valid To is required."];
        }

        if (request.ValidFrom is { } from && request.ValidTo is { } to && to <= from)
        {
            errors["ValidTo"] = ["Valid To must be after Valid From."];
        }

        if (request.Checklist?.Count > 50)
        {
            errors["Checklist"] = ["A permit can have up to 50 checks."];
        }

        return errors;
    }
}
