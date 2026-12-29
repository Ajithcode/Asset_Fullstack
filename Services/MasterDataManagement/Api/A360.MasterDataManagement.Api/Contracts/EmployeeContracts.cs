using System.Text.Json.Serialization;
using A360.MasterDataManagement.Domain.ValueObjects;
using EmployeeEntity = A360.MasterDataManagement.Domain.Entities.Employee;

namespace A360.MasterDataManagement.Api.Contracts;

/// <summary>Statuses an employee can be in; "On Leave" still counts as a current employee.</summary>
public static class EmployeeStatuses
{
    public const string Active = "Active";
    public const string Inactive = "Inactive";
    public const string OnLeave = "On Leave";
    public const string Resigned = "Resigned";
    public const string Terminated = "Terminated";

    /// <summary>Set for technicians.</summary>
    public const string OnDuty = "On Duty";

    public static readonly string[] All = [Active, OnDuty, Inactive, OnLeave, Resigned, Terminated];

    /// <summary>The known spelling of a status, or null when it is not one of them.</summary>
    public static string? Normalize(string? status) =>
        string.IsNullOrWhiteSpace(status)
            ? null
            : All.FirstOrDefault(known => string.Equals(
                known.Replace(" ", string.Empty),
                status.Trim().Replace(" ", string.Empty).Replace("-", string.Empty).Replace("_", string.Empty),
                StringComparison.OrdinalIgnoreCase));
}

public static class EmployeeOptions
{
    public static readonly string[] EmploymentTypes = ["Permanent", "Full-Time", "Part-Time", "Contract", "Temporary", "Intern"];

    public static string? Match(string[] options, string? value) => PeopleOptions.Match(options, value);
}

// ---- Tabs ----

public sealed record EmployeeEmploymentDto(
    string? EmploymentType,
    DateTime? DateOfJoining,
    DateTime? ConfirmationDate,
    DateTime? ExitDate,
    MasterDataReferenceDto? ReportingManager,
    MasterDataReferenceDto? Site,
    MasterDataReferenceDto? Location,
    MasterDataReferenceDto? Shift,
    MasterDataReferenceDto? Team,
    string? Grade,
    string? CostCenter)
{
    public EmployeeEmployment ToEntity()
    {
        return new EmployeeEmployment
        {
            EmploymentType = EmployeeOptions.Match(EmployeeOptions.EmploymentTypes, EmploymentType),
            DateOfJoining = DateOfJoining?.Date,
            ConfirmationDate = ConfirmationDate?.Date,
            ExitDate = ExitDate?.Date,
            ReportingManager = AssetMasterText.ReferenceOrNull(ReportingManager),
            Site = AssetMasterText.ReferenceOrNull(Site),
            Location = AssetMasterText.ReferenceOrNull(Location),
            Shift = AssetMasterText.ReferenceOrNull(Shift),
            Team = AssetMasterText.ReferenceOrNull(Team),
            Grade = AssetMasterText.TrimOrNull(Grade),
            CostCenter = AssetMasterText.TrimOrNull(CostCenter)
        };
    }

    public static EmployeeEmploymentDto? FromEntity(EmployeeEmployment? entity)
    {
        return entity is null
            ? null
            : new EmployeeEmploymentDto(
                entity.EmploymentType,
                entity.DateOfJoining,
                entity.ConfirmationDate,
                entity.ExitDate,
                AssetMasterText.ReferenceDtoOrNull(entity.ReportingManager),
                AssetMasterText.ReferenceDtoOrNull(entity.Site),
                AssetMasterText.ReferenceDtoOrNull(entity.Location),
                AssetMasterText.ReferenceDtoOrNull(entity.Shift),
                AssetMasterText.ReferenceDtoOrNull(entity.Team),
                entity.Grade,
                entity.CostCenter);
    }
}

