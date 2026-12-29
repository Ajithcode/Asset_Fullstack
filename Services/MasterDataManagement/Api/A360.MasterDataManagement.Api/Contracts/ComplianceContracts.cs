using A360.MasterDataManagement.Domain.ValueObjects;

namespace A360.MasterDataManagement.Api.Contracts;

/// <summary>Dropdown choices for the Compliance masters. Country, Organization and Category also take typed values.</summary>
public static class ComplianceChoices
{
    public static readonly string[] Countries =
    [
        "India", "UAE", "Saudi Arabia", "Qatar", "Oman", "Kuwait", "Bahrain", "USA", "UK", "United Kingdom", "EU", "International"
    ];

    public static readonly string[] RegulationCategories =
    [
        "Safety", "Fire Safety", "Environment", "Electrical", "Machinery", "Municipal", "Health", "Building", "Labour", "Data Protection", "Other"
    ];

    public static readonly string[] AppliesTo = ["Asset", "Operations", "Facility", "People", "Vendor", "Environment"];

    public static readonly string[] Frequencies =
    [
        "One Time", "Monthly", "Quarterly", "Half Yearly", "Annually", "Every 2 Years", "Every 3 Years", "Every 5 Years"
    ];

    public static readonly string[] StandardOrganizations = ["ISO", "IEC", "NFPA", "ASHRAE", "API", "ASME", "IEEE", "ANSI", "BS", "BSI", "EN"];

    public static readonly string[] StandardCategories =
    [
        "Quality Management", "Environmental", "Occupational Health", "Electrical", "Functional Safety", "HVAC",
        "Mechanical", "Fire Safety", "Energy", "Information Security", "Other"
    ];

    public static readonly string[] PermitCategories = ["Safety", "Electrical", "Civil", "Mechanical", "Regulatory", "Other"];

    public static readonly string[] Ppe =
    [
        "Safety Helmet", "Safety Shoes", "Safety Glasses", "Gloves", "Ear Protection", "Face Shield",
        "Respirator", "Fire Resistant Clothing", "Safety Harness", "High Visibility Vest", "Insulated Gloves"
    ];

    public static readonly string[] ApproverRoles = ["Supervisor", "Area Owner", "HSE Officer", "Maintenance Manager", "Site Manager", "Radiation Safety Officer"];

    public const int DefaultPermitValidDays = 1;

    /// <summary>Picks from <paramref name="choices"/> (any case) in their order, without repeats; unknown values are dropped.</summary>
    public static List<string> PickAll(string[] choices, IEnumerable<string?>? values) =>
        choices.Where(choice => values?.Any(value => string.Equals(value?.Trim(), choice, StringComparison.OrdinalIgnoreCase)) == true).ToList();

    /// <summary>The standard choices followed by any typed values already in use.</summary>
    public static List<string> WithInUse(string[] choices, IEnumerable<string> inUse) =>
        choices.Concat(inUse.Where(value => PeopleOptions.Match(choices, value) is null)).ToList();
}

