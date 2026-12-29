using A360.MasterDataManagement.Api.Contracts;

namespace A360.MasterDataManagement.Api.Validation;

public static class TechnicianValidationExtensions
{
    private const int NameMaxLength = 150;
    private const int TechnicianIdMaxLength = 50;

    public static Dictionary<string, string[]> Validate(
        this CreateTechnicianRequest request)
    {
        return request.CheckScreen(ValidateFields(
            request.TechnicianName, request.TechnicianId, request.PrimarySkill, request.PrimarySkillId, request.AssignedTeam,
            request.Email, request.PhoneNumber, request.Status, request.PhotoUrl,
            request.Skills, request.Certifications, request.Employment, request.Contact, request.Settings));
    }

    public static Dictionary<string, string[]> Validate(
        this UpdateTechnicianRequest request)
    {
        return request.CheckScreen(ValidateFields(
            request.TechnicianName, request.TechnicianId, request.PrimarySkill, request.PrimarySkillId, request.AssignedTeam,
            request.Email, request.PhoneNumber, request.Status, request.PhotoUrl,
            request.Skills, request.Certifications, request.Employment, request.Contact, request.Settings));
    }

    public static Dictionary<string, string[]> Validate(
        this UpdateTechnicianStatusRequest request)
    {
        var errors = new Dictionary<string, string[]>();
        ValidateStatus(errors, request.Status, required: true);
        return errors;
    }

    private static Dictionary<string, string[]> ValidateFields(
        string? technicianName,
        string? technicianId,
        string? primarySkill,
        string? primarySkillId,
        MasterDataReferenceDto? assignedTeam,
        string? email,
        string? phoneNumber,
        string? status,
        string? photoUrl,
        List<PersonSkillDto>? skills,
        List<PersonCertificationDto>? certifications,
        TechnicianEmploymentDto? employment,
        PersonContactDto? contact,
        TechnicianSettingsDto? settings)
    {
        var errors = new Dictionary<string, string[]>();

        // Basic Information
        AssetMasterSectionValidation.Required(errors, "TechnicianName", technicianName, "Full name", NameMaxLength);
        AssetMasterSectionValidation.Required(errors, "TechnicianId", technicianId, "Technician ID", TechnicianIdMaxLength);
        PeopleValidation.MaxLength(errors, "PrimarySkill", primarySkill, "Primary skill", 100);

        if (!string.IsNullOrWhiteSpace(primarySkillId) && !A360.Repository.Repositories.MongoObjectId.IsValid(primarySkillId.Trim()))
        {
            errors["PrimarySkillId"] = ["Primary skill must be picked from the skill list"];
        }

        AssetMasterSectionValidation.Reference(errors, "AssignedTeam", assignedTeam, "Assigned team", required: false);

        if (string.IsNullOrWhiteSpace(email))
        {
            errors["Email"] = ["Email is required"];
        }

        ContactValidation.ValidateEmailAndPhone(errors, email, phoneNumber);
        ValidateStatus(errors, status, required: false);
        AssetMasterSectionValidation.Image(errors, "PhotoUrl", photoUrl);

        // Skills & Certification
        PeopleValidation.Skills(errors, skills);
        PeopleValidation.Certifications(errors, certifications);

        // Employment
        if (employment is not null)
        {
            if (!string.IsNullOrWhiteSpace(employment.EmploymentType)
                && PeopleOptions.Match(TechnicianOptions.EmploymentTypes, employment.EmploymentType) is null)
            {
                errors["Employment.EmploymentType"] =
                    [$"Employment type must be one of: {string.Join(", ", TechnicianOptions.EmploymentTypes)}"];
            }

            PeopleValidation.MaxLength(errors, "Employment.ContractorCompany", employment.ContractorCompany, "Contractor company");
            AssetMasterSectionValidation.Reference(errors, "Employment.Employee", employment.Employee, "Employee record", required: false);
            AssetMasterSectionValidation.Reference(errors, "Employment.Supervisor", employment.Supervisor, "Supervisor", required: false);
            AssetMasterSectionValidation.Reference(errors, "Employment.Department", employment.Department, "Department", required: false);
            AssetMasterSectionValidation.Reference(errors, "Employment.Site", employment.Site, "Site", required: false);
            AssetMasterSectionValidation.Reference(errors, "Employment.Location", employment.Location, "Location", required: false);
            AssetMasterSectionValidation.Reference(errors, "Employment.Shift", employment.Shift, "Shift", required: false);
            AssetMasterSectionValidation.Range(errors, "Employment.ExperienceYears", employment.ExperienceYears, 0, 60, "Experience");

            if (employment.HourlyRate is < 0)
            {
                errors["Employment.HourlyRate"] = ["Hourly rate cannot be negative"];
            }

            if (employment.OvertimeRate is < 0)
            {
                errors["Employment.OvertimeRate"] = ["Overtime rate cannot be negative"];
            }

            if (!string.IsNullOrWhiteSpace(employment.Currency) && employment.Currency.Trim().Length != 3)
            {
                errors["Employment.Currency"] = ["Currency must be a 3-letter code such as AED"];
            }

            if (employment.DateOfJoining is { } joined && joined.Date > DateTime.UtcNow.Date.AddYears(1))
            {
                errors["Employment.DateOfJoining"] = ["Date of joining is too far in the future"];
            }
        }

        // Contact
        PeopleValidation.Contact(errors, contact);

        // Settings
        if (settings?.MaxOpenWorkOrders is < 1 or > 500)
        {
            errors["Settings.MaxOpenWorkOrders"] = ["Maximum open work orders must be between 1 and 500"];
        }

        return errors;
    }

    private static void ValidateStatus(Dictionary<string, string[]> errors, string? status, bool required)
    {
        if (string.IsNullOrWhiteSpace(status))
        {
            if (required)
            {
                errors["Status"] = ["Status is required"];
            }
        }
        else if (PeopleOptions.Match(TechnicianOptions.Statuses, status) is null)
        {
            errors["Status"] = [$"Status must be one of: {string.Join(", ", TechnicianOptions.Statuses)}"];
        }
    }
}
