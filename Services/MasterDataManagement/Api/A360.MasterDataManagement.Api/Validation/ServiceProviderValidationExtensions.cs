using A360.MasterDataManagement.Api.Contracts;

namespace A360.MasterDataManagement.Api.Validation;

public static class ServiceProviderValidationExtensions
{
    private const int MaxListItems = 200;

    public static Dictionary<string, string[]> Validate(
        this CreateServiceProviderRequest request)
    {
        return request.CheckScreen(ValidateFields(
            request.ServiceProviderName, request.Code, request.Website, request.PrimaryContact, request.ServiceType, request.Email,
            request.Country, request.Phone, request.Description, request.Status, request.Logo, request.BadgeColor, request.Rating,
            request.Capabilities, request.Address, request.Contacts, request.Compliance, request.Documents, request.Settings));
    }

    public static Dictionary<string, string[]> Validate(
        this UpdateServiceProviderRequest request)
    {
        return request.CheckScreen(ValidateFields(
            request.ServiceProviderName, request.Code, request.Website, request.PrimaryContact, request.ServiceType, request.Email,
            request.Country, request.Phone, request.Description, request.Status, request.Logo, request.BadgeColor, request.Rating,
            request.Capabilities, request.Address, request.Contacts, request.Compliance, request.Documents, request.Settings));
    }

    public static Dictionary<string, string[]> Validate(
        this UpdateServiceProviderStatusRequest request)
    {
        var errors = new Dictionary<string, string[]>();
        AssetMasterSectionValidation.Status(errors, request.Status, required: true);
        return errors;
    }

    private static Dictionary<string, string[]> ValidateFields(
        string? name,
        string? code,
        string? website,
        string? primaryContact,
        string? serviceType,
        string? email,
        string? country,
        string? phone,
        string? description,
        string? status,
        string? logo,
        string? badgeColor,
        double? rating,
        ServiceProviderCapabilitiesDto? capabilities,
        VendorAddressDto? address,
        List<VendorContactDto>? contacts,
        ServiceProviderComplianceDto? compliance,
        List<VendorDocumentDto>? documents,
        ServiceProviderSettingsDto? settings)
    {
        var errors = new Dictionary<string, string[]>();

        // Basic Information
        AssetMasterSectionValidation.Required(errors, "ServiceProviderName", name, "Service provider name", AssetMasterSectionValidation.NameMaxLength);
        AssetMasterSectionValidation.Required(errors, "Code", code, "Code", AssetMasterSectionValidation.CodeMaxLength);
        AssetMasterSectionValidation.Required(errors, "ServiceType", serviceType, "Service type", 100);
        AssetMasterSectionValidation.Required(errors, "Country", country, "Country", 100);
        VendorValidation.Basics(errors, website, logo, "Logo", badgeColor, primaryContact, email, phone, rating);
        AssetMasterSectionValidation.Description(errors, description);
        AssetMasterSectionValidation.Status(errors, status);

        // Services & Capabilities
        if (capabilities is not null)
        {
            ReferenceList(errors, "Capabilities.Skills", capabilities.Skills, "skill");
            ReferenceList(errors, "Capabilities.AssetTypes", capabilities.AssetTypes, "asset type");
            ReferenceList(errors, "Capabilities.ServiceSites", capabilities.ServiceSites, "site");

            if (capabilities.AdditionalServiceTypes?.Count > MaxListItems || capabilities.ServiceAreas?.Count > MaxListItems)
            {
                errors["Capabilities"] = [$"At most {MaxListItems} service types and {MaxListItems} service areas"];
            }

            if (!string.IsNullOrWhiteSpace(capabilities.Availability)
                && PeopleOptions.Match(ServiceProviderChoices.Availability, capabilities.Availability) is null)
            {
                errors["Capabilities.Availability"] = [$"Availability must be one of: {string.Join(", ", ServiceProviderChoices.Availability)}"];
            }

            if (capabilities.TechnicianCount is < 0 or > 100000)
            {
                errors["Capabilities.TechnicianCount"] = ["Technician count must be between 0 and 100000"];
            }

            AssetMasterSectionValidation.Range(errors, "Capabilities.ResponseTimeHours", capabilities.ResponseTimeHours, 0, 720, "Response time");
        }

        // Address & Contact
        VendorValidation.Address(errors, address);
        VendorValidation.Contacts(errors, contacts);

        // Qualification & Compliance
        if (compliance is not null)
        {
            PeopleValidation.MaxLength(errors, "Compliance.TaxNumber", compliance.TaxNumber, "Tax number", 50);
            PeopleValidation.MaxLength(errors, "Compliance.RegistrationNumber", compliance.RegistrationNumber, "Registration number", 50);
            PeopleValidation.MaxLength(errors, "Compliance.InsuranceProvider", compliance.InsuranceProvider, "Insurance provider", 150);
            PeopleValidation.MaxLength(errors, "Compliance.InsurancePolicyNumber", compliance.InsurancePolicyNumber, "Policy number", 100);

            if (compliance.InsuranceCoverAmount is < 0)
            {
                errors["Compliance.InsuranceCoverAmount"] = ["Insurance cover cannot be negative"];
            }

            // Certificates are checked the same way as a person's (Certifications[i].…), under Compliance.
            var certificateErrors = new Dictionary<string, string[]>();
            PeopleValidation.Certifications(certificateErrors, compliance.Certifications);

            foreach (var (field, messages) in certificateErrors)
            {
                errors[$"Compliance.{field}"] = messages;
            }
        }

        // Documents
        VendorValidation.Documents(errors, documents);

        // Settings
        if (settings is not null)
        {
            VendorValidation.ApprovalStatus(errors, settings.ApprovalStatus);
            VendorValidation.ReminderDays(errors, "Settings.DocumentExpiryReminderDays", settings.DocumentExpiryReminderDays, "Expiry reminder");
            PeopleValidation.MaxLength(errors, "Settings.PaymentTerms", settings.PaymentTerms, "Payment terms", 50);
            PeopleValidation.MaxLength(errors, "Settings.Notes", settings.Notes, "Notes", 2000);

            if (!string.IsNullOrWhiteSpace(settings.Currency) && settings.Currency.Trim().Length != 3)
            {
                errors["Settings.Currency"] = ["Currency must be a 3-letter code such as INR"];
            }

            if (settings.HourlyRate is < 0)
            {
                errors["Settings.HourlyRate"] = ["Hourly rate cannot be negative"];
            }

            if (settings.CallOutCharge is < 0)
            {
                errors["Settings.CallOutCharge"] = ["Call-out charge cannot be negative"];
            }
        }

        return errors;
    }

    private static void ReferenceList(Dictionary<string, string[]> errors, string field, List<MasterDataReferenceDto>? list, string label)
    {
        if (list is null)
        {
            return;
        }

        if (list.Count > MaxListItems)
        {
            errors[field] = [$"At most {MaxListItems} entries"];
        }
        else if (list.Any(entry => entry is null || string.IsNullOrWhiteSpace(entry.Id)))
        {
            errors[field] = [$"Every {label} must be picked from the list (it needs an id)"];
        }
    }
}
