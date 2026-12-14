using A360.Wip.Api.Contracts;
using A360.Wip.Domain.Entities;

namespace A360.Wip.Api.Validation;

public static class JobOrderValidationExtensions
{
    public static Dictionary<string, string[]> Validate(this CreateJobOrderRequest request)
    {
        var errors = new Dictionary<string, string[]>();

        if (string.IsNullOrWhiteSpace(request.TemplateId))
        {
            errors["TemplateId"] = ["Template is required."];
        }

        if (request.JobOrderNo is { Length: > 30 })
        {
            errors["JobOrderNo"] = ["Job Order No. must be 30 characters or fewer."];
        }

        Common(errors, request.JobName, request.AllLinkedAssets(), request.LocationId, request.Location, request.Priority,
            request.PlannedStart, request.DueDate);

        return errors;
    }

    public static Dictionary<string, string[]> Validate(this UpdateJobOrderRequest request)
    {
        var errors = new Dictionary<string, string[]>();

        Common(errors, request.JobName, request.AllLinkedAssets(), request.LocationId, request.Location, request.Priority,
            request.PlannedStart, request.DueDate);

        return errors;
    }

    private static void Common(
        Dictionary<string, string[]> errors,
        string? jobName,
        List<string> linkedAssets,
        string? locationId,
        string? location,
        string? priority,
        DateTime? plannedStart,
        DateTime? dueDate)
    {
        if (string.IsNullOrWhiteSpace(jobName))
        {
            errors["JobName"] = ["Job Name is required."];
        }
        else if (jobName.Trim().Length > 150)
        {
            errors["JobName"] = ["Job Name must be 150 characters or fewer."];
        }

        if (linkedAssets.Count == 0)
        {
            errors["LinkedAsset"] = ["Linked Asset is required."];
        }

        if (string.IsNullOrWhiteSpace(locationId) && string.IsNullOrWhiteSpace(location))
        {
            errors["Location"] = ["Location / Area is required."];
        }

        if (!string.IsNullOrWhiteSpace(priority) && JobTemplatePriorities.Normalize(priority) is null)
        {
            errors["Priority"] = [$"Priority must be one of: {string.Join(", ", JobTemplatePriorities.All)}."];
        }

        if (plannedStart is null)
        {
            errors["PlannedStart"] = ["Planned Start is required."];
        }

        if (dueDate is null)
        {
            errors["DueDate"] = ["Due Date is required."];
        }
        else if (plannedStart is not null && dueDate < plannedStart)
        {
            errors["DueDate"] = ["Due Date cannot be before Planned Start."];
        }
    }
}
