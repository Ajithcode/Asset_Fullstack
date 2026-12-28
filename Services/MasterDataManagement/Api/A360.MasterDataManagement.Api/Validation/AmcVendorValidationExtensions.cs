using A360.MasterDataManagement.Api.Contracts;

namespace A360.MasterDataManagement.Api.Validation;

public static class AmcVendorValidationExtensions
{
    private const int MaxListItems = 1000;

    public static Dictionary<string, string[]> Validate(
        this CreateAmcVendorRequest request)
    {
        return request.CheckScreen(ValidateFields(
            request.AmcVendorName, request.Code, request.StartDate, request.EndDate, request.PrimaryContact, request.AssetType,
            request.Email, request.ContractType, request.Status, request.Phone, request.Website, request.Logo, request.BadgeColor,
            request.ContractDetails, request.AssetCoverage, request.ServiceLevel, request.Address, request.Contacts,
            request.Documents, request.Settings));
    }

    public static Dictionary<string, string[]> Validate(
        this UpdateAmcVendorRequest request)
    {
        return request.CheckScreen(ValidateFields(
            request.AmcVendorName, request.Code, request.StartDate, request.EndDate, request.PrimaryContact, request.AssetType,
            request.Email, request.ContractType, request.Status, request.Phone, request.Website, request.Logo, request.BadgeColor,
            request.ContractDetails, request.AssetCoverage, request.ServiceLevel, request.Address, request.Contacts,
            request.Documents, request.Settings));
    }

    public static Dictionary<string, string[]> Validate(
        this UpdateAmcVendorStatusRequest request)
    {
        var errors = new Dictionary<string, string[]>();
        AssetMasterSectionValidation.Status(errors, request.Status, required: true);
        return errors;
    }

