using A360.Administration.Api.Contracts;
using A360.Domain.Policies;

namespace A360.Administration.Api.Validation;

public static class MovementCustodyPolicyValidationExtensions
{
    public static readonly string[] Statuses = ["Active", "Inactive"];
    private static readonly string[] CustodianTypes = ["Employee", "Department", "Vendor", "Other"];

    public static Dictionary<string, string[]> Validate(this SaveMovementCustodyPolicyRequest request)
    {
        var errors = new Dictionary<string, string[]>();

        if (string.IsNullOrWhiteSpace(request.PolicyName))
        {
            errors["PolicyName"] = ["PolicyName is required"];
        }
        else if (request.PolicyName.Trim().Length > 150)
        {
            errors["PolicyName"] = ["PolicyName must be at most 150 characters"];
        }

        if (MovementCustodyPolicyTypes.Normalize(request.PolicyType) is null)
        {
            errors["PolicyType"] = [$"PolicyType must be one of: {string.Join(", ", MovementCustodyPolicyTypes.All)}"];
        }

        var level = PolicyScopeLevels.Normalize(request.ScopeLevel ?? PolicyScopeLevels.Company);
        if (level is null)
        {
            errors["ScopeLevel"] = [$"ScopeLevel must be one of: {string.Join(", ", PolicyScopeLevels.All)}"];
        }
        else if (level != PolicyScopeLevels.Company && string.IsNullOrWhiteSpace(request.ScopeId))
        {
            errors["ScopeId"] = [$"ScopeId is required for a {level} policy"];
        }

        if (request.EffectiveFrom is { } from && request.EffectiveTo is { } to && to <= from)
        {
            errors["EffectiveTo"] = ["EffectiveTo must be after EffectiveFrom"];
        }

        if (!string.IsNullOrWhiteSpace(request.Status) && !Statuses.Contains(request.Status.Trim(), StringComparer.OrdinalIgnoreCase))
        {
            errors["Status"] = ["Status must be Active or Inactive"];
        }

        if (request.Rules is { } rules)
        {
            Positive(errors, "Rules.MaxDurationHours", rules.MaxDurationHours);
            Positive(errors, "Rules.FreshnessHours", rules.FreshnessHours);
            Positive(errors, "Rules.MaxTransitHours", rules.MaxTransitHours);
            Positive(errors, "Rules.MaxCustodyDays", rules.MaxCustodyDays);
            Positive(errors, "Rules.AcknowledgementHours", rules.AcknowledgementHours);
            Positive(errors, "Rules.MaxAdvanceDays", rules.MaxAdvanceDays);
            Positive(errors, "Rules.MovingWithinMinutes", rules.MovingWithinMinutes);
            if (rules.OverdueGraceMinutes is < 0)
            {
                errors["Rules.OverdueGraceMinutes"] = ["OverdueGraceMinutes cannot be negative"];
            }

            if (rules.AllowedCustodianTypes?.FirstOrDefault(type => !CustodianTypes.Contains(type, StringComparer.OrdinalIgnoreCase)) is { } bad)
            {
                errors["Rules.AllowedCustodianTypes"] = [$"'{bad}' is not a custodian type ({string.Join(", ", CustodianTypes)})"];
            }

            if (rules.ApprovalLevels?.Any(approval => string.IsNullOrWhiteSpace(approval.Role)) == true)
            {
                errors["Rules.ApprovalLevels"] = ["Every approval level needs a Role"];
            }
        }

        return errors;
    }

    private static void Positive(Dictionary<string, string[]> errors, string field, double? value)
    {
        if (value is <= 0)
        {
            errors[field] = [$"{field["Rules.".Length..]} must be greater than zero"];
        }
    }
}
