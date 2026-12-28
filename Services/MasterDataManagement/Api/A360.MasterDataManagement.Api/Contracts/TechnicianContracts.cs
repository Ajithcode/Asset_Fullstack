using A360.MasterDataManagement.Domain.ValueObjects;
using TechnicianEntity = A360.MasterDataManagement.Domain.Entities.Technician;

namespace A360.MasterDataManagement.Api.Contracts;

public static class TechnicianOptions
{
    public const string Active = "Active";
    public const string OnDuty = "On Duty";
    public const string OnLeave = "On Leave";
    public const string Inactive = "Inactive";

    public static readonly string[] Statuses = [Active, OnDuty, OnLeave, Inactive];

    public static readonly string[] EmploymentTypes = ["Permanent", "Full-Time", "Part-Time", "Contract", "Temporary", "Intern", "Third-Party"];
}

// ---- Tabs ----

public sealed record TechnicianEmploymentDto(
    MasterDataReferenceDto? Employee,
    string? EmploymentType,
    string? ContractorCompany,
    DateTime? DateOfJoining,
    MasterDataReferenceDto? Supervisor,
    MasterDataReferenceDto? Department,
    MasterDataReferenceDto? Site,
    MasterDataReferenceDto? Location,
    MasterDataReferenceDto? Shift,
    double? ExperienceYears,
    decimal? HourlyRate,
    decimal? OvertimeRate,
    string? Currency)
{
    public TechnicianEmployment ToEntity()
    {
        var employmentType = PeopleOptions.Match(TechnicianOptions.EmploymentTypes, EmploymentType);

        return new TechnicianEmployment
        {
            Employee = AssetMasterText.ReferenceOrNull(Employee),
            EmploymentType = employmentType,
            // Only contractors work for another company.
            ContractorCompany = employmentType is "Contract" or "Third-Party" ? AssetMasterText.TrimOrNull(ContractorCompany) : null,
            DateOfJoining = DateOfJoining?.Date,
            Supervisor = AssetMasterText.ReferenceOrNull(Supervisor),
            Department = AssetMasterText.ReferenceOrNull(Department),
            Site = AssetMasterText.ReferenceOrNull(Site),
            Location = AssetMasterText.ReferenceOrNull(Location),
            Shift = AssetMasterText.ReferenceOrNull(Shift),
            ExperienceYears = ExperienceYears,
            HourlyRate = HourlyRate,
            OvertimeRate = OvertimeRate,
            Currency = AssetMasterText.TrimOrNull(Currency)?.ToUpperInvariant()
        };
    }

    public static TechnicianEmploymentDto? FromEntity(TechnicianEmployment? entity)
    {
        return entity is null
            ? null
            : new TechnicianEmploymentDto(
                AssetMasterText.ReferenceDtoOrNull(entity.Employee),
                entity.EmploymentType,
                entity.ContractorCompany,
                entity.DateOfJoining,
                AssetMasterText.ReferenceDtoOrNull(entity.Supervisor),
                AssetMasterText.ReferenceDtoOrNull(entity.Department),
                AssetMasterText.ReferenceDtoOrNull(entity.Site),
                AssetMasterText.ReferenceDtoOrNull(entity.Location),
                AssetMasterText.ReferenceDtoOrNull(entity.Shift),
                entity.ExperienceYears,
                entity.HourlyRate,
                entity.OvertimeRate,
                entity.Currency);
    }
}

