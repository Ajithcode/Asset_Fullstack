using A360.MasterDataManagement.Api.Contracts;

namespace A360.MasterDataManagement.Api.Validation;

public static class EmployeeValidationExtensions
{
    private const int NameMaxLength = 150;
    private const int EmployeeIdMaxLength = 50;

    public static Dictionary<string, string[]> Validate(
        this CreateEmployeeRequest request)
    {
        return request.CheckScreen(ValidateFields(
            request.EmployeeName, request.EmployeeId, request.Department, request.Designation,
            request.Email, request.PhoneNumber, request.Status, request.PhotoUrl,
            request.Employment, request.Contact, request.Skills, request.Certifications, request.AccessSettings));
    }

    public static Dictionary<string, string[]> Validate(
        this UpdateEmployeeRequest request)
    {
        return request.CheckScreen(ValidateFields(
            request.EmployeeName, request.EmployeeId, request.Department, request.Designation,
            request.Email, request.PhoneNumber, request.Status, request.PhotoUrl,
            request.Employment, request.Contact, request.Skills, request.Certifications, request.AccessSettings));
    }

    public static Dictionary<string, string[]> Validate(
        this UpdateEmployeeStatusRequest request)
    {
        var errors = new Dictionary<string, string[]>();
        ValidateStatus(errors, request.Status, required: true);
        return errors;
    }

    private static Dictionary<string, string[]> ValidateFields(
        string? employeeName,
        string? employeeId,
        MasterDataReferenceDto? department,
        string? designation,
        string? email,
        string? phoneNumber,
        string? status,
        string? photoUrl,
        EmployeeEmploymentDto? employment,
        PersonContactDto? contact,
        List<PersonSkillDto>? skills,
        List<PersonCertificationDto>? certifications,
        EmployeeAccessSettingsDto? accessSettings)
    {
        var errors = new Dictionary<string, string[]>();

        // Basic Information
        AssetMasterSectionValidation.Required(errors, "EmployeeName", employeeName, "Full name", NameMaxLength);
        AssetMasterSectionValidation.Required(errors, "EmployeeId", employeeId, "Employee ID", EmployeeIdMaxLength);
        AssetMasterSectionValidation.Reference(errors, "Department", department, "Department", required: false);
        PeopleValidation.MaxLength(errors, "Designation", designation, "Designation");
        ContactValidation.ValidateEmailAndPhone(errors, email, phoneNumber);
        ValidateStatus(errors, status, required: false);
        AssetMasterSectionValidation.Image(errors, "PhotoUrl", photoUrl);

        ValidateEmployment(errors, employment);
        PeopleValidation.Contact(errors, contact);
        PeopleValidation.Skills(errors, skills);
        PeopleValidation.Certifications(errors, certifications);
        ValidateAccessSettings(errors, accessSettings);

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
        else if (EmployeeStatuses.Normalize(status) is null)
        {
            errors["Status"] = [$"Status must be one of: {string.Join(", ", EmployeeStatuses.All)}"];
        }
    }

    private static void ValidateEmployment(Dictionary<string, string[]> errors, EmployeeEmploymentDto? employment)
    {
        if (employment is null)
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(employment.EmploymentType)
            && EmployeeOptions.Match(EmployeeOptions.EmploymentTypes, employment.EmploymentType) is null)
        {
            errors["Employment.EmploymentType"] =
                [$"Employment type must be one of: {string.Join(", ", EmployeeOptions.EmploymentTypes)}"];
        }

        if (employment.DateOfJoining is { } joined)
        {
            if (employment.ConfirmationDate is { } confirmed && confirmed.Date < joined.Date)
            {
                errors["Employment.ConfirmationDate"] = ["Confirmation date cannot be before the date of joining"];
            }

            if (employment.ExitDate is { } exited && exited.Date < joined.Date)
            {
                errors["Employment.ExitDate"] = ["Exit date cannot be before the date of joining"];
            }
        }

        AssetMasterSectionValidation.Reference(errors, "Employment.ReportingManager", employment.ReportingManager, "Reporting manager", required: false);
        AssetMasterSectionValidation.Reference(errors, "Employment.Site", employment.Site, "Site", required: false);
        AssetMasterSectionValidation.Reference(errors, "Employment.Location", employment.Location, "Location", required: false);
        AssetMasterSectionValidation.Reference(errors, "Employment.Shift", employment.Shift, "Shift", required: false);
        AssetMasterSectionValidation.Reference(errors, "Employment.Team", employment.Team, "Team", required: false);
        PeopleValidation.MaxLength(errors, "Employment.Grade", employment.Grade, "Grade");
        PeopleValidation.MaxLength(errors, "Employment.CostCenter", employment.CostCenter, "Cost center");
    }

    private static void ValidateAccessSettings(Dictionary<string, string[]> errors, EmployeeAccessSettingsDto? access)
    {
        if (access is null)
        {
            return;
        }

        AssetMasterSectionValidation.Reference(errors, "AccessSettings.Role", access.Role, "Role", required: access.SystemAccess);

        if (access.CanApproveRequests && access.ApprovalLimit is < 0)
        {
            errors["AccessSettings.ApprovalLimit"] = ["Approval limit cannot be negative"];
        }

        PeopleValidation.MaxLength(errors, "AccessSettings.PreferredLanguage", access.PreferredLanguage, "Preferred language", 50);

        if (!string.IsNullOrWhiteSpace(access.TimeZone)
            && !TimeZoneInfo.TryFindSystemTimeZoneById(access.TimeZone.Trim(), out _))
        {
            errors["AccessSettings.TimeZone"] = ["Time zone must be a time zone id such as Asia/Dubai"];
        }
    }
}