public sealed record RegulationScopeDto(
    List<string>? AppliesTo,
    List<MasterDataReferenceDto>? ApplicableAssetTypes,
    List<MasterDataReferenceDto>? ApplicableSites,
    string? Jurisdiction,
    List<MasterDataReferenceDto>? RelatedStandards,
    List<MasterDataReferenceDto>? RequiredCertificationTypes,
    List<MasterDataReferenceDto>? RequiredPermitTypes,
    bool? IsMandatory,
    string? ComplianceFrequency,
    DateTime? EffectiveDate,
    DateTime? ReviewDate,
    string? ReferenceUrl,
    string? PenaltyNotes,
    string? Notes)
{
    public RegulationScope ToEntity() => new()
    {
        AppliesTo = ComplianceChoices.PickAll(ComplianceChoices.AppliesTo, AppliesTo),
        ApplicableAssetTypes = PeopleContractText.References(ApplicableAssetTypes),
        ApplicableSites = PeopleContractText.References(ApplicableSites),
        Jurisdiction = AssetMasterText.TrimOrNull(Jurisdiction),
        RelatedStandards = PeopleContractText.References(RelatedStandards),
        RequiredCertificationTypes = PeopleContractText.References(RequiredCertificationTypes),
        RequiredPermitTypes = PeopleContractText.References(RequiredPermitTypes),
        IsMandatory = IsMandatory ?? true,
        ComplianceFrequency = PeopleOptions.Match(ComplianceChoices.Frequencies, ComplianceFrequency),
        EffectiveDate = EffectiveDate,
        ReviewDate = ReviewDate,
        ReferenceUrl = AssetMasterText.TrimOrNull(ReferenceUrl),
        PenaltyNotes = AssetMasterText.TrimOrNull(PenaltyNotes),
        Notes = AssetMasterText.TrimOrNull(Notes)
    };

    public static RegulationScopeDto? FromEntity(RegulationScope? entity) => entity is null ? null : new(
        entity.AppliesTo, PeopleContractText.ReferenceDtos(entity.ApplicableAssetTypes), PeopleContractText.ReferenceDtos(entity.ApplicableSites),
        entity.Jurisdiction, PeopleContractText.ReferenceDtos(entity.RelatedStandards), PeopleContractText.ReferenceDtos(entity.RequiredCertificationTypes),
        PeopleContractText.ReferenceDtos(entity.RequiredPermitTypes), entity.IsMandatory, entity.ComplianceFrequency,
        entity.EffectiveDate, entity.ReviewDate, entity.ReferenceUrl, entity.PenaltyNotes, entity.Notes);
}

public sealed record StandardDetailsDto(
    DateTime? PublishedDate,
    DateTime? EffectiveDate,
    DateTime? ReviewDate,
    MasterDataReferenceDto? Supersedes,
    string? Scope,
    bool IsCertifiable,
    List<MasterDataReferenceDto>? ApplicableAssetTypes,
    List<MasterDataReferenceDto>? RelatedRegulations,
    List<MasterDataReferenceDto>? RelatedCertificationTypes,
    string? ReferenceUrl,
    string? DocumentUrl,
    string? Notes)
{
    public StandardDetails ToEntity() => new()
    {
        PublishedDate = PublishedDate,
        EffectiveDate = EffectiveDate,
        ReviewDate = ReviewDate,
        Supersedes = AssetMasterText.ReferenceOrNull(Supersedes),
        Scope = AssetMasterText.TrimOrNull(Scope),
        IsCertifiable = IsCertifiable,
        ApplicableAssetTypes = PeopleContractText.References(ApplicableAssetTypes),
        RelatedRegulations = PeopleContractText.References(RelatedRegulations),
        RelatedCertificationTypes = PeopleContractText.References(RelatedCertificationTypes),
        ReferenceUrl = AssetMasterText.TrimOrNull(ReferenceUrl),
        DocumentUrl = AssetMasterText.TrimOrNull(DocumentUrl),
        Notes = AssetMasterText.TrimOrNull(Notes)
    };

    public static StandardDetailsDto? FromEntity(StandardDetails? entity) => entity is null ? null : new(
        entity.PublishedDate, entity.EffectiveDate, entity.ReviewDate, AssetMasterText.ReferenceDtoOrNull(entity.Supersedes),
        entity.Scope, entity.IsCertifiable, PeopleContractText.ReferenceDtos(entity.ApplicableAssetTypes),
        PeopleContractText.ReferenceDtos(entity.RelatedRegulations), PeopleContractText.ReferenceDtos(entity.RelatedCertificationTypes),
        entity.ReferenceUrl, entity.DocumentUrl, entity.Notes);
}

public sealed record PermitApprovalStepDto(int? Order, string? Role);

