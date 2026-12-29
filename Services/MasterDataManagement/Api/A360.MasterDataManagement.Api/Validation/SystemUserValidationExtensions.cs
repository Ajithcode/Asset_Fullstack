using A360.MasterDataManagement.Api.Contracts;

namespace A360.MasterDataManagement.Api.Validation;

public static class SystemUserValidationExtensions
{
    public static Dictionary<string, string[]> Validate(
        this CreateSystemUserRequest request)
    {
        return request.CheckScreen(ValidateFields(request.FullName, request.Username, request.Email, request.Department, request.PrimaryRole, request.Phone, request.AdditionalRoles, request.PhotoUrl, request.Status));
    }

    public static Dictionary<string, string[]> Validate(
        this UpdateSystemUserRequest request)
    {
        return request.CheckScreen(ValidateFields(request.FullName, request.Username, request.Email, request.Department, request.PrimaryRole, request.Phone, request.AdditionalRoles, request.PhotoUrl, request.Status));
    }

    public static Dictionary<string, string[]> Validate(
        this UpdateSystemUserStatusRequest request)
    {
        var errors = new Dictionary<string, string[]>();

        AssetMasterSectionValidation.Status(errors, request.Status, required: true);

        return errors;
    }

    private static Dictionary<string, string[]> ValidateFields(
        string? fullName,
        string? username,
        string? email,
        MasterDataReferenceDto? department,
        MasterDataReferenceDto? primaryRole,
        string? phone,
        List<MasterDataReferenceDto>? additionalRoles,
        string? photoUrl,
        string? status)
    {
        var errors = new Dictionary<string, string[]>();

        AssetMasterSectionValidation.Required(errors, "FullName", fullName, "Full name", AssetMasterSectionValidation.NameMaxLength);
        AssetMasterSectionValidation.Required(errors, "Username", username, "Username", 100);

        if (!string.IsNullOrWhiteSpace(username) && username.Trim().Any(char.IsWhiteSpace))
        {
            errors["Username"] = ["Username cannot contain spaces"];
        }

        AssetMasterSectionValidation.Required(errors, "Email", email, "Email", 254);

        ContactValidation.ValidateEmailAndPhone(errors, email, null);

        if (string.IsNullOrWhiteSpace(department?.Id))
        {
            errors["Department"] =
                ["Department is required: pick a department by id"];
        }

        if (string.IsNullOrWhiteSpace(primaryRole?.Id))
        {
            errors["PrimaryRole"] =
                ["PrimaryRole is required: pick a role by id"];
        }

        ContactValidation.ValidateEmailAndPhone(errors, null, phone, "Phone");

        if (additionalRoles is not null && additionalRoles.Any(role => role is null || string.IsNullOrWhiteSpace(role.Id)))
        {
            errors["AdditionalRoles"] = ["Every additional role must be picked from the list (it needs an id)"];
        }

        AssetMasterSectionValidation.Image(errors, "PhotoUrl", photoUrl);
        AssetMasterSectionValidation.Status(errors, status);

        return errors;
    }
}
