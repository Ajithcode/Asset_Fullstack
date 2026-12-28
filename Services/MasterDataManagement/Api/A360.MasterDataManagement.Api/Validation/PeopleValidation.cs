using A360.MasterDataManagement.Api.Contracts;

namespace A360.MasterDataManagement.Api.Validation;

/// <summary>Checks for the tabs shared by the people masters (Employee, Technician).</summary>
internal static class PeopleValidation
{
    public const int TextMaxLength = 200;
    private const int MaxListItems = 50;

    public static void Contact(Dictionary<string, string[]> errors, PersonContactDto? contact)
    {
        if (contact is null)
        {
            return;
        }

        AssetMasterSectionValidation.Phone(errors, "Contact.AlternatePhone", contact.AlternatePhone);
        AssetMasterSectionValidation.Email(errors, "Contact.PersonalEmail", contact.PersonalEmail, "Personal email");
        AssetMasterSectionValidation.Phone(errors, "Contact.EmergencyContactPhone", contact.EmergencyContactPhone);

        MaxLength(errors, "Contact.AddressLine1", contact.AddressLine1, "Address line 1");
        MaxLength(errors, "Contact.AddressLine2", contact.AddressLine2, "Address line 2");
        MaxLength(errors, "Contact.City", contact.City, "City");
        MaxLength(errors, "Contact.State", contact.State, "State");
        MaxLength(errors, "Contact.Country", contact.Country, "Country");
        MaxLength(errors, "Contact.PostalCode", contact.PostalCode, "Postal code", 20);
        MaxLength(errors, "Contact.EmergencyContactName", contact.EmergencyContactName, "Emergency contact name");
        MaxLength(errors, "Contact.EmergencyContactRelationship", contact.EmergencyContactRelationship, "Relationship");

        if (!string.IsNullOrWhiteSpace(contact.EmergencyContactName)
            && string.IsNullOrWhiteSpace(contact.EmergencyContactPhone))
        {
            errors["Contact.EmergencyContactPhone"] = ["Emergency contact phone is required when an emergency contact is given"];
        }
    }

    public static void Skills(Dictionary<string, string[]> errors, List<PersonSkillDto>? skills)
    {
        if (skills is null)
        {
            return;
        }

        if (skills.Count > MaxListItems)
        {
            errors["Skills"] = [$"A person can have at most {MaxListItems} skills"];
            return;
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < skills.Count; i++)
        {
            var skill = skills[i];
            var prefix = $"Skills[{i}]";

            if (skill is null)
            {
                errors[prefix] = ["Skill is required"];
                continue;
            }

            // The screens pick skills by name; the id is looked up when the record is saved.
            if (string.IsNullOrWhiteSpace(skill.Skill?.Id) && string.IsNullOrWhiteSpace(skill.Skill?.Name))
            {
                errors[$"{prefix}.Skill"] = ["Skill is required"];
            }
            else if (!seen.Add((skill.Skill.Id ?? skill.Skill.Name!).Trim()))
            {
                errors[$"{prefix}.Skill"] = [$"Skill '{skill.Skill.Name ?? skill.Skill.Id}' is listed more than once"];
            }

            if (!string.IsNullOrWhiteSpace(skill.ProficiencyLevel)
                && EmployeeOptions.Match(PeopleOptions.ProficiencyLevels, skill.ProficiencyLevel) is null)
            {
                errors[$"{prefix}.ProficiencyLevel"] =
                    [$"Proficiency level must be one of: {string.Join(", ", PeopleOptions.ProficiencyLevels)}"];
            }

            AssetMasterSectionValidation.Range(errors, $"{prefix}.YearsOfExperience", skill.YearsOfExperience, 0, 60, "Years of experience");
        }
    }

    public static void Certifications(Dictionary<string, string[]> errors, List<PersonCertificationDto>? certifications)
    {
        if (certifications is null)
        {
            return;
        }

        if (certifications.Count > MaxListItems)
        {
            errors["Certifications"] = [$"A person can have at most {MaxListItems} certifications"];
            return;
        }

        for (var i = 0; i < certifications.Count; i++)
        {
            var certification = certifications[i];
            var prefix = $"Certifications[{i}]";

            if (certification is null)
            {
                errors[prefix] = ["Certification is required"];
                continue;
            }

            if (string.IsNullOrWhiteSpace(certification.CertificationType?.Id) && string.IsNullOrWhiteSpace(certification.CertificationType?.Name))
            {
                errors[$"{prefix}.CertificationType"] = ["Certification type is required"];
            }

            MaxLength(errors, $"{prefix}.CertificationType", certification.CertificationType?.Name, "Certification");
            MaxLength(errors, $"{prefix}.CertificateNumber", certification.CertificateNumber, "Certificate number", 100);
            MaxLength(errors, $"{prefix}.IssuedBy", certification.IssuedBy, "Issued by");

            if (certification.IssueDate is { } issued && certification.ExpiryDate is { } expires && expires.Date < issued.Date)
            {
                errors[$"{prefix}.ExpiryDate"] = ["Expiry date cannot be before the issue date"];
            }

            if (certification.IssueDate is { } issueDate && issueDate.Date > DateTime.UtcNow.Date)
            {
                errors[$"{prefix}.IssueDate"] = ["Issue date cannot be in the future"];
            }

            AssetMasterSectionValidation.Url(errors, $"{prefix}.DocumentUrl", AbsoluteOrNull(certification.DocumentUrl), "Document link");
        }
    }

    public static void MaxLength(Dictionary<string, string[]> errors, string field, string? value, string label, int maxLength = TextMaxLength)
    {
        if (value?.Trim().Length > maxLength)
        {
            errors[field] = [$"{label} cannot be longer than {maxLength} characters"];
        }
    }

    // Site-relative upload links ("/uploads/...") are fine as they are; anything else must be a full http(s) link.
    private static string? AbsoluteOrNull(string? value) =>
        string.IsNullOrWhiteSpace(value) || value.Trim().StartsWith('/') ? null : value;
}
