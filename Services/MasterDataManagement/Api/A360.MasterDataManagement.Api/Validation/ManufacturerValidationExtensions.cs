using A360.MasterDataManagement.Api.Contracts;

namespace A360.MasterDataManagement.Api.Validation;

public static class ManufacturerValidationExtensions
{
    public static Dictionary<string, string[]> Validate(
        this CreateManufacturerRequest request)
    {
        var errors = ValidateFields(
            request.ManufacturerName, request.Code, request.Website, request.Email, request.PhoneNumber, request.Models);
        ValidateTabs(errors, request.Country, request.Status, request.LogoUrl, request.BadgeColor, request.Address, request.Support, request.DefaultSettings);
        return request.CheckScreen(errors);
    }

    public static Dictionary<string, string[]> Validate(
        this UpdateManufacturerRequest request)
    {
        var errors = ValidateFields(
            request.ManufacturerName, request.Code, request.Website, request.Email, request.PhoneNumber, request.Models);
        ValidateTabs(errors, request.Country, request.Status, request.LogoUrl, request.BadgeColor, request.Address, request.Support, request.DefaultSettings);
        return request.CheckScreen(errors);
    }

    public static Dictionary<string, string[]> Validate(
        this DuplicateManufacturerRequest request)
    {
        var errors = new Dictionary<string, string[]>();

        if (request.ManufacturerName?.Trim().Length > AssetMasterSectionValidation.NameMaxLength)
        {
            errors["ManufacturerName"] = [$"Manufacturer name cannot be longer than {AssetMasterSectionValidation.NameMaxLength} characters"];
        }

        if (request.Code?.Trim().Length > AssetMasterSectionValidation.CodeMaxLength)
        {
            errors["Code"] = [$"Code cannot be longer than {AssetMasterSectionValidation.CodeMaxLength} characters"];
        }

        return errors;
    }

    private static void ValidateTabs(
        Dictionary<string, string[]> errors,
        string? country,
        string? status,
        string? logoUrl,
        string? badgeColor,
        ManufacturerAddressDto? address,
        ManufacturerSupportDto? support,
        ManufacturerDefaultSettingsDto? defaults)
    {
        // The form marks Country as required.
        if (string.IsNullOrWhiteSpace(country))
        {
            errors["Country"] = ["Country is required"];
        }

        AssetMasterSectionValidation.Status(errors, status);
        AssetMasterSectionValidation.Image(errors, "LogoUrl", logoUrl);
        AssetMasterSectionValidation.HexColor(errors, "BadgeColor", badgeColor, "Badge colour");

        if (address is not null)
        {
            AssetMasterSectionValidation.Phone(errors, "Address.AlternatePhone", address.AlternatePhone);
        }

        if (support is not null)
        {
            AssetMasterSectionValidation.Email(errors, "Support.SupportEmail", support.SupportEmail, "Support email");
            AssetMasterSectionValidation.Phone(errors, "Support.SupportPhone", support.SupportPhone);
            AssetMasterSectionValidation.Url(errors, "Support.SupportPortalUrl", support.SupportPortalUrl, "Support portal");
            AssetMasterSectionValidation.Range(errors, "Support.DefaultWarrantyMonths", support.DefaultWarrantyMonths, 0, 600, "Default warranty (months)");
            AssetMasterSectionValidation.Range(errors, "Support.ServiceResponseHours", support.ServiceResponseHours, 0, 8760, "Service response time (hours)");
        }

        if (defaults is not null)
        {
            if ((defaults.AssetTypes ?? []).Any(type => type is null || string.IsNullOrWhiteSpace(type.Id)))
            {
                errors["DefaultSettings.AssetTypes"] = ["Every asset type needs an asset type id"];
            }

            if (!string.IsNullOrWhiteSpace(defaults.DefaultCurrency) && defaults.DefaultCurrency.Trim().Length != 3)
            {
                errors["DefaultSettings.DefaultCurrency"] = ["Currency must be a 3-letter code such as USD or INR"];
            }

            AssetMasterSectionValidation.Range(errors, "DefaultSettings.DefaultLeadTimeDays", defaults.DefaultLeadTimeDays, 0, 3650, "Lead time (days)");
        }
    }

    public static Dictionary<string, string[]> Validate(
        this UpdateManufacturerStatusRequest request)
    {
        var errors = new Dictionary<string, string[]>();

        AssetMasterSectionValidation.Status(errors, request.Status, required: true);

        return errors;
    }

    private static Dictionary<string, string[]> ValidateFields(
        string? manufacturerName,
        string? code,
        string? website,
        string? email,
        string? phoneNumber,
        List<MasterDataReferenceDto>? models)
    {
        var errors = new Dictionary<string, string[]>();

        if (string.IsNullOrWhiteSpace(manufacturerName))
        {
            errors["ManufacturerName"] =
                ["ManufacturerName is required"];
        }

        if (string.IsNullOrWhiteSpace(code))
        {
            errors["Code"] =
                ["Code is required"];
        }

        if (!string.IsNullOrWhiteSpace(website)
            && !(Uri.TryCreate(website.Trim(), UriKind.Absolute, out var uri)
                && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)))
        {
            errors["Website"] =
                ["Website must be a full http:// or https:// address"];
        }

        ContactValidation.ValidateEmailAndPhone(errors, email, phoneNumber);

        // Models are asset models in this service, so they are picked by id.
        if (models is not null)
        {
            if (models.Any(x => x is null || string.IsNullOrWhiteSpace(x.Id)))
            {
                errors["Models"] =
                    ["Every entry in Models needs an asset model id"];
            }
            else if (models.GroupBy(x => x.Id!.Trim()).Any(x => x.Count() > 1))
            {
                errors["Models"] =
                    ["Models contains duplicate entries"];
            }
        }

        return errors;
    }
}
