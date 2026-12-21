using MongoDB.Bson.Serialization.Attributes;

namespace A360.MasterDataManagement.Domain.ValueObjects;

/// <summary>Certification Type form, Requirements tab: what it takes to get and hold the certificate.</summary>
public class CertificationTypeRequirements
{
    // Who issues it, e.g. "ISO", "Civil Defence", "DEWA".
    [BsonElement("issuing_authority")]
    public string? IssuingAuthority { get; set; }

    // Needs an accredited body or lab (calibration, ISO audits).
    [BsonElement("accreditation_required")]
    public bool AccreditationRequired { get; set; }

    // A certificate document must be attached when it is recorded.
    [BsonElement("document_required")]
    public bool DocumentRequired { get; set; } = true;

    // e.g. "Certificate copy", "Audit report", "Test report".
    [BsonElement("required_documents")]
    public List<string> RequiredDocuments { get; set; } = [];

    // How it is checked: Audit, Inspection, Test, Exam, Document Review, Training.
    [BsonElement("verification_method")]
    public string? VerificationMethod { get; set; }

    // Certification types that must be held first.
    [BsonElement("prerequisites")]
    public List<MasterDataReference> Prerequisites { get; set; } = [];

    // For people: training hours and years of experience needed.
    [BsonElement("training_hours")]
    public double? TrainingHours { get; set; }

    [BsonElement("minimum_experience_years")]
    public double? MinimumExperienceYears { get; set; }

    // Required by law rather than chosen.
    [BsonElement("is_mandatory")]
    public bool IsMandatory { get; set; }

    [BsonElement("requirement_notes")]
    public string? RequirementNotes { get; set; }
}

/// <summary>Certification Type form, Settings tab.</summary>
public class CertificationTypeSettings
{
    [BsonElement("renewal_required")]
    public bool RenewalRequired { get; set; } = true;

    [BsonElement("send_renewal_reminders")]
    public bool SendRenewalReminders { get; set; } = true;

    // Who is reminded: Holder, Manager, Compliance Officer, Vendor Contact.
    [BsonElement("notify")]
    public List<string> Notify { get; set; } = [];

    // Days after expiry it is still accepted.
    [BsonElement("grace_period_days")]
    public int? GracePeriodDays { get; set; }

    // Work, assignment or use is blocked while it is expired.
    [BsonElement("block_when_expired")]
    public bool BlockWhenExpired { get; set; }

    // Issuing a certificate of this type needs approval.
    [BsonElement("requires_approval")]
    public bool RequiresApproval { get; set; }

    [BsonElement("display_order")]
    public int? DisplayOrder { get; set; }

    [BsonElement("notes")]
    public string? Notes { get; set; }
}
