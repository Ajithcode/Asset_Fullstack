using A360.MasterDataManagement.Domain.Entities;
using A360.MasterDataManagement.Domain.ValueObjects;

namespace A360.MasterDataManagement.Api.Contracts;

/// <summary>
/// Save Configuration: the whole page. <paramref name="Version"/> is the configuration version the page loaded; the
/// save is refused (409) when someone else saved in between. Template and scoring-rule versions are worked out by the
/// server: they go up only when their content changes.
/// </summary>
public sealed record SaveAssetCriticalityConfigurationRequest(
    int Version,
    List<CriticalityCriterionDto>? Criteria,
    List<CriticalityTemplateDto>? Templates,
    CriticalityScoringRulesDto? ScoringRules,
    List<CriticalityApprovalRuleDto>? ApprovalMatrix,
    List<CriticalityReassessmentRuleDto>? ReassessmentRules,
    string? UpdatedBy);

public sealed record CriticalityCriterionDto(
    string? Code,
    string? Name,
    string? Description,
    List<CriticalityScoreGuidanceDto>? ScoreGuidance,
    string? Status,
    int? SortOrder)
{
    public CriticalityCriterionDefinition ToEntity(int index) => new()
    {
        Code = CriticalityConfigText.Code(Code),
        Name = Name!.Trim(),
        Description = AssetMasterText.TrimOrNull(Description),
        ScoreGuidance = (ScoreGuidance ?? [])
            .OrderBy(guidance => guidance.Score)
            .Select(guidance => new CriticalityScoreGuidance
            {
                Score = guidance.Score,
                Label = guidance.Label!.Trim(),
                Description = AssetMasterText.TrimOrNull(guidance.Description)
            })
            .ToList(),
        Status = CriticalityConfigText.Status(Status),
        SortOrder = SortOrder ?? index
    };

    public static CriticalityCriterionDto FromEntity(CriticalityCriterionDefinition entity) => new(
        entity.Code,
        entity.Name,
        entity.Description,
        entity.ScoreGuidance.Select(guidance => new CriticalityScoreGuidanceDto(guidance.Score, guidance.Label, guidance.Description)).ToList(),
        entity.Status,
        entity.SortOrder);
}

public sealed record CriticalityScoreGuidanceDto(int Score, string? Label, string? Description);

public sealed record CriticalityTemplateDto(
    string? Code,
    string? Name,
    string? Industry,
    string? Description,
    string? Status,
    bool IsDefault,
    List<MasterDataReferenceDto>? Categories,
    List<CriticalityTemplateCriterionDto>? Criteria)
{
    public CriticalityAssessmentTemplate ToEntity() => new()
    {
        Code = CriticalityConfigText.Code(Code),
        Name = Name!.Trim(),
        Industry = AssetMasterText.TrimOrNull(Industry),
        Description = AssetMasterText.TrimOrNull(Description),
        Status = CriticalityConfigText.Status(Status),
        IsDefault = IsDefault,
        Categories = (Categories ?? [])
            .Where(category => !string.IsNullOrWhiteSpace(category?.Id) || !string.IsNullOrWhiteSpace(category?.Name))
            .Select(category => category.ToReference())
            .ToList(),
        Criteria = (Criteria ?? []).Select(criterion => criterion.ToEntity()).ToList()
    };
}

public sealed record CriticalityTemplateCriterionDto(string? CriterionCode, decimal Weight, bool Mandatory)
{
    public CriticalityTemplateCriterion ToEntity() => new()
    {
        CriterionCode = CriticalityConfigText.Code(CriterionCode),
        Weight = Weight,
        Mandatory = Mandatory
    };

    public static CriticalityTemplateCriterionDto FromEntity(CriticalityTemplateCriterion entity) =>
        new(entity.CriterionCode, entity.Weight, entity.Mandatory);
}