public sealed record TechnicianSettingsDto(
    bool? AvailableForAssignment,
    int? MaxOpenWorkOrders,
    bool? MobileAppAccess,
    bool? CanCloseWorkOrders,
    bool RequiresApprovalToClose,
    bool? EmailNotifications,
    bool SmsNotifications,
    bool? PushNotifications)
{
    public static readonly TechnicianSettingsDto Defaults = new(true, null, true, true, false, true, false, true);

    public TechnicianSettings ToEntity()
    {
        return new TechnicianSettings
        {
            AvailableForAssignment = AvailableForAssignment ?? true,
            MaxOpenWorkOrders = MaxOpenWorkOrders,
            MobileAppAccess = MobileAppAccess ?? true,
            CanCloseWorkOrders = CanCloseWorkOrders ?? true,
            RequiresApprovalToClose = RequiresApprovalToClose,
            EmailNotifications = EmailNotifications ?? true,
            SmsNotifications = SmsNotifications,
            PushNotifications = PushNotifications ?? true
        };
    }

    public static TechnicianSettingsDto? FromEntity(TechnicianSettings? entity)
    {
        return entity is null
            ? null
            : new TechnicianSettingsDto(
                entity.AvailableForAssignment,
                entity.MaxOpenWorkOrders,
                entity.MobileAppAccess,
                entity.CanCloseWorkOrders,
                entity.RequiresApprovalToClose,
                entity.EmailNotifications,
                entity.SmsNotifications,
                entity.PushNotifications);
    }
}

// ---- Requests ----

/// <summary>
/// The primary skill is picked from Skill: send PrimarySkillId (its name is filled in). PrimarySkill on its
/// own is still taken as typed text, as older clients send it.
/// </summary>
public sealed record CreateTechnicianRequest(
    string? TechnicianName,
    string? TechnicianId,
    string? PrimarySkill,
    string? PrimarySkillId,
    MasterDataReferenceDto? AssignedTeam,
    string? Email,
    string? PhoneNumber,
    string? Status,
    string? PhotoUrl,
    List<PersonSkillDto>? Skills,
    List<PersonCertificationDto>? Certifications,
    TechnicianEmploymentDto? Employment,
    PersonContactDto? Contact,
    TechnicianSettingsDto? Settings,
    string? CreatedBy,
    string? ClientId,
    string? TenantId) : TechnicianScreenFields
{
    public TechnicianEntity ToEntity()
    {
        var technician = new TechnicianEntity
        {
            TechnicianName = TechnicianName!.Trim(),
            TechnicianId = TechnicianId!.Trim(),
            PrimarySkill = AssetMasterText.TrimOrNull(PrimarySkill),
            PrimarySkillId = AssetMasterText.TrimOrNull(PrimarySkillId),
            AssignedTeam = AssetMasterText.ReferenceOrNull(AssignedTeam),
            Email = AssetMasterText.TrimOrNull(Email),
            PhoneNumber = AssetMasterText.TrimOrNull(PhoneNumber),
            PhotoUrl = AssetMasterText.TrimOrNull(PhotoUrl),
            Skills = PersonSkillDto.ToEntities(Skills),
            Certifications = PersonCertificationDto.ToEntities(Certifications),
            Employment = Employment?.ToEntity(),
            Contact = Contact?.ToEntity(),
            Settings = (Settings ?? TechnicianSettingsDto.Defaults).ToEntity(),

            CreatedBy = CreatedBy,
            ClientId = ClientId,
            TenantId = TenantId,
            Status = PeopleOptions.Match(TechnicianOptions.Statuses, Status) ?? TechnicianOptions.Active,

            CreatedAt = DateTime.UtcNow,
            IsDeleted = false
        };

        Apply(technician);

        return technician;
    }
}

