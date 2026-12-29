using System.Text.Json.Serialization;
using A360.MasterDataManagement.Domain.ValueObjects;

namespace A360.MasterDataManagement.Api.Contracts;

// Tabs shared by the people masters (Employee, Technician).

public static class PeopleOptions
{
    public static readonly string[] ProficiencyLevels = ["Beginner", "Intermediate", "Advanced", "Expert"];

    /// <summary>The listed spelling of a value, or null when it is not in the list. Ignores case, spaces, '-' and '_'.</summary>
    public static string? Match(string[] options, string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? null
            : options.FirstOrDefault(option => Squash(option) == Squash(value));

    private static string Squash(string value) =>
        value.Trim().Replace("-", string.Empty).Replace(" ", string.Empty).Replace("_", string.Empty).ToUpperInvariant();
}

public sealed record PersonContactDto(
    string? AlternatePhone,
    string? PersonalEmail,
    string? AddressLine1,
    string? AddressLine2,
    string? City,
    string? State,
    string? Country,
    string? PostalCode,
    string? EmergencyContactName,
    string? EmergencyContactRelationship,
    string? EmergencyContactPhone)
{
    public PersonContact ToEntity()
    {
        return new PersonContact
        {
            AlternatePhone = AssetMasterText.TrimOrNull(AlternatePhone),
            PersonalEmail = AssetMasterText.TrimOrNull(PersonalEmail),
            AddressLine1 = AssetMasterText.TrimOrNull(AddressLine1),
            AddressLine2 = AssetMasterText.TrimOrNull(AddressLine2),
            City = AssetMasterText.TrimOrNull(City),
            State = AssetMasterText.TrimOrNull(State),
            Country = AssetMasterText.TrimOrNull(Country),
            PostalCode = AssetMasterText.TrimOrNull(PostalCode),
            EmergencyContactName = AssetMasterText.TrimOrNull(EmergencyContactName),
            EmergencyContactRelationship = AssetMasterText.TrimOrNull(EmergencyContactRelationship),
            EmergencyContactPhone = AssetMasterText.TrimOrNull(EmergencyContactPhone)
        };
    }

    public static PersonContactDto? FromEntity(PersonContact? entity)
    {
        return entity is null
            ? null
            : new PersonContactDto(
                entity.AlternatePhone,
                entity.PersonalEmail,
                entity.AddressLine1,
                entity.AddressLine2,
                entity.City,
                entity.State,
                entity.Country,
                entity.PostalCode,
                entity.EmergencyContactName,
                entity.EmergencyContactRelationship,
                entity.EmergencyContactPhone);
    }
}

public sealed record PersonSkillDto(
    MasterDataReferenceDto? Skill,
    string? ProficiencyLevel,
    double? YearsOfExperience)
{
    /// <summary>A skill given by name only (as the screens do) keeps the id, level and years already stored for it.</summary>
    public static List<PersonSkill> ToEntities(IEnumerable<PersonSkillDto>? skills, IEnumerable<PersonSkill>? existing = null)
    {
        var stored = existing?.ToList() ?? [];

        return (skills ?? [])
            .Select(skill =>
                (string.IsNullOrWhiteSpace(skill.Skill!.Id) ? ScreenText.Take(stored, skill.Skill.Name, entry => entry.Skill.Name) : null)
                ?? new PersonSkill
                {
                    Skill = skill.Skill.ToReference(),
                    ProficiencyLevel = PeopleOptions.Match(PeopleOptions.ProficiencyLevels, skill.ProficiencyLevel),
                    YearsOfExperience = skill.YearsOfExperience
                })
            .ToList();
    }

    public static List<PersonSkill> Named(IEnumerable<string>? names, IEnumerable<PersonSkill>? existing) =>
        ToEntities(AssetMasterText.CleanOptions(names).Select(name => new PersonSkillDto(new MasterDataReferenceDto(null, name), null, null)), existing);

    public static List<PersonSkillDto> FromEntities(IEnumerable<PersonSkill>? skills)
    {
        return (skills ?? [])
            .Select(skill => new PersonSkillDto(
                MasterDataReferenceDto.FromReference(skill.Skill),
                skill.ProficiencyLevel,
                skill.YearsOfExperience))
            .ToList();
    }
}

/// <summary>A certificate. Send its Id to keep an existing one; leave it out for a new one.</summary>
public sealed record PersonCertificationDto(
    string? Id,
    MasterDataReferenceDto? CertificationType,
    string? CertificateNumber,
    string? IssuedBy,
    DateTime? IssueDate,
    DateTime? ExpiryDate,
    string? DocumentUrl)
{
    /// <summary>The screens' names for the certification type's name and ExpiryDate.</summary>
    public string? Name { get => CertificationType?.Name; init { CertificationType ??= new MasterDataReferenceDto(null, value); FromScreen = true; } }

    [JsonConverter(typeof(CalendarDateConverter))]
    public DateTime? Expiry { get => ExpiryDate; init { ExpiryDate ??= value; FromScreen = true; } }

    private bool FromScreen { get; init; }

    public static List<PersonCertification> ToEntities(
        IEnumerable<PersonCertificationDto>? certifications,
        IEnumerable<PersonCertification>? existing = null)
    {
        var stored = existing?.ToList() ?? [];
        var existingIds = stored.Select(certification => certification.Id).ToHashSet();

        return (certifications ?? [])
            .Select(certification =>
            {
                var known = certification.FromScreen && string.IsNullOrWhiteSpace(certification.Id)
                    ? ScreenText.Take(stored, certification.CertificationType!.Name, entry => entry.CertificationType.Name)
                    : null;

                return known is null ? certification : certification with
                {
                    Id = known.Id,
                    CertificationType = MasterDataReferenceDto.FromReference(known.CertificationType),
                    CertificateNumber = certification.CertificateNumber ?? known.CertificateNumber,
                    IssuedBy = certification.IssuedBy ?? known.IssuedBy,
                    IssueDate = certification.IssueDate ?? known.IssueDate,
                    DocumentUrl = certification.DocumentUrl ?? known.DocumentUrl
                };
            })
            .Select(certification => new PersonCertification
            {
                Id = AssetMasterText.KeepOrNewId(certification.Id, existingIds),
                CertificationType = certification.CertificationType!.ToReference(),
                CertificateNumber = AssetMasterText.TrimOrNull(certification.CertificateNumber),
                IssuedBy = AssetMasterText.TrimOrNull(certification.IssuedBy),
                IssueDate = certification.IssueDate?.Date,
                ExpiryDate = certification.ExpiryDate?.Date,
                DocumentUrl = AssetMasterText.TrimOrNull(certification.DocumentUrl)
            })
            .ToList();
    }

    public static List<PersonCertificationDto> FromEntities(IEnumerable<PersonCertification>? certifications)
    {
        return (certifications ?? [])
            .Select(certification => new PersonCertificationDto(
                certification.Id,
                MasterDataReferenceDto.FromReference(certification.CertificationType),
                certification.CertificateNumber,
                certification.IssuedBy,
                certification.IssueDate,
                certification.ExpiryDate,
                certification.DocumentUrl))
            .ToList();
    }
}

internal static class PeopleContractText
{
    /// <summary>Picked references, dropping blank entries and repeats (same id, or same name when there is no id).</summary>
    public static List<MasterDataReference> References(IEnumerable<MasterDataReferenceDto?>? references)
    {
        return (references ?? [])
            .Select(AssetMasterText.ReferenceOrNull)
            .OfType<MasterDataReference>()
            .DistinctBy(reference => string.IsNullOrWhiteSpace(reference.Id)
                ? "name:" + reference.Name.Trim().ToUpperInvariant()
                : "id:" + reference.Id.Trim())
            .ToList();
    }

    public static List<MasterDataReferenceDto> ReferenceDtos(IEnumerable<MasterDataReference>? references)
    {
        return (references ?? []).Select(MasterDataReferenceDto.FromReference).ToList();
    }

    /// <summary>"Active" or "Inactive" in their usual spelling (validation has already rejected anything else).</summary>
    public static string ActiveInactive(string status) =>
        string.Equals(status.Trim(), MasterDataStatuses.Inactive, StringComparison.OrdinalIgnoreCase)
            ? MasterDataStatuses.Inactive
            : MasterDataStatuses.Active;
}