public sealed record EmployeeAccessSettingsDto(
    bool SystemAccess,
    MasterDataReferenceDto? Role,
    bool? CanHoldAssets,
    bool? CanBeAssignedTasks,
    bool CanApproveRequests,
    decimal? ApprovalLimit,
    bool? EmailNotifications,
    bool SmsNotifications,
    string? PreferredLanguage,
    string? TimeZone)
{
    public EmployeeAccessSettings ToEntity()
    {
        return new EmployeeAccessSettings
        {
            SystemAccess = SystemAccess,
            Role = SystemAccess ? AssetMasterText.ReferenceOrNull(Role) : null,
            CanHoldAssets = CanHoldAssets ?? true,
            CanBeAssignedTasks = CanBeAssignedTasks ?? true,
            CanApproveRequests = CanApproveRequests,
            ApprovalLimit = CanApproveRequests ? ApprovalLimit : null,
            EmailNotifications = EmailNotifications ?? true,
            SmsNotifications = SmsNotifications,
            PreferredLanguage = AssetMasterText.TrimOrNull(PreferredLanguage),
            TimeZone = AssetMasterText.TrimOrNull(TimeZone)
        };
    }

    public static EmployeeAccessSettingsDto? FromEntity(EmployeeAccessSettings? entity)
    {
        return entity is null
            ? null
            : new EmployeeAccessSettingsDto(
                entity.SystemAccess,
                AssetMasterText.ReferenceDtoOrNull(entity.Role),
                entity.CanHoldAssets,
                entity.CanBeAssignedTasks,
                entity.CanApproveRequests,
                entity.ApprovalLimit,
                entity.EmailNotifications,
                entity.SmsNotifications,
                entity.PreferredLanguage,
                entity.TimeZone);
    }
}

// ---- Requests ----

public sealed record CreateEmployeeRequest(
    string? EmployeeName,
    string? EmployeeId,
    MasterDataReferenceDto? Department,
    string? Designation,
    string? Email,
    string? PhoneNumber,
    string? Status,
    string? PhotoUrl,
    EmployeeEmploymentDto? Employment,
    PersonContactDto? Contact,
    [property: JsonConverter(typeof(SkillListConverter))] List<PersonSkillDto>? Skills,
    List<PersonCertificationDto>? Certifications,
    EmployeeAccessSettingsDto? AccessSettings,
    string? CreatedBy,
    string? ClientId,
    string? TenantId) : EmployeeScreenFields
{
    public EmployeeEntity ToEntity()
    {
        var employee = new EmployeeEntity
        {
            EmployeeName = EmployeeName!.Trim(),
            EmployeeId = EmployeeId!.Trim(),
            Department = Department?.ToReference(),
            Designation = AssetMasterText.TrimOrNull(Designation),
            Email = AssetMasterText.TrimOrNull(Email),
            PhoneNumber = AssetMasterText.TrimOrNull(PhoneNumber),
            PhotoUrl = AssetMasterText.TrimOrNull(PhotoUrl),
            Employment = Employment?.ToEntity(),
            Contact = Contact?.ToEntity(),
            Skills = PersonSkillDto.ToEntities(Skills),
            Certifications = PersonCertificationDto.ToEntities(Certifications),
            AccessSettings = (AccessSettings ?? DefaultAccessSettings).ToEntity(),

            CreatedBy = CreatedBy,
            ClientId = ClientId,
            TenantId = TenantId,
            Status = EmployeeStatuses.Normalize(Status) ?? EmployeeStatuses.Active,

            CreatedAt = DateTime.UtcNow,
            IsDeleted = false
        };

        Apply(employee);

        return employee;
    }

    private static readonly EmployeeAccessSettingsDto DefaultAccessSettings =
        new(false, null, true, true, false, null, true, false, null, null);
}