public sealed record CriticalityScoringRulesDto(
    string? Method,
    int? MinCriterionScore,
    int? MaxCriterionScore,
    int? Decimals,
    List<CriticalityScoreBandDto>? Bands,
    List<CriticalityScoreOverrideDto>? Overrides);

public sealed record CriticalityScoreBandDto(MasterDataReferenceDto? Level, decimal MinScore, decimal MaxScore)
{
    public CriticalityScoreBand ToEntity() => new() { Level = Level!.ToReference(), MinScore = MinScore, MaxScore = MaxScore };

    public static CriticalityScoreBandDto FromEntity(CriticalityScoreBand entity) =>
        new(MasterDataReferenceDto.FromReference(entity.Level), entity.MinScore, entity.MaxScore);
}

public sealed record CriticalityScoreOverrideDto(
    string? Code,
    string? Description,
    string? CriterionCode,
    int MinCriterionScore,
    MasterDataReferenceDto? MinimumLevel,
    bool Mandatory,
    bool Active = true)
{
    public CriticalityScoreOverride ToEntity() => new()
    {
        Code = CriticalityConfigText.Code(Code),
        Description = AssetMasterText.TrimOrNull(Description),
        CriterionCode = CriticalityConfigText.Code(CriterionCode),
        MinCriterionScore = MinCriterionScore,
        MinimumLevel = MinimumLevel!.ToReference(),
        Mandatory = Mandatory,
        Active = Active
    };

    public static CriticalityScoreOverrideDto FromEntity(CriticalityScoreOverride entity) => new(
        entity.Code, entity.Description, entity.CriterionCode, entity.MinCriterionScore,
        MasterDataReferenceDto.FromReference(entity.MinimumLevel), entity.Mandatory, entity.Active);
}

public sealed record CriticalityApprovalRuleDto(
    MasterDataReferenceDto? Level,
    bool ApprovalRequired,
    List<string>? ApproverRoles,
    int? ApprovalSteps,
    bool SkipWhenUnchanged,
    int? EscalateAfterHours)
{
    public CriticalityApprovalRule ToEntity() => new()
    {
        Level = Level!.ToReference(),
        ApprovalRequired = ApprovalRequired,
        ApproverRoles = AssetMasterText.CleanOptions(ApproverRoles),
        ApprovalSteps = ApprovalRequired ? ApprovalSteps ?? 1 : 0,
        SkipWhenUnchanged = SkipWhenUnchanged,
        EscalateAfterHours = EscalateAfterHours
    };

    public static CriticalityApprovalRuleDto FromEntity(CriticalityApprovalRule entity) => new(
        MasterDataReferenceDto.FromReference(entity.Level), entity.ApprovalRequired, entity.ApproverRoles,
        entity.ApprovalSteps, entity.SkipWhenUnchanged, entity.EscalateAfterHours);
}

public sealed record CriticalityReassessmentRuleDto(
    MasterDataReferenceDto? Level,
    int FrequencyMonths,
    List<string>? Triggers,
    int? ReminderDaysBefore)
{
    public CriticalityReassessmentRule ToEntity() => new()
    {
        Level = Level!.ToReference(),
        FrequencyMonths = FrequencyMonths,
        Triggers = AssetMasterText.CleanOptions(Triggers),
        ReminderDaysBefore = ReminderDaysBefore
    };

    public static CriticalityReassessmentRuleDto FromEntity(CriticalityReassessmentRule entity) => new(
        MasterDataReferenceDto.FromReference(entity.Level), entity.FrequencyMonths, entity.Triggers, entity.ReminderDaysBefore);
}

