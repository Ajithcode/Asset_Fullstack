using MongoDB.Bson.Serialization.Attributes;

namespace A360.MasterDataManagement.Domain.ValueObjects;

// Tabs shared by the people masters (Employee, Technician): each keeps its own copy.

/// <summary>Contact tab. Work email and phone stay on the person itself (Basic Information).</summary>
public class PersonContact
{
    [BsonElement("alternate_phone")]
    public string? AlternatePhone { get; set; }

    [BsonElement("personal_email")]
    public string? PersonalEmail { get; set; }

    [BsonElement("address_line1")]
    public string? AddressLine1 { get; set; }

    [BsonElement("address_line2")]
    public string? AddressLine2 { get; set; }

    [BsonElement("city")]
    public string? City { get; set; }

    [BsonElement("state")]
    public string? State { get; set; }

    [BsonElement("country")]
    public string? Country { get; set; }

    [BsonElement("postal_code")]
    public string? PostalCode { get; set; }

    [BsonElement("emergency_contact_name")]
    public string? EmergencyContactName { get; set; }

    [BsonElement("emergency_contact_relationship")]
    public string? EmergencyContactRelationship { get; set; }

    [BsonElement("emergency_contact_phone")]
    public string? EmergencyContactPhone { get; set; }
}

/// <summary>Skills &amp; Certification tab: a skill the person holds.</summary>
public class PersonSkill
{
    // Points at a skill in this service.
    [BsonElement("skill")]
    public MasterDataReference Skill { get; set; } = null!;

    // Beginner, Intermediate, Advanced, Expert.
    [BsonElement("proficiency_level")]
    public string? ProficiencyLevel { get; set; }

    [BsonElement("years_of_experience")]
    public double? YearsOfExperience { get; set; }
}

/// <summary>Skills &amp; Certification tab: a certificate the person holds.</summary>
public class PersonCertification
{
    [BsonElement("id")]
    public string Id { get; set; } = string.Empty;

    // Points at a certification type in this service.
    [BsonElement("certification_type")]
    public MasterDataReference CertificationType { get; set; } = null!;

    [BsonElement("certificate_number")]
    public string? CertificateNumber { get; set; }

    [BsonElement("issued_by")]
    public string? IssuedBy { get; set; }

    [BsonElement("issue_date")]
    public DateTime? IssueDate { get; set; }

    // Worked out from the certification type's validity when only the issue date is given.
    [BsonElement("expiry_date")]
    public DateTime? ExpiryDate { get; set; }

    // A link from /api/media/upload.
    [BsonElement("document_url")]
    public string? DocumentUrl { get; set; }
}
