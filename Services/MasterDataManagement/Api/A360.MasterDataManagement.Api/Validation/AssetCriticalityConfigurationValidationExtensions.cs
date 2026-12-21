using System.Text.RegularExpressions;
using A360.MasterDataManagement.Api.Contracts;

namespace A360.MasterDataManagement.Api.Validation;

public static partial class AssetCriticalityConfigurationValidationExtensions
{
    public static readonly string[] Methods = ["WeightedSum", "Highest"];

    [GeneratedRegex("^[A-Z0-9][A-Z0-9_-]{0,29}$")]
    private static partial Regex CodePattern();

    public static Dictionary<string, string[]> Validate(this SaveAssetCriticalityConfigurationRequest request)
    {
        var errors = new Dictionary<string, string[]>();

        if (request.Version < 1)
        {
            errors["Version"] = ["Version must be the configuration version you loaded"];
        }

        var criterionStatus = ValidateCriteria(errors, request.Criteria);
        ValidateTemplates(errors, request.Templates, criterionStatus);
        ValidateScoring(errors, request.ScoringRules, criterionStatus);
        ValidateLevels(errors, "ApprovalMatrix", (request.ApprovalMatrix ?? []).Select(rule => rule?.Level));
        ValidateLevels(errors, "ReassessmentRules", (request.ReassessmentRules ?? []).Select(rule => rule?.Level));

        var approvalProblems = new List<string>();
        foreach (var rule in request.ApprovalMatrix ?? [])
        {
            var label = rule.Level?.Name ?? rule.Level?.Id ?? "A level";
            if (rule.ApprovalRequired && AssetMasterText.CleanOptions(rule.ApproverRoles).Count == 0)
            {
                approvalProblems.Add($"{label}: pick at least one approver role");
            }

            if (rule.ApprovalRequired && rule.ApprovalSteps is < 1 or > 5)
            {
                approvalProblems.Add($"{label}: approval steps must be between 1 and 5");
            }

            if (rule.EscalateAfterHours is < 1 or > 720)
            {
                approvalProblems.Add($"{label}: escalation must be between 1 and 720 hours");
            }
        }

        AddAll(errors, "ApprovalMatrix", approvalProblems);

        var reassessmentProblems = new List<string>();
        foreach (var rule in request.ReassessmentRules ?? [])
        {
            var label = rule.Level?.Name ?? rule.Level?.Id ?? "A level";
            if (rule.FrequencyMonths is < 1 or > 120)
            {
                reassessmentProblems.Add($"{label}: frequency must be between 1 and 120 months");
            }

            if (rule.ReminderDaysBefore is < 0 or > 365)
            {
                reassessmentProblems.Add($"{label}: reminder must be between 0 and 365 days before");
            }
        }

        AddAll(errors, "ReassessmentRules", reassessmentProblems);

        return errors;
    }

    /// <summary>Criterion code → active, for the templates and overrides to check against.</summary>
    private static Dictionary<string, bool> ValidateCriteria(Dictionary<string, string[]> errors, List<CriticalityCriterionDto>? criteria)
    {
        var status = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        var problems = new List<string>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (criteria is null || criteria.Count == 0)
        {
            errors["Criteria"] = ["Add at least one assessment criterion"];
            return status;
        }

        for (var i = 0; i < criteria.Count; i++)
        {
            var criterion = criteria[i];
            var code = CriticalityConfigText.Code(criterion?.Code);
            var label = string.IsNullOrWhiteSpace(criterion?.Name) ? $"Criterion {i + 1}" : $"'{criterion.Name.Trim()}'";

            if (!CodePattern().IsMatch(code))
            {
                problems.Add($"{label}: code must be 1-30 letters, digits, - or _");
            }
            else if (status.ContainsKey(code))
            {
                problems.Add($"{label}: code {code} is used more than once");
            }
            else
            {
                status[code] = CriticalityConfigText.IsActive(CriticalityConfigText.Status(criterion!.Status));
            }

            if (string.IsNullOrWhiteSpace(criterion?.Name))
            {
                problems.Add($"{label}: name is required");
            }
            else if (!names.Add(criterion.Name.Trim()))
            {
                problems.Add($"{label}: name is used more than once");
            }

            var scores = new HashSet<int>();
            foreach (var guidance in criterion?.ScoreGuidance ?? [])
            {
                if (guidance.Score is < 1 or > 10 || !scores.Add(guidance.Score))
                {
                    problems.Add($"{label}: guidance scores must be different numbers from 1 to 10");
                    break;
                }

                if (string.IsNullOrWhiteSpace(guidance.Label))
                {
                    problems.Add($"{label}: score {guidance.Score} needs a label");
                    break;
                }
            }
        }

        AddAll(errors, "Criteria", problems);
        return status;
    }