public sealed record AssetCriticalityConfigurationResponse(
    string Id,
    int Version,
    AssetCriticalityConfigurationSummaryResponse Summary,
    IReadOnlyList<CriticalityCriterionDto> Criteria,
    IReadOnlyList<CriticalityTemplateResponse> Templates,
    CriticalityScoringRulesResponse ScoringRules,
    IReadOnlyList<CriticalityApprovalRuleDto> ApprovalMatrix,
    IReadOnlyList<CriticalityReassessmentRuleDto> ReassessmentRules,
    string? UpdatedBy,
    DateTime? UpdatedAt)
{
    public static AssetCriticalityConfigurationResponse FromEntity(AssetCriticalityConfiguration configuration) => new(
        configuration.Id ?? string.Empty,
        configuration.Version,
        AssetCriticalityConfigurationSummaryResponse.FromEntity(configuration),
        configuration.Criteria.OrderBy(criterion => criterion.SortOrder).Select(CriticalityCriterionDto.FromEntity).ToList(),
        configuration.Templates.Select(template => CriticalityTemplateResponse.FromEntity(template, configuration.Criteria)).ToList(),
        CriticalityScoringRulesResponse.FromEntity(configuration.ScoringRules),
        configuration.ApprovalMatrix.Select(CriticalityApprovalRuleDto.FromEntity).ToList(),
        configuration.ReassessmentRules.Select(CriticalityReassessmentRuleDto.FromEntity).ToList(),
        configuration.UpdatedBy,
        configuration.UpdatedAt);
}

/// <param name="CriteriaCount">Shown as "7 criteria"; <paramref name="TotalWeight"/> as "100%".</param>
public sealed record CriticalityTemplateResponse(
    string Code,
    string Name,
    string? Industry,
    string? Description,
    string Status,
    bool IsDefault,
    IReadOnlyList<MasterDataReferenceDto> Categories,
    IReadOnlyList<CriticalityTemplateCriterionResponse> Criteria,
    int CriteriaCount,
    decimal TotalWeight,
    int Version,
    IReadOnlyList<int> EarlierVersions)
{
    public static CriticalityTemplateResponse FromEntity(CriticalityAssessmentTemplate template, IEnumerable<CriticalityCriterionDefinition> criteria)
    {
        var names = criteria.ToDictionary(criterion => criterion.Code, criterion => criterion.Name, StringComparer.OrdinalIgnoreCase);
        return new CriticalityTemplateResponse(
            template.Code,
            template.Name,
            template.Industry,
            template.Description,
            template.Status,
            template.IsDefault,
            template.Categories.Select(MasterDataReferenceDto.FromReference).ToList(),
            template.Criteria
                .Select(criterion => new CriticalityTemplateCriterionResponse(
                    criterion.CriterionCode,
                    names.GetValueOrDefault(criterion.CriterionCode) ?? criterion.CriterionCode,
                    criterion.Weight,
                    criterion.Mandatory))
                .ToList(),
            template.Criteria.Count,
            template.Criteria.Sum(criterion => criterion.Weight),
            template.Version,
            template.Versions.Select(version => version.Version).OrderBy(version => version).ToList());
    }
}

public sealed record CriticalityTemplateCriterionResponse(string CriterionCode, string CriterionName, decimal Weight, bool Mandatory);

public sealed record CriticalityScoringRulesResponse(
    int Version,
    string Method,
    int MinCriterionScore,
    int MaxCriterionScore,
    int Decimals,
    IReadOnlyList<CriticalityScoreBandDto> Bands,
    IReadOnlyList<CriticalityScoreOverrideDto> Overrides,
    IReadOnlyList<int> EarlierVersions)
{
    public static CriticalityScoringRulesResponse FromEntity(CriticalityScoringRules rules) => new(
        rules.Version,
        rules.Method,
        rules.MinCriterionScore,
        rules.MaxCriterionScore,
        rules.Decimals,
        rules.Bands.OrderByDescending(band => band.MinScore).Select(CriticalityScoreBandDto.FromEntity).ToList(),
        rules.Overrides.Select(CriticalityScoreOverrideDto.FromEntity).ToList(),
        rules.Versions.Select(version => version.Version).OrderBy(version => version).ToList());
}

