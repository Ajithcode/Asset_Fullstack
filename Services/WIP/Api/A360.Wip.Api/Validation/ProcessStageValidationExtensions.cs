using A360.Wip.Api.Contracts;
using A360.Wip.Domain.Entities;

namespace A360.Wip.Api.Validation;

public static class ProcessStageValidationExtensions
{
    /// <summary>
    /// Field checks that need no database. Process, Stage Name are required on create; Stage Type, Sequence
    /// and Planned Duration are filled with defaults when left out. Routing targets are checked by the endpoint.
    /// </summary>
    public static Dictionary<string, string[]> Validate(this SaveProcessStageRequest request, bool isCreate)
    {
        var errors = new Dictionary<string, string[]>();

        if (isCreate && string.IsNullOrWhiteSpace(request.ProcessMasterId))
        {
            errors["ProcessMasterId"] = ["Process is required."];
        }

        if (string.IsNullOrWhiteSpace(request.StageName))
        {
            errors["StageName"] = ["Stage Name is required."];
        }
        else if (request.StageName.Trim().Length > 150)
        {
            errors["StageName"] = ["Stage Name must be 150 characters or fewer."];
        }

        if (request.StageNo is { Length: > 20 })
        {
            errors["StageNo"] = ["Stage No. must be 20 characters or fewer."];
        }

        if (request.Sequence is < 1 or > 999)
        {
            errors["Sequence"] = ["Sequence must be between 1 and 999."];
        }

        if (SaveProcessStageRequest.MinutesOf(request.PlannedDuration) is not { } planned || planned > 1000 * 60)
        {
            errors["PlannedDuration"] = ["Planned Duration must be HH:mm (or hours) and 1000 hours or less."];
        }

        if (SaveProcessStageRequest.MinutesOf(request.SlaTarget) is not { } sla || sla > 1000 * 60)
        {
            errors["SlaTarget"] = ["SLA Target must be HH:mm (or hours) and 1000 hours or less."];
        }

        if (request.Description is { Length: > 500 })
        {
            errors["Description"] = ["Description must be 500 characters or fewer."];
        }

        if (request.EntryCriteria is { Length: > 200 }) errors["EntryCriteria"] = ["Entry Criteria must be 200 characters or fewer."];
        if (request.ExitCriteria is { Length: > 200 }) errors["ExitCriteria"] = ["Exit Criteria must be 200 characters or fewer."];

        if (!string.IsNullOrWhiteSpace(request.RoutingType) && StageRoutingTypes.Normalize(request.RoutingType) is null)
        {
            errors["RoutingType"] = [$"Routing must be one of: {string.Join(", ", StageRoutingTypes.All)}."];
        }

        if (request.RoutingRules?.Any(r => r is null || string.IsNullOrWhiteSpace(r.NextStageId)) == true)
        {
            errors["RoutingRules"] = ["Every routing rule needs a next stage."];
        }
        else if (request.RoutingRules?.Count(r => r.IsDefault == true) > 1)
        {
            errors["RoutingRules"] = ["Only one routing rule can be the default."];
        }

        if (request.Tasks?.Any(t => t is null || string.IsNullOrWhiteSpace(t.TaskName)) == true)
        {
            errors["Tasks"] = ["Task Name is required for every task."];
        }

        if (request.Checklist?.Any(item => item is null || string.IsNullOrWhiteSpace(item.Item)) == true)
        {
            errors["Checklist"] = ["Checklist item is required for every row."];
        }

        if (request.Notifications?.Any(n => n is null || string.IsNullOrWhiteSpace(n.Event)) == true)
        {
            errors["Notifications"] = ["Every notification needs an event."];
        }

        if (request.Escalations?.Any(e => e is null || string.IsNullOrWhiteSpace(e.EscalateTo) || e.AfterMinutes is < 0) == true)
        {
            errors["Escalations"] = ["Every escalation needs who to escalate to and 0 or more minutes."];
        }

        if (!string.IsNullOrWhiteSpace(request.Status) && JobTemplateStatuses.Normalize(request.Status) is null)
        {
            errors["Status"] = [$"Status must be one of: {string.Join(", ", JobTemplateStatuses.All)}."];
        }

        return errors;
    }
}