/// <summary>
/// Replaces the employee's details. A tab left out (null) is kept as it is, so callers that only
/// know the basic fields do not clear the rest; send an empty list to clear skills or certifications.
/// </summary>
public sealed record UpdateEmployeeRequest(
    string? EmployeeName,
    string? EmployeeId,
    MasterDataReferenceDto? Department,
    string? Designation,
    string? Email,
    string? PhoneNumber,
    string? Status,
    string? PhotoUrl,
    EmployeeEmploymentDto? Employment,
    PersonContactDto? Contact,
    [property: JsonConverter(typeof(SkillListConverter))] List<PersonSkillDto>? Skills,
    List<PersonCertificationDto>? Certifications,
    EmployeeAccessSettingsDto? AccessSettings,
    string? UpdatedBy) : EmployeeScreenFields
{
    public void ApplyTo(EmployeeEntity employee)
    {
        employee.EmployeeName = EmployeeName!.Trim();
        employee.EmployeeId = EmployeeId!.Trim();
        employee.Department = Department?.ToReference();
        employee.Designation = AssetMasterText.TrimOrNull(Designation);
        employee.Email = AssetMasterText.TrimOrNull(Email);
        employee.PhoneNumber = AssetMasterText.TrimOrNull(PhoneNumber);
        employee.PhotoUrl = AssetMasterText.TrimOrNull(PhotoUrl);

        if (Employment is not null)
        {
            employee.Employment = Employment.ToEntity();
        }

        if (Contact is not null)
        {
            employee.Contact = Contact.ToEntity();
        }

        if (Skills is not null)
        {
            employee.Skills = PersonSkillDto.ToEntities(Skills, employee.Skills);
        }

        if (Certifications is not null)
        {
            employee.Certifications = PersonCertificationDto.ToEntities(Certifications, employee.Certifications);
        }

        if (AccessSettings is not null)
        {
            employee.AccessSettings = AccessSettings.ToEntity();
        }

        employee.UpdatedBy = UpdatedBy;
        employee.UpdatedAt = DateTime.UtcNow;

        if (EmployeeStatuses.Normalize(Status) is { } status)
        {
            employee.Status = status;
        }

        Apply(employee);
    }
}

public sealed record UpdateEmployeeStatusRequest(
    string? Status,
    string? UpdatedBy);

public sealed record NextEmployeeIdResponse(string EmployeeId);

public sealed record EmployeeOptionsResponse(
    string[] Statuses,
    string[] EmploymentTypes,
    string[] ProficiencyLevels);

// ---- Responses ----

// Id is the record id; EmployeeId is the organisation's employee number.
public sealed record EmployeeResponse(
    string Id,
    string EmployeeName,
    string EmployeeId,
    MasterDataReferenceDto? Department,
    string? Designation,
    string? Email,
    string? PhoneNumber,
    string? PhotoUrl,
    EmployeeEmploymentDto? Employment,
    PersonContactDto? Contact,
    List<string> Skills,
    List<PersonSkillDto> SkillDetails,
    List<PersonCertificationDto> Certifications,
    EmployeeAccessSettingsDto? AccessSettings,
    string? CreatedBy,
    DateTime? CreatedAt,
    string? UpdatedBy,
    DateTime? UpdatedAt,
    string? ClientId,
    string? TenantId,
    string? Status,
    bool IsDeleted) : EmployeeScreenFields
{
    public static EmployeeResponse FromEntity(EmployeeEntity employee)
    {
        var response = new EmployeeResponse(
            employee.Id ?? string.Empty,
            employee.EmployeeName ?? string.Empty,
            employee.EmployeeId ?? string.Empty,
            employee.Department is null
                ? null
                : MasterDataReferenceDto.FromReference(employee.Department),
            employee.Designation,
            employee.Email,
            employee.PhoneNumber,
            employee.PhotoUrl,
            EmployeeEmploymentDto.FromEntity(employee.Employment),
            PersonContactDto.FromEntity(employee.Contact),
            (employee.Skills ?? []).Select(skill => skill.Skill.Name).ToList(),
            PersonSkillDto.FromEntities(employee.Skills),
            PersonCertificationDto.FromEntities(employee.Certifications),
            EmployeeAccessSettingsDto.FromEntity(employee.AccessSettings),
            employee.CreatedBy,
            employee.CreatedAt,
            employee.UpdatedBy,
            employee.UpdatedAt,
            employee.ClientId,
            employee.TenantId,
            employee.Status,
            employee.IsDeleted
        );

        response.Fill(employee);

        return response;
    }
}