    private static Dictionary<string, string[]> ValidateFields(
        string? name,
        string? code,
        DateOnly? startDate,
        DateOnly? endDate,
        string? primaryContact,
        MasterDataReferenceDto? assetType,
        string? email,
        string? contractType,
        string? status,
        string? phone,
        string? website,
        string? logo,
        string? badgeColor,
        AmcContractDetailsDto? contractDetails,
        AmcAssetCoverageDto? assetCoverage,
        AmcServiceLevelDto? serviceLevel,
        VendorAddressDto? address,
        List<VendorContactDto>? contacts,
        List<VendorDocumentDto>? documents,
        AmcVendorSettingsDto? settings)
    {
        var errors = new Dictionary<string, string[]>();

        // Basic Information
        AssetMasterSectionValidation.Required(errors, "AmcVendorName", name, "AMC vendor name", AssetMasterSectionValidation.NameMaxLength);
        AssetMasterSectionValidation.Required(errors, "Code", code, "Code", AssetMasterSectionValidation.CodeMaxLength);
        AssetMasterSectionValidation.Reference(errors, "AssetType", assetType, "Asset type", required: true);
        AssetMasterSectionValidation.Required(errors, "ContractType", contractType, "Contract type", 100);
        VendorValidation.Basics(errors, website, logo, "Logo", badgeColor, primaryContact, email, phone, rating: null);
        AssetMasterSectionValidation.Status(errors, status);

        if (startDate is null)
        {
            errors["StartDate"] = ["Start date is required (yyyy-MM-dd)"];
        }

        if (endDate is null)
        {
            errors["EndDate"] = ["End date is required (yyyy-MM-dd)"];
        }
        else if (startDate is not null && endDate < startDate)
        {
            errors["EndDate"] = ["End date cannot be before the start date"];
        }
        else if (startDate is not null && endDate > startDate.Value.AddYears(10))
        {
            errors["EndDate"] = ["A contract can run for at most 10 years"];
        }

        // Contract Details
        if (contractDetails is not null)
        {
            PeopleValidation.MaxLength(errors, "ContractDetails.ContractNumber", contractDetails.ContractNumber, "Contract number", 100);
            PeopleValidation.MaxLength(errors, "ContractDetails.PaymentTerms", contractDetails.PaymentTerms, "Payment terms", 50);
            PeopleValidation.MaxLength(errors, "ContractDetails.ScopeOfWork", contractDetails.ScopeOfWork, "Scope of work", 4000);
            PeopleValidation.MaxLength(errors, "ContractDetails.Exclusions", contractDetails.Exclusions, "Exclusions", 4000);

            if (contractDetails.ContractValue is < 0)
            {
                errors["ContractDetails.ContractValue"] = ["Contract value cannot be negative"];
            }

            if (!string.IsNullOrWhiteSpace(contractDetails.Currency) && contractDetails.Currency.Trim().Length != 3)
            {
                errors["ContractDetails.Currency"] = ["Currency must be a 3-letter code such as INR"];
            }

            if (!string.IsNullOrWhiteSpace(contractDetails.BillingFrequency)
                && PeopleOptions.Match(AmcVendorChoices.BillingFrequencies, contractDetails.BillingFrequency) is null)
            {
                errors["ContractDetails.BillingFrequency"] =
                    [$"Billing frequency must be one of: {string.Join(", ", AmcVendorChoices.BillingFrequencies)}"];
            }

            if (contractDetails.PreventiveVisitsPerYear is < 0 or > 365)
            {
                errors["ContractDetails.PreventiveVisitsPerYear"] = ["Preventive visits must be between 0 and 365 a year"];
            }

            if (contractDetails.RenewalNoticeDays is < 0 or > 365)
            {
                errors["ContractDetails.RenewalNoticeDays"] = ["Renewal notice must be between 0 and 365 days"];
            }
        }

        // Asset Coverage: asset types and sites are records in this service; assets come from the Asset service.
        if (assetCoverage is not null)
        {
            PickedList(errors, "AssetCoverage.AdditionalAssetTypes", assetCoverage.AdditionalAssetTypes, "asset type", idRequired: true);
            PickedList(errors, "AssetCoverage.Sites", assetCoverage.Sites, "site", idRequired: true);
            PickedList(errors, "AssetCoverage.Assets", assetCoverage.Assets, "asset", idRequired: false);
        }

        // Service Level (SLA)
        if (serviceLevel is not null)
        {
            if (!string.IsNullOrWhiteSpace(serviceLevel.SupportHours)
                && PeopleOptions.Match(AmcVendorChoices.SupportHours, serviceLevel.SupportHours) is null)
            {
                errors["ServiceLevel.SupportHours"] = [$"Support hours must be one of: {string.Join(", ", AmcVendorChoices.SupportHours)}"];
            }

            AssetMasterSectionValidation.Range(errors, "ServiceLevel.ResponseTimeHours", serviceLevel.ResponseTimeHours, 0, 720, "Response time");
            AssetMasterSectionValidation.Range(errors, "ServiceLevel.ResolutionTimeHours", serviceLevel.ResolutionTimeHours, 0, 2160, "Resolution time");
            AssetMasterSectionValidation.Range(errors, "ServiceLevel.UptimeCommitmentPercent", serviceLevel.UptimeCommitmentPercent, 0, 100, "Uptime commitment");

            if (serviceLevel.ResponseTimeHours is { } response && serviceLevel.ResolutionTimeHours is { } resolution && resolution < response)
            {
                errors["ServiceLevel.ResolutionTimeHours"] = ["Resolution time cannot be shorter than the response time"];
            }

            PeopleValidation.MaxLength(errors, "ServiceLevel.PenaltyTerms", serviceLevel.PenaltyTerms, "Penalty terms", 2000);
            PeopleValidation.MaxLength(errors, "ServiceLevel.EscalationContactName", serviceLevel.EscalationContactName, "Escalation contact", 150);
            AssetMasterSectionValidation.Phone(errors, "ServiceLevel.EscalationContactPhone", serviceLevel.EscalationContactPhone);
            AssetMasterSectionValidation.Email(errors, "ServiceLevel.EscalationContactEmail", serviceLevel.EscalationContactEmail, "Escalation email");
        }

        // Address & Contact, Documents
        VendorValidation.Address(errors, address);
        VendorValidation.Contacts(errors, contacts);
        VendorValidation.Documents(errors, documents);

        // Settings
        if (settings is not null)
        {
            VendorValidation.ReminderDays(errors, "Settings.ContractExpiryReminderDays", settings.ContractExpiryReminderDays, "Contract expiry reminder");
            VendorValidation.ReminderDays(errors, "Settings.DocumentExpiryReminderDays", settings.DocumentExpiryReminderDays, "Document expiry reminder");
            VendorValidation.ReminderDays(errors, "Settings.NotifyBeforeVisitDays", settings.NotifyBeforeVisitDays, "Visit reminder");
            PeopleValidation.MaxLength(errors, "Settings.Notes", settings.Notes, "Notes", 2000);
        }

        return errors;
    }

    private static void PickedList(Dictionary<string, string[]> errors, string field, List<MasterDataReferenceDto>? list, string label, bool idRequired)
    {
        if (list is null)
        {
            return;
        }

        if (list.Count > MaxListItems)
        {
            errors[field] = [$"At most {MaxListItems} entries"];
        }
        else if (idRequired && list.Any(entry => entry is null || string.IsNullOrWhiteSpace(entry.Id)))
        {
            errors[field] = [$"Every {label} must be picked from the list (it needs an id)"];
        }
        else if (list.Any(entry => entry is null || (string.IsNullOrWhiteSpace(entry.Id) && string.IsNullOrWhiteSpace(entry.Name))))
        {
            errors[field] = [$"Every {label} needs an id or a name"];
        }
    }
}