/// <summary>The cards: Active Criteria, Active Templates, Scoring Rules Version ("v2") and Mandatory Overrides.</summary>
public sealed record AssetCriticalityConfigurationSummaryResponse(
    int ActiveCriteria,
    int ActiveTemplates,
    int ScoringRulesVersion,
    string ScoringRulesVersionLabel,
    int MandatoryOverrides)
{
    public static AssetCriticalityConfigurationSummaryResponse FromEntity(AssetCriticalityConfiguration configuration) => new(
        configuration.Criteria.Count(criterion => CriticalityConfigText.IsActive(criterion.Status)),
        configuration.Templates.Count(template => CriticalityConfigText.IsActive(template.Status)),
        configuration.ScoringRules.Version,
        $"v{configuration.ScoringRules.Version}",
        configuration.ScoringRules.Overrides.Count(rule => rule.Active && rule.Mandatory));
}

/// <summary>A template as it was at a version (the current one or an earlier one), for showing old assessments.</summary>
public sealed record CriticalityTemplateVersionResponse(
    string Code,
    string Name,
    int Version,
    bool IsCurrent,
    IReadOnlyList<CriticalityTemplateCriterionResponse> Criteria);

/// <summary>The template an asset in a category should be assessed with.</summary>
public sealed record CriticalityTemplateForCategoryResponse(
    CriticalityTemplateResponse Template,
    bool CategorySpecific);

internal static class CriticalityConfigText
{
    public static string Code(string? code) => (code ?? string.Empty).Trim().ToUpperInvariant();

    public static string Status(string? status) =>
        string.Equals(status?.Trim(), MasterDataStatuses.Inactive, StringComparison.OrdinalIgnoreCase)
            ? MasterDataStatuses.Inactive
            : MasterDataStatuses.Active;

    public static bool IsActive(string? status) =>
        string.Equals(status?.Trim(), MasterDataStatuses.Active, StringComparison.OrdinalIgnoreCase);
}

/// <summary>The configuration a client starts with, and gets back from Reset to defaults.</summary>
public static class AssetCriticalityConfigurationDefaults
{
    private static List<CriticalityScoreGuidance> Guidance(string one, string three, string five) =>
    [
        new() { Score = 1, Label = "Negligible", Description = one },
        new() { Score = 2, Label = "Minor" },
        new() { Score = 3, Label = "Moderate", Description = three },
        new() { Score = 4, Label = "Major" },
        new() { Score = 5, Label = "Severe", Description = five }
    ];

    private static List<CriticalityTemplateCriterion> Weights(params (string Code, decimal Weight)[] weights) =>
        weights.Select(weight => new CriticalityTemplateCriterion { CriterionCode = weight.Code, Weight = weight.Weight, Mandatory = true }).ToList();

    public static AssetCriticalityConfiguration Create(string? clientId, string? tenantId, IEnumerable<Criticality> levels)
    {
        var configuration = new AssetCriticalityConfiguration { ClientId = clientId, TenantId = tenantId, CreatedAt = DateTime.UtcNow };
        Apply(configuration, levels);
        return configuration;
    }