    private static void ValidateTemplates(
        Dictionary<string, string[]> errors,
        List<CriticalityTemplateDto>? templates,
        Dictionary<string, bool> criterionStatus)
    {
        var problems = new List<string>();
        var codes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var categoryOwners = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var activeDefaults = 0;
        var activeTemplates = 0;

        foreach (var template in templates ?? [])
        {
            var code = CriticalityConfigText.Code(template?.Code);
            var label = string.IsNullOrWhiteSpace(template?.Name) ? (code.Length > 0 ? code : "A template") : $"'{template.Name.Trim()}'";
            var active = CriticalityConfigText.IsActive(CriticalityConfigText.Status(template?.Status));

            if (!CodePattern().IsMatch(code))
            {
                problems.Add($"{label}: template code must be 1-30 letters, digits, - or _");
            }
            else if (!codes.Add(code))
            {
                problems.Add($"{label}: template code {code} is used more than once");
            }

            if (string.IsNullOrWhiteSpace(template?.Name))
            {
                problems.Add($"{label}: template name is required");
            }

            var rows = template?.Criteria ?? [];
            if (rows.Count == 0)
            {
                problems.Add($"{label}: add at least one criterion");
            }

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in rows)
            {
                var criterionCode = CriticalityConfigText.Code(row?.CriterionCode);
                if (!criterionStatus.TryGetValue(criterionCode, out var criterionActive))
                {
                    problems.Add($"{label}: criterion '{row?.CriterionCode}' is not in the Assessment Criteria");
                }
                else if (active && !criterionActive)
                {
                    problems.Add($"{label}: criterion {criterionCode} is inactive");
                }

                if (!seen.Add(criterionCode))
                {
                    problems.Add($"{label}: criterion {criterionCode} is listed twice");
                }

                if (row is null || row.Weight <= 0 || row.Weight > 100)
                {
                    problems.Add($"{label}: weight of {criterionCode} must be above 0 and at most 100");
                }
            }

            var total = rows.Where(row => row is not null).Sum(row => row.Weight);
            if (active && rows.Count > 0 && Math.Abs(total - 100) > 0.01m)
            {
                problems.Add($"{label}: weights must total 100% (now {total}%)");
            }

            if (active)
            {
                activeTemplates++;
                if (template!.IsDefault)
                {
                    activeDefaults++;
                }

                foreach (var category in template.Categories ?? [])
                {
                    var key = category?.Id?.Trim() is { Length: > 0 } id ? id : category?.Name?.Trim();
                    if (string.IsNullOrEmpty(key))
                    {
                        continue;
                    }

                    if (categoryOwners.TryGetValue(key, out var owner))
                    {
                        problems.Add($"{label}: category '{category!.Name ?? key}' is already the default category of '{owner}'");
                    }
                    else
                    {
                        categoryOwners[key] = template.Name?.Trim() ?? code;
                    }
                }
            }
        }

        if (activeTemplates > 0 && activeDefaults != 1)
        {
            problems.Add(activeDefaults == 0
                ? "Mark one active template as the default template"
                : "Only one active template can be the default template");
        }