/// <summary>A tab left out (null) is kept as it is; send an empty list to clear skills or certifications.</summary>
public sealed record UpdateTechnicianRequest(
    string? TechnicianName,
    string? TechnicianId,
    string? PrimarySkill,
    string? PrimarySkillId,
    MasterDataReferenceDto? AssignedTeam,
    string? Email,
    string? PhoneNumber,
    string? Status,
    string? PhotoUrl,
    List<PersonSkillDto>? Skills,
    List<PersonCertificationDto>? Certifications,
    TechnicianEmploymentDto? Employment,
    PersonContactDto? Contact,
    TechnicianSettingsDto? Settings,
    string? UpdatedBy) : TechnicianScreenFields
{
    public void ApplyTo(TechnicianEntity technician)
    {
        technician.TechnicianName = TechnicianName!.Trim();
        technician.TechnicianId = TechnicianId!.Trim();
        technician.PrimarySkill = AssetMasterText.TrimOrNull(PrimarySkill);
        technician.PrimarySkillId = AssetMasterText.TrimOrNull(PrimarySkillId);
        technician.AssignedTeam = AssetMasterText.ReferenceOrNull(AssignedTeam);
        technician.Email = AssetMasterText.TrimOrNull(Email);
        technician.PhoneNumber = AssetMasterText.TrimOrNull(PhoneNumber);
        technician.PhotoUrl = AssetMasterText.TrimOrNull(PhotoUrl);

        if (Skills is not null)
        {
            technician.Skills = PersonSkillDto.ToEntities(Skills, technician.Skills);
        }

        if (Certifications is not null)
        {
            technician.Certifications = PersonCertificationDto.ToEntities(Certifications, technician.Certifications);
        }

        if (Employment is not null)
        {
            technician.Employment = Employment.ToEntity();
        }

        if (Contact is not null)
        {
            technician.Contact = Contact.ToEntity();
        }

        if (Settings is not null)
        {
            technician.Settings = Settings.ToEntity();
        }

        technician.UpdatedBy = UpdatedBy;
        technician.UpdatedAt = DateTime.UtcNow;

        if (PeopleOptions.Match(TechnicianOptions.Statuses, Status) is { } status)
        {
            technician.Status = status;
        }

        Apply(technician);
    }
}

public sealed record UpdateTechnicianStatusRequest(
    string? Status,
    string? UpdatedBy);

public sealed record NextTechnicianIdResponse(string TechnicianId);

public sealed record TechnicianOptionsResponse(
    string[] Statuses,
    string[] EmploymentTypes,
    string[] ProficiencyLevels);

// ---- Responses ----

// Id is the record id; TechnicianId is the organisation's technician number.
public sealed record TechnicianResponse(
    string Id,
    string TechnicianName,
    string TechnicianId,
    string? PrimarySkill,
    string? PrimarySkillId,
    MasterDataReferenceDto? AssignedTeam,
    string? Email,
    string? PhoneNumber,
    string? PhotoUrl,
    List<PersonSkillDto> Skills,
    List<PersonCertificationDto> Certifications,
    TechnicianEmploymentDto? Employment,
    PersonContactDto? Contact,
    TechnicianSettingsDto? Settings,
    string? CreatedBy,
    DateTime? CreatedAt,
    string? UpdatedBy,
    DateTime? UpdatedAt,
    string? ClientId,
    string? TenantId,
    string? Status,
    bool IsDeleted) : TechnicianScreenFields
{
    public static TechnicianResponse FromEntity(TechnicianEntity technician)
    {
        var response = new TechnicianResponse(
            technician.Id ?? string.Empty,
            technician.TechnicianName ?? string.Empty,
            technician.TechnicianId ?? string.Empty,
            technician.PrimarySkill,
            technician.PrimarySkillId,
            technician.AssignedTeam is null
                ? null
                : MasterDataReferenceDto.FromReference(technician.AssignedTeam),
            technician.Email,
            technician.PhoneNumber,
            technician.PhotoUrl,
            PersonSkillDto.FromEntities(technician.Skills),
            PersonCertificationDto.FromEntities(technician.Certifications),
            TechnicianEmploymentDto.FromEntity(technician.Employment),
            PersonContactDto.FromEntity(technician.Contact),
            TechnicianSettingsDto.FromEntity(technician.Settings),
            technician.CreatedBy,
            technician.CreatedAt,
            technician.UpdatedBy,
            technician.UpdatedAt,
            technician.ClientId,
            technician.TenantId,
            technician.Status,
            technician.IsDeleted
        );

        response.Fill(technician);

        return response;
    }
}
