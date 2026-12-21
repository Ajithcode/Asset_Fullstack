using MongoDB.Bson.Serialization.Attributes;

namespace A360.MasterDataManagement.Domain.ValueObjects;

/// <summary>Regulation form, Scope &amp; Applicability tab.</summary>
public class RegulationScope
{
    // What it governs: any of Asset, Operations, Facility, People, Vendor, Environment.
    [BsonElement("applies_to")]
    public List<string> AppliesTo { get; set; } = [];

    [BsonElement("applicable_asset_types")]
    public List<MasterDataReference> ApplicableAssetTypes { get; set; } = [];

    // Empty = every site.
    [BsonElement("applicable_sites")]
    public List<MasterDataReference> ApplicableSites { get; set; } = [];

    // State, emirate or city when narrower than the country.
    [BsonElement("jurisdiction")]
    public string? Jurisdiction { get; set; }

    [BsonElement("related_standards")]
    public List<MasterDataReference> RelatedStandards { get; set; } = [];

    [BsonElement("required_certification_types")]
    public List<MasterDataReference> RequiredCertificationTypes { get; set; } = [];

    [BsonElement("required_permit_types")]
    public List<MasterDataReference> RequiredPermitTypes { get; set; } = [];

    [BsonElement("is_mandatory")]
    public bool IsMandatory { get; set; } = true;

    // How often compliance must be shown: One Time, Monthly, Quarterly, Half Yearly, Annually, Every 2 Years, Every 3 Years, Every 5 Years.
    [BsonElement("compliance_frequency")]
    public string? ComplianceFrequency { get; set; }

    [BsonElement("effective_date")]
    public DateTime? EffectiveDate { get; set; }

    // When it should next be checked for amendments.
    [BsonElement("review_date")]
    public DateTime? ReviewDate { get; set; }

    [BsonElement("reference_url")]
    public string? ReferenceUrl { get; set; }

    [BsonElement("penalty_notes")]
    public string? PenaltyNotes { get; set; }

    [BsonElement("notes")]
    public string? Notes { get; set; }
}

/// <summary>Standard form, Details tab.</summary>
public class StandardDetails
{
    [BsonElement("published_date")]
    public DateTime? PublishedDate { get; set; }

    [BsonElement("effective_date")]
    public DateTime? EffectiveDate { get; set; }

    [BsonElement("review_date")]
    public DateTime? ReviewDate { get; set; }

    // Older edition this one replaces.
    [BsonElement("supersedes")]
    public MasterDataReference? Supersedes { get; set; }

    [BsonElement("scope")]
    public string? Scope { get; set; }

    // An organisation can be certified against it (ISO 9001), rather than only following it.
    [BsonElement("is_certifiable")]
    public bool IsCertifiable { get; set; }

    [BsonElement("applicable_asset_types")]
    public List<MasterDataReference> ApplicableAssetTypes { get; set; } = [];

    [BsonElement("related_regulations")]
    public List<MasterDataReference> RelatedRegulations { get; set; } = [];

    [BsonElement("related_certification_types")]
    public List<MasterDataReference> RelatedCertificationTypes { get; set; } = [];

    [BsonElement("reference_url")]
    public string? ReferenceUrl { get; set; }

    [BsonElement("document_url")]
    public string? DocumentUrl { get; set; }

    [BsonElement("notes")]
    public string? Notes { get; set; }
}

/// <summary>One approval step of a permit, in order.</summary>
public class PermitApprovalStep
{
    [BsonElement("order")]
    public int Order { get; set; }

    // e.g. "Area Owner", "HSE Officer".
    [BsonElement("role")]
    public string Role { get; set; } = null!;
}

/// <summary>Permit Type form, Workflow &amp; Validity tab.</summary>
public class PermitTypeWorkflow
{
    [BsonElement("requires_approval")]
    public bool RequiresApproval { get; set; } = true;

    [BsonElement("approval_steps")]
    public List<PermitApprovalStep> ApprovalSteps { get; set; } = [];

    // Hours a permit lasts within its valid days (e.g. one 12-hour shift); null = the whole period.
    [BsonElement("max_validity_hours")]
    public double? MaxValidityHours { get; set; }

    [BsonElement("allow_extension")]
    public bool AllowExtension { get; set; }

    [BsonElement("max_extensions")]
    public int? MaxExtensions { get; set; }

    [BsonElement("extension_hours")]
    public double? ExtensionHours { get; set; }

    [BsonElement("auto_close_on_expiry")]
    public bool AutoCloseOnExpiry { get; set; } = true;

    // Safety steps before work starts.
    [BsonElement("requires_isolation")]
    public bool RequiresIsolation { get; set; }

    [BsonElement("requires_gas_test")]
    public bool RequiresGasTest { get; set; }

    [BsonElement("requires_risk_assessment")]
    public bool RequiresRiskAssessment { get; set; }

    [BsonElement("requires_fire_watch")]
    public bool RequiresFireWatch { get; set; }

    [BsonElement("requires_toolbox_talk")]
    public bool RequiresToolboxTalk { get; set; }

    [BsonElement("required_ppe")]
    public List<string> RequiredPpe { get; set; } = [];

    // Checklist filled in when the permit is issued.
    [BsonElement("checklist")]
    public MasterDataReference? Checklist { get; set; }

    // Certifications the permit holder must have.
    [BsonElement("required_certification_types")]
    public List<MasterDataReference> RequiredCertificationTypes { get; set; } = [];

    // Permits that must not be open at the same place at the same time (e.g. hot work and confined space).
    [BsonElement("conflicting_permit_types")]
    public List<MasterDataReference> ConflictingPermitTypes { get; set; } = [];

    [BsonElement("notes")]
    public string? Notes { get; set; }
}
