using A360.Wip.Api.Contracts;
using A360.Wip.Domain.Entities;

namespace A360.Wip.Api.Validation;

public static class MaterialConsumptionValidationExtensions
{
    /// <summary>Job Order, Consumed By, Material and Quantity are the dialog's mandatory fields.</summary>
    public static Dictionary<string, string[]> Validate(this SaveMaterialConsumptionRequest request, bool isCreate)
    {
        var errors = new Dictionary<string, string[]>();

        if (isCreate && string.IsNullOrWhiteSpace(request.JobOrderId))
        {
            errors["JobOrderId"] = ["Job Order is required."];
        }

        if (isCreate && string.IsNullOrWhiteSpace(request.ConsumedById) && string.IsNullOrWhiteSpace(request.ConsumedByName))
        {
            errors["ConsumedBy"] = ["Consumed By is required."];
        }

        var lines = request.RequestedLines();

        if (isCreate && (lines is null || lines.Count == 0))
        {
            errors["Material"] = ["Material is required."];
        }
        else if (lines is not null)
        {
            if (lines.Count == 0)
            {
                errors["Lines"] = ["Add at least one material."];
            }
            else if (lines.Any(l => l is null || (string.IsNullOrWhiteSpace(l.MaterialName) && string.IsNullOrWhiteSpace(l.MaterialCode) && string.IsNullOrWhiteSpace(l.MaterialId))))
            {
                errors["Material"] = ["Material is required for every line."];
            }
            else if (lines.Any(l => l.Quantity is null or <= 0))
            {
                errors["Quantity"] = ["Quantity must be more than 0."];
            }
            else if (lines.Any(l => l.UnitCost is < 0))
            {
                errors["UnitCost"] = ["Unit Cost cannot be negative."];
            }
        }

        if (!string.IsNullOrWhiteSpace(request.IssueType)
            && !MaterialConsumptionDefaults.IssueTypes.Contains(request.IssueType.Trim(), StringComparer.OrdinalIgnoreCase))
        {
            errors["IssueType"] = [$"Issue Type must be one of: {string.Join(", ", MaterialConsumptionDefaults.IssueTypes)}."];
        }

        if (request.ConsumedOn is { } on && on.ToUniversalTime() > DateTime.UtcNow.AddMinutes(5))
        {
            errors["ConsumedOn"] = ["Consumed On cannot be in the future."];
        }

        if (request.Remarks is { Length: > 1000 })
        {
            errors["Remarks"] = ["Remarks must be 1000 characters or fewer."];
        }

        return errors;
    }
}
