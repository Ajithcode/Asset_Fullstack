using A360.Wip.Api.Contracts;
using A360.Wip.Domain.Entities;

namespace A360.Wip.Api.Validation;

public static class SlaMasterValidationExtensions
{
    /// <summary>On create SLA Name, Response and Resolution are required; on update only the fields sent are checked.</summary>
    public static Dictionary<string, string[]> Validate(this SaveSlaRequest request, bool isCreate)
    {
        var errors = new Dictionary<string, string[]>();

        if ((isCreate || request.SlaName is not null) && string.IsNullOrWhiteSpace(request.SlaName))
        {
            errors["SlaName"] = ["SLA Name is required."];
        }
        else if (request.SlaName?.Trim().Length > 150)
        {
            errors["SlaName"] = ["SLA Name must be 150 characters or fewer."];
        }

        if (isCreate && request.Response is null)
        {
            errors["ResponseMinutes"] = ["Response (min) is required."];
        }
        else if (request.Response is <= 0)
        {
            errors["ResponseMinutes"] = ["Response must be more than 0 minutes."];
        }

        if (isCreate && request.Resolution is null)
        {
            errors["ResolutionMinutes"] = ["Resolution (min) is required."];
        }
        else if (request.Resolution is <= 0)
        {
            errors["ResolutionMinutes"] = ["Resolution must be more than 0 minutes."];
        }

        if (request.Response is > 0 && request.Resolution is > 0 && request.Resolution < request.Response)
        {
            errors["ResolutionMinutes"] = ["Resolution cannot be shorter than response."];
        }

        if (!string.IsNullOrWhiteSpace(request.Priority) && SlaDefaults.NormalizePriority(request.Priority) is null)
        {
            errors["Priority"] = [$"Priority must be one of: {string.Join(", ", SlaDefaults.Priorities)}."];
        }

        if (!string.IsNullOrWhiteSpace(request.Status)
            && !SlaStatuses.Stored.Contains(SlaStatuses.Normalize(request.Status)))
        {
            errors["Status"] = ["Status must be Active or Inactive."];
        }

        if (request.EffectiveFrom is { } from && request.ExpiresOn is { } to && to < from)
        {
            errors["ExpiresOn"] = ["Expiry cannot be before the effective date."];
        }

        if (SaveSlaRequest.Clean(request.SlaCode) is { } code && (code.Length > 30 || !code.All(c => char.IsLetterOrDigit(c) || c is '-' or '_')))
        {
            errors["SlaCode"] = ["SLA Code may have up to 30 letters, digits, '-' or '_'."];
        }

        if (request.Rules is { } rules)
        {
            if (rules.FirstOrDefault(r => SlaRuleStages.Normalize(r.Stage) is null) is { } badStage)
            {
                errors["Rules"] = [$"Unknown rule stage '{badStage.Stage}'. Use one of: {string.Join(", ", SlaRuleStages.All)}."];
            }
            else if (rules.Any(r => r.Target is not > 0))
            {
                errors["Rules"] = ["Each rule needs a target of more than 0 minutes."];
            }
            else if (rules.GroupBy(r => SlaRuleStages.Normalize(r.Stage)).Any(g => g.Count() > 1))
            {
                errors["Rules"] = ["Each stage can have one rule."];
            }
        }

        if (request.Escalations is { } escalations)
        {
            if (escalations.Any(e => e.After is < 0))
            {
                errors["Escalations"] = ["Escalate after cannot be negative."];
            }
            else if (escalations.Any(e => e.Level is < 1))
            {
                errors["Escalations"] = ["Escalation levels start at 1."];
            }
        }

        return errors;
    }
}