    /// <summary>Puts the default content on <paramref name="configuration"/> (versions are left to the save).</summary>
    public static void Apply(AssetCriticalityConfiguration configuration, IEnumerable<Criticality> levels)
    {
        configuration.Criteria =
        [
            new() { Code = "SAFETY", Name = "Safety & Human Impact", SortOrder = 0,
                Description = "Harm to people if the asset fails.",
                ScoreGuidance = Guidance("No safety effect", "Injury needing first aid or medical treatment", "Fatality or serious injury possible") },
            new() { Code = "OPERATIONAL", Name = "Operational / Production Impact", SortOrder = 1,
                Description = "Loss of output or service while the asset is down.",
                ScoreGuidance = Guidance("No effect on operations", "Partial loss of a line or service", "Site-wide stoppage") },
            new() { Code = "FINANCIAL", Name = "Financial Impact", SortOrder = 2,
                Description = "Repair, replacement and lost-revenue cost of a failure.",
                ScoreGuidance = Guidance("Negligible cost", "Moderate cost within budget", "Very high cost beyond budget") },
            new() { Code = "ENVIRONMENTAL", Name = "Environmental Impact", SortOrder = 3,
                Description = "Releases, spills or emissions caused by a failure.",
                ScoreGuidance = Guidance("No environmental effect", "Contained release", "Major uncontained release") },
            new() { Code = "REGULATORY", Name = "Regulatory / Compliance Impact", SortOrder = 4,
                Description = "Breach of law, licence or standard caused by a failure.",
                ScoreGuidance = Guidance("No compliance effect", "Reportable non-conformance", "Prosecution, fines or loss of licence") },
            new() { Code = "REDUNDANCY", Name = "Redundancy / Alternative Availability", SortOrder = 5,
                Description = "Whether a standby or workaround exists (no standby scores high).",
                ScoreGuidance = Guidance("Full standby available", "Partial or slow workaround", "No alternative") },
            new() { Code = "CUSTOMER", Name = "Customer / Service Impact", SortOrder = 6,
                Description = "Effect on customers, patients or service levels.",
                ScoreGuidance = Guidance("Not noticed by customers", "Noticeable service degradation", "Loss of service to customers") },
            new() { Code = "MAINTAINABILITY", Name = "Maintainability / Spares Lead Time", SortOrder = 7,
                Description = "How long and how hard a repair is, including spares lead time.",
                ScoreGuidance = Guidance("Repaired within hours, spares on site", "Repair takes days", "Long lead-time spares or specialist repair") }
        ];

        configuration.Templates =
        [
            new() { Code = "STD-WEIGHTED", Name = "Standard Weighted Assessment", Industry = "General", IsDefault = true,
                Description = "Consequence-based weighted model for most asset categories.",
                Criteria = Weights(("SAFETY", 25), ("OPERATIONAL", 25), ("FINANCIAL", 15), ("ENVIRONMENTAL", 10),
                    ("REGULATORY", 10), ("REDUNDANCY", 10), ("CUSTOMER", 5)) },
            new() { Code = "HEALTHCARE", Name = "Healthcare Facilities", Industry = "Healthcare",
                Description = "Patient safety and continuity of care weigh most.",
                Criteria = Weights(("SAFETY", 30), ("CUSTOMER", 20), ("OPERATIONAL", 15), ("REGULATORY", 15),
                    ("REDUNDANCY", 10), ("FINANCIAL", 5), ("ENVIRONMENTAL", 5)) },
            new() { Code = "MANUFACTURING", Name = "Manufacturing & Production", Industry = "Manufacturing",
                Description = "Production loss and redundancy weigh most.",
                Criteria = Weights(("OPERATIONAL", 30), ("SAFETY", 20), ("FINANCIAL", 15), ("REDUNDANCY", 15),
                    ("ENVIRONMENTAL", 10), ("REGULATORY", 5), ("CUSTOMER", 5)) }
        ];

        var rules = configuration.ScoringRules;
        rules.Method = "WeightedSum";
        rules.MinCriterionScore = 1;
        rules.MaxCriterionScore = 5;
        rules.Decimals = 1;

        // Highest level first. Without master levels the rows carry names only, to be fixed on the page.
        var ranked = RankLevels(levels);
        if (ranked.Count == 0)
        {
            ranked = [.. new[] { "Critical", "High", "Medium", "Low" }.Select(name => new Criticality { CriticalityName = name })];
        }

        rules.Bands = Bands(ranked);

        var top = ranked[0];
        var second = ranked.Count > 1 ? ranked[1] : top;
        rules.Overrides =
        [
            new() { Code = "SAFETY-SEVERE", CriterionCode = "SAFETY", MinCriterionScore = 5, MinimumLevel = Reference(top),
                Mandatory = true, Description = $"A severe safety consequence always makes the asset {top.CriticalityName}." },
            new() { Code = "REGULATORY-SEVERE", CriterionCode = "REGULATORY", MinCriterionScore = 5, MinimumLevel = Reference(second),
                Mandatory = true, Description = $"A severe compliance consequence makes the asset at least {second.CriticalityName}." }
        ];

        string[] triggers = ["Major failure", "Relocation", "Change of use", "Modification", "Incident"];
        int[] months = [6, 12, 24, 36, 48];
        var lowerHalf = (ranked.Count + 1) / 2;

        configuration.ApprovalMatrix = ranked.Select((level, index) =>
        {
            var required = level.Settings?.RequiresApproval ?? index < lowerHalf;
            return new CriticalityApprovalRule
            {
                Level = Reference(level),
                ApprovalRequired = required,
                ApproverRoles = !required ? [] : index == 0 ? ["Asset Manager", "Plant Head"] : ["Asset Manager"],
                ApprovalSteps = !required ? 0 : index == 0 ? 2 : 1,
                SkipWhenUnchanged = index > 0,
                EscalateAfterHours = required ? 48 + 24 * index : null
            };
        }).ToList();

        configuration.ReassessmentRules = ranked.Select((level, index) => new CriticalityReassessmentRule
        {
            Level = Reference(level),
            FrequencyMonths = level.Maintenance?.ReassessmentMonths ?? months[Math.Min(index, months.Length - 1)],
            Triggers = index < 2 ? [.. triggers] : ["Major failure", "Change of use", "Modification"],
            ReminderDaysBefore = 30
        }).ToList();
    }