public sealed record PermitTypeWorkflowDto(
    bool RequiresApproval,
    List<PermitApprovalStepDto>? ApprovalSteps,
    double? MaxValidityHours,
    bool AllowExtension,
    int? MaxExtensions,
    double? ExtensionHours,
    bool? AutoCloseOnExpiry,
    bool RequiresIsolation,
    bool RequiresGasTest,
    bool RequiresRiskAssessment,
    bool RequiresFireWatch,
    bool RequiresToolboxTalk,
    List<string>? RequiredPpe,
    MasterDataReferenceDto? Checklist,
    List<MasterDataReferenceDto>? RequiredCertificationTypes,
    List<MasterDataReferenceDto>? ConflictingPermitTypes,
    string? Notes)
{
    /// <summary>Steps are numbered 1, 2, 3 in the order given (or by Order when sent); roles are typed or picked.</summary>
    public PermitTypeWorkflow ToEntity() => new()
    {
        RequiresApproval = RequiresApproval,
        ApprovalSteps = !RequiresApproval ? [] : (ApprovalSteps ?? [])
            .Where(step => !string.IsNullOrWhiteSpace(step?.Role))
            .Select((step, index) => (step, index))
            .OrderBy(pair => pair.step.Order ?? int.MaxValue).ThenBy(pair => pair.index)
            .Select((pair, position) => new PermitApprovalStep
            {
                Order = position + 1,
                Role = MaintenanceChoices.MatchOrText(ComplianceChoices.ApproverRoles, pair.step.Role)!
            })
            .ToList(),
        MaxValidityHours = MaxValidityHours,
        AllowExtension = AllowExtension,
        MaxExtensions = AllowExtension ? MaxExtensions : null,
        ExtensionHours = AllowExtension ? ExtensionHours : null,
        AutoCloseOnExpiry = AutoCloseOnExpiry ?? true,
        RequiresIsolation = RequiresIsolation,
        RequiresGasTest = RequiresGasTest,
        RequiresRiskAssessment = RequiresRiskAssessment,
        RequiresFireWatch = RequiresFireWatch,
        RequiresToolboxTalk = RequiresToolboxTalk,
        RequiredPpe = (RequiredPpe ?? [])
            .Select(ppe => MaintenanceChoices.MatchOrText(ComplianceChoices.Ppe, ppe))
            .OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList(),
        Checklist = AssetMasterText.ReferenceOrNull(Checklist),
        RequiredCertificationTypes = PeopleContractText.References(RequiredCertificationTypes),
        ConflictingPermitTypes = PeopleContractText.References(ConflictingPermitTypes),
        Notes = AssetMasterText.TrimOrNull(Notes)
    };

    public static PermitTypeWorkflowDto? FromEntity(PermitTypeWorkflow? entity) => entity is null ? null : new(
        entity.RequiresApproval, entity.ApprovalSteps.Select(step => new PermitApprovalStepDto(step.Order, step.Role)).ToList(),
        entity.MaxValidityHours, entity.AllowExtension, entity.MaxExtensions, entity.ExtensionHours, entity.AutoCloseOnExpiry,
        entity.RequiresIsolation, entity.RequiresGasTest, entity.RequiresRiskAssessment, entity.RequiresFireWatch, entity.RequiresToolboxTalk,
        entity.RequiredPpe, AssetMasterText.ReferenceDtoOrNull(entity.Checklist),
        PeopleContractText.ReferenceDtos(entity.RequiredCertificationTypes), PeopleContractText.ReferenceDtos(entity.ConflictingPermitTypes), entity.Notes);
}

public sealed record NextComplianceCodeResponse(string Code);

public sealed record RegulationOptionsResponse(
    IReadOnlyCollection<string> Countries, IReadOnlyCollection<string> Categories, string[] AppliesTo, string[] Frequencies, string[] Statuses);

public sealed record StandardOptionsResponse(
    IReadOnlyCollection<string> Organizations, IReadOnlyCollection<string> Categories, string[] Statuses);

public sealed record PermitTypeOptionsResponse(
    IReadOnlyCollection<string> Categories, string[] ApproverRoles, string[] Ppe, string[] Statuses, int DefaultValidTillDays);