        AddAll(errors, "Templates", problems);
    }

    private static void ValidateScoring(
        Dictionary<string, string[]> errors,
        CriticalityScoringRulesDto? rules,
        Dictionary<string, bool> criterionStatus)
    {
        if (rules is null)
        {
            errors["ScoringRules"] = ["Scoring rules are required"];
            return;
        }

        var problems = new List<string>();

        if (!string.IsNullOrWhiteSpace(rules.Method) && !Methods.Contains(rules.Method.Trim(), StringComparer.OrdinalIgnoreCase))
        {
            problems.Add($"Method must be one of {string.Join(", ", Methods)}");
        }

        var minScore = rules.MinCriterionScore ?? 1;
        var maxScore = rules.MaxCriterionScore ?? 5;
        if (minScore < 0 || maxScore > 10 || minScore >= maxScore)
        {
            problems.Add("Criterion scores must run from a lower to a higher number between 0 and 10");
        }

        if (rules.Decimals is < 0 or > 3)
        {
            problems.Add("Decimals must be between 0 and 3");
        }

        var bands = rules.Bands ?? [];
        if (bands.Count == 0)
        {
            problems.Add("Add at least one score band");
        }

        foreach (var band in bands)
        {
            var label = band?.Level?.Name ?? band?.Level?.Id ?? "A band";
            if (band is null || band.MinScore < 0 || band.MaxScore > 100 || band.MinScore > band.MaxScore)
            {
                problems.Add($"{label}: band must run from a lower to a higher score between 0 and 100");
            }
        }

        var ordered = bands.Where(band => band is not null).OrderBy(band => band.MinScore).ToList();
        for (var i = 1; i < ordered.Count; i++)
        {
            if (ordered[i].MinScore <= ordered[i - 1].MaxScore)
            {
                problems.Add($"Bands '{ordered[i - 1].Level?.Name}' and '{ordered[i].Level?.Name}' overlap");
            }
        }

        var overrideCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rule in rules.Overrides ?? [])
        {
            var code = CriticalityConfigText.Code(rule?.Code);
            var label = code.Length > 0 ? code : "An override";

            if (!CodePattern().IsMatch(code))
            {
                problems.Add($"{label}: override code must be 1-30 letters, digits, - or _");
            }
            else if (!overrideCodes.Add(code))
            {
                problems.Add($"{label}: override code is used more than once");
            }

            if (!criterionStatus.ContainsKey(CriticalityConfigText.Code(rule?.CriterionCode)))
            {
                problems.Add($"{label}: criterion '{rule?.CriterionCode}' is not in the Assessment Criteria");
            }

            if (rule is null || rule.MinCriterionScore < minScore || rule.MinCriterionScore > maxScore)
            {
                problems.Add($"{label}: the criterion score must be between {minScore} and {maxScore}");
            }

            if (rule?.MinimumLevel is null || (string.IsNullOrWhiteSpace(rule.MinimumLevel.Id) && string.IsNullOrWhiteSpace(rule.MinimumLevel.Name)))
            {
                problems.Add($"{label}: pick the minimum criticality level");
            }
        }

        AddAll(errors, "ScoringRules", problems);
        ValidateLevels(errors, "ScoringRules.Bands", bands.Select(band => band?.Level));
    }

    private static void ValidateLevels(Dictionary<string, string[]> errors, string field, IEnumerable<MasterDataReferenceDto?> levels)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var problems = new List<string>();

        foreach (var level in levels)
        {
            var key = level?.Id?.Trim() is { Length: > 0 } id ? id : level?.Name?.Trim();
            if (string.IsNullOrEmpty(key))
            {
                problems.Add("Every row needs a criticality level");
            }
            else if (!seen.Add(key))
            {
                problems.Add($"Criticality level '{level!.Name ?? key}' is listed more than once");
            }
        }

        AddAll(errors, field, problems);
    }

    private static void AddAll(Dictionary<string, string[]> errors, string field, List<string> problems)
    {
        if (problems.Count > 0)
        {
            errors[field] = errors.TryGetValue(field, out var existing)
                ? [.. existing, .. problems.Distinct()]
                : problems.Distinct().ToArray();
        }
    }
}