    private static MasterDataReference Reference(Criticality level) => new() { Id = level.Id, Name = level.CriticalityName };

    /// <summary>
    /// Active master levels, highest first: by the level's own score band, then sort order, then what its name says
    /// (critical / very high / high / medium / low / very low).
    /// </summary>
    private static List<Criticality> RankLevels(IEnumerable<Criticality> levels) =>
        levels
            .Where(level => CriticalityConfigText.IsActive(level.Status))
            .OrderByDescending(level => level.RiskImpact?.MaxScore ?? -1)
            .ThenBy(level => level.Settings?.SortOrder ?? int.MaxValue)
            .ThenBy(level => NameRank(level.CriticalityName))
            .ToList();

    private static int NameRank(string? name)
    {
        var text = (name ?? string.Empty).ToLowerInvariant();
        return text switch
        {
            _ when text.Contains("non") || text.Contains("very low") || text.Contains("negligible") => 5,
            _ when text.Contains("critical") || text.Contains("very high") || text.Contains("extreme") => 0,
            _ when text.Contains("high") => 1,
            _ when text.Contains("medium") || text.Contains("moderate") => 2,
            _ when text.Contains("low") || text.Contains("minor") => 3,
            _ => 4
        };
    }

    /// <summary>Each level's own band when every level has one; otherwise 0-100 split evenly, highest level at the top.</summary>
    private static List<CriticalityScoreBand> Bands(List<Criticality> ranked)
    {
        if (ranked.All(level => level.RiskImpact?.MinScore is not null && level.RiskImpact.MaxScore is not null))
        {
            return ranked.Select(level => new CriticalityScoreBand
            {
                Level = Reference(level),
                MinScore = level.RiskImpact!.MinScore!.Value,
                MaxScore = level.RiskImpact.MaxScore!.Value
            }).ToList();
        }

        var width = Math.Floor(1000m / ranked.Count) / 10m;
        return ranked.Select((level, index) =>
        {
            var fromBottom = ranked.Count - 1 - index;
            return new CriticalityScoreBand
            {
                Level = Reference(level),
                MinScore = fromBottom * width,
                MaxScore = index == 0 ? 100 : (fromBottom + 1) * width - 0.1m
            };
        }).ToList();
    }
}
