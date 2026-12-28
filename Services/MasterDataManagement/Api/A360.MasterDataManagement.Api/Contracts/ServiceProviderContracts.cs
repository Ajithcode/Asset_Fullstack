using A360.MasterDataManagement.Domain.ValueObjects;
using ServiceProviderEntity = A360.MasterDataManagement.Domain.Entities.ServiceProvider;

namespace A360.MasterDataManagement.Api.Contracts;

public static class ServiceProviderChoices
{
    // Suggestions for the Service Type dropdown; other types are accepted as typed.
    public static readonly string[] ServiceTypes =
    [
        "Maintenance", "Facilities Management", "Installation", "Inspection", "Calibration", "Testing & Commissioning",
        "Repair", "Pest Control", "Cleaning", "Security", "IT Services", "Logistics"
    ];

    public static readonly string[] Availability = ["24x7", "Business Hours", "Extended Hours"];
}

// ---- Tabs ----

public sealed record ServiceProviderCapabilitiesDto(
    List<string>? AdditionalServiceTypes,
    List<MasterDataReferenceDto>? Skills,
    List<MasterDataReferenceDto>? AssetTypes,
    List<MasterDataReferenceDto>? ServiceSites,
    List<string>? ServiceAreas,
    int? TechnicianCount,
    string? Availability,
    bool EmergencySupport,
    double? ResponseTimeHours)
{
    public ServiceProviderCapabilities ToEntity(string? mainServiceType)
    {
        return new ServiceProviderCapabilities
        {
            AdditionalServiceTypes = AssetMasterText.CleanOptions(AdditionalServiceTypes)
                .Select(type => PeopleOptions.Match(ServiceProviderChoices.ServiceTypes, type) ?? type)
                .Where(type => !string.Equals(type, mainServiceType, StringComparison.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList(),
            Skills = PeopleContractText.References(Skills),
            AssetTypes = PeopleContractText.References(AssetTypes),
            ServiceSites = PeopleContractText.References(ServiceSites),
            ServiceAreas = AssetMasterText.CleanOptions(ServiceAreas),
            TechnicianCount = TechnicianCount,
            Availability = PeopleOptions.Match(ServiceProviderChoices.Availability, Availability),
            EmergencySupport = EmergencySupport,
            ResponseTimeHours = ResponseTimeHours
        };
    }

    public static ServiceProviderCapabilitiesDto? FromEntity(ServiceProviderCapabilities? entity)
    {
        return entity is null
            ? null
            : new ServiceProviderCapabilitiesDto(
                entity.AdditionalServiceTypes,
                PeopleContractText.ReferenceDtos(entity.Skills),
                PeopleContractText.ReferenceDtos(entity.AssetTypes),
                PeopleContractText.ReferenceDtos(entity.ServiceSites),
                entity.ServiceAreas,
                entity.TechnicianCount,
                entity.Availability,
                entity.EmergencySupport,
                entity.ResponseTimeHours);
    }
}

public sealed record ServiceProviderComplianceDto(
    string? TaxNumber,
    string? RegistrationNumber,
    List<PersonCertificationDto>? Certifications,
    string? InsuranceProvider,
    string? InsurancePolicyNumber,
    decimal? InsuranceCoverAmount,
    DateTime? InsuranceExpiryDate,
    bool HseApproved,
    bool BackgroundVerified)
{
    public ServiceProviderCompliance ToEntity(ServiceProviderCompliance? existing)
    {
        return new ServiceProviderCompliance
        {
            TaxNumber = AssetMasterText.TrimOrNull(TaxNumber),
            RegistrationNumber = AssetMasterText.TrimOrNull(RegistrationNumber),
            Certifications = PersonCertificationDto.ToEntities(Certifications, existing?.Certifications),
            InsuranceProvider = AssetMasterText.TrimOrNull(InsuranceProvider),
            InsurancePolicyNumber = AssetMasterText.TrimOrNull(InsurancePolicyNumber),
            InsuranceCoverAmount = InsuranceCoverAmount,
            InsuranceExpiryDate = InsuranceExpiryDate?.Date,
            HseApproved = HseApproved,
            BackgroundVerified = BackgroundVerified
        };
    }

    public static ServiceProviderComplianceDto? FromEntity(ServiceProviderCompliance? entity)
    {
        return entity is null
            ? null
            : new ServiceProviderComplianceDto(
                entity.TaxNumber,
                entity.RegistrationNumber,
                PersonCertificationDto.FromEntities(entity.Certifications),
                entity.InsuranceProvider,
                entity.InsurancePolicyNumber,
                entity.InsuranceCoverAmount,
                entity.InsuranceExpiryDate,
                entity.HseApproved,
                entity.BackgroundVerified);
    }
}

public sealed record ServiceProviderSettingsDto(
    string? ApprovalStatus,
    bool IsPreferred,
    string? Currency,
    string? PaymentTerms,
    decimal? HourlyRate,
    decimal? CallOutCharge,
    bool? RequiresPurchaseOrder,
    bool? AvailableForWorkOrders,
    int? DocumentExpiryReminderDays,
    string? Notes)
{
    public static readonly ServiceProviderSettingsDto Defaults =
        new("Approved", false, null, null, null, null, true, true, VendorOptions.DefaultExpiryReminderDays, null);

    public ServiceProviderSettings ToEntity()
    {
        return new ServiceProviderSettings
        {
            ApprovalStatus = PeopleOptions.Match(VendorOptions.ApprovalStatuses, ApprovalStatus) ?? "Approved",
            IsPreferred = IsPreferred,
            Currency = AssetMasterText.TrimOrNull(Currency)?.ToUpperInvariant(),
            PaymentTerms = PeopleOptions.Match(VendorOptions.PaymentTerms, PaymentTerms) ?? AssetMasterText.TrimOrNull(PaymentTerms),
            HourlyRate = HourlyRate,
            CallOutCharge = CallOutCharge,
            RequiresPurchaseOrder = RequiresPurchaseOrder ?? true,
            AvailableForWorkOrders = AvailableForWorkOrders ?? true,
            DocumentExpiryReminderDays = DocumentExpiryReminderDays,
            Notes = AssetMasterText.TrimOrNull(Notes)
        };
    }

    public static ServiceProviderSettingsDto? FromEntity(ServiceProviderSettings? entity)
    {
        return entity is null
            ? null
            : new ServiceProviderSettingsDto(entity.ApprovalStatus, entity.IsPreferred, entity.Currency, entity.PaymentTerms,
                entity.HourlyRate, entity.CallOutCharge, entity.RequiresPurchaseOrder, entity.AvailableForWorkOrders,
                entity.DocumentExpiryReminderDays, entity.Notes);
    }
}

// ---- Requests ----

/// <summary>On update, a tab left out (null) is kept as it is; send an empty list to clear a list.</summary>
public sealed record CreateServiceProviderRequest(
    string? ServiceProviderName,
    string? Code,
    string? Website,
    string? PrimaryContact,
    string? ServiceType,
    string? Email,
    string? Country,
    string? Phone,
    string? Description,
    string? Status,
    string? Logo,
    string? BadgeColor,
    double? Rating,
    ServiceProviderCapabilitiesDto? Capabilities,
    VendorAddressDto? Address,
    List<VendorContactDto>? Contacts,
    ServiceProviderComplianceDto? Compliance,
    List<VendorDocumentDto>? Documents,
    ServiceProviderSettingsDto? Settings,
    string? CreatedBy,
    string? ClientId,
    string? TenantId) : ServiceProviderScreenFields
{
    public ServiceProviderEntity ToEntity()
    {
        var provider = new ServiceProviderEntity
        {
            CreatedBy = CreatedBy,
            ClientId = ClientId,
            TenantId = TenantId,
            Status = string.IsNullOrWhiteSpace(Status) ? MasterDataStatuses.Active : PeopleContractText.ActiveInactive(Status),
            CreatedAt = DateTime.UtcNow,
            IsDeleted = false
        };

        ServiceProviderFields.ApplyBasic(provider, ServiceProviderName, Code, Website, PrimaryContact, ServiceType, Email, Country,
            Phone, Description, Logo, BadgeColor, Rating);
        provider.Capabilities = Capabilities?.ToEntity(provider.ServiceType);
        provider.Address = Address?.ToEntity();
        provider.Contacts = VendorContactDto.ToEntities(Contacts);
        provider.Compliance = Compliance?.ToEntity(null);
        provider.Documents = VendorDocumentDto.ToEntities(Documents);
        provider.Settings = (Settings ?? ServiceProviderSettingsDto.Defaults).ToEntity();

        Apply(provider);

        return provider;
    }
}

public sealed record UpdateServiceProviderRequest(
    string? ServiceProviderName,
    string? Code,
    string? Website,
    string? PrimaryContact,
    string? ServiceType,
    string? Email,
    string? Country,
    string? Phone,
    string? Description,
    string? Status,
    string? Logo,
    string? BadgeColor,
    double? Rating,
    ServiceProviderCapabilitiesDto? Capabilities,
    VendorAddressDto? Address,
    List<VendorContactDto>? Contacts,
    ServiceProviderComplianceDto? Compliance,
    List<VendorDocumentDto>? Documents,
    ServiceProviderSettingsDto? Settings,
    string? UpdatedBy) : ServiceProviderScreenFields
{
    public void ApplyTo(ServiceProviderEntity provider)
    {
        ServiceProviderFields.ApplyBasic(provider, ServiceProviderName, Code, Website, PrimaryContact, ServiceType, Email, Country,
            Phone, Description, Logo, BadgeColor, Rating ?? provider.Rating);

        if (Capabilities is not null)
        {
            provider.Capabilities = Capabilities.ToEntity(provider.ServiceType);
        }

        if (Address is not null)
        {
            provider.Address = Address.ToEntity(provider.Address);
        }

        if (Contacts is not null)
        {
            provider.Contacts = VendorContactDto.ToEntities(Contacts, provider.Contacts);
        }

        if (Compliance is not null)
        {
            provider.Compliance = Compliance.ToEntity(provider.Compliance);
        }

        if (Documents is not null)
        {
            provider.Documents = VendorDocumentDto.ToEntities(Documents, provider.Documents);
        }

        if (Settings is not null)
        {
            provider.Settings = Settings.ToEntity();
        }

        provider.UpdatedBy = UpdatedBy;
        provider.UpdatedAt = DateTime.UtcNow;

        if (!string.IsNullOrWhiteSpace(Status))
        {
            provider.Status = PeopleContractText.ActiveInactive(Status);
        }

        Apply(provider);
    }
}

internal static class ServiceProviderFields
{
    public static void ApplyBasic(
        ServiceProviderEntity provider,
        string? name,
        string? code,
        string? website,
        string? primaryContact,
        string? serviceType,
        string? email,
        string? country,
        string? phone,
        string? description,
        string? logo,
        string? badgeColor,
        double? rating)
    {
        provider.ServiceProviderName = name!.Trim();
        provider.Code = code!.Trim();
        provider.Website = AssetMasterText.TrimOrNull(website);
        provider.PrimaryContact = AssetMasterText.TrimOrNull(primaryContact);
        provider.ServiceType = PeopleOptions.Match(ServiceProviderChoices.ServiceTypes, serviceType) ?? AssetMasterText.TrimOrNull(serviceType);
        provider.Email = AssetMasterText.TrimOrNull(email);
        provider.Country = AssetMasterText.TrimOrNull(country);
        provider.Phone = AssetMasterText.TrimOrNull(phone);
        provider.Description = AssetMasterText.TrimOrNull(description);
        provider.Logo = AssetMasterText.TrimOrNull(logo);
        provider.BadgeColor = AssetMasterText.TrimOrNull(badgeColor)?.ToUpperInvariant();
        provider.Rating = rating is { } value ? Math.Round(value, 1) : null;
    }
}

public sealed record UpdateServiceProviderStatusRequest(
    string? Status,
    string? UpdatedBy);

public sealed record NextServiceProviderCodeResponse(string Code);

/// <summary>Dropdown choices; CountriesInUse / ServiceTypesInUse feed the list filters.</summary>
public sealed record ServiceProviderOptionsResponse(
    string[] ServiceTypes,
    string[] Availability,
    string[] PaymentTerms,
    string[] DocumentTypes,
    string[] ApprovalStatuses,
    string[] BadgeColors,
    string[] Statuses,
    IReadOnlyCollection<string> CountriesInUse,
    IReadOnlyCollection<string> ServiceTypesInUse);

// ---- Responses ----

/// <summary>ExpiringDocuments counts documents and certifications that are expired or expiring soon.</summary>
public sealed record ServiceProviderResponse(
    string Id,
    string ServiceProviderName,
    string Code,
    string? Website,
    string? PrimaryContact,
    string? ServiceType,
    string? Email,
    string? Country,
    string? Phone,
    string? Description,
    string? Logo,
    string? BadgeColor,
    double? Rating,
    ServiceProviderCapabilitiesDto? Capabilities,
    VendorAddressDto? Address,
    List<VendorContactDto> Contacts,
    ServiceProviderComplianceDto? Compliance,
    List<VendorDocumentDto> Documents,
    int ExpiringDocuments,
    ServiceProviderSettingsDto? Settings,
    string? CreatedBy,
    DateTime? CreatedAt,
    string? UpdatedBy,
    DateTime? UpdatedAt,
    string? ClientId,
    string? TenantId,
    string? Status,
    bool IsDeleted) : ServiceProviderScreenFields
{
    public static ServiceProviderResponse FromEntity(ServiceProviderEntity provider)
    {
        var reminderDays = provider.Settings?.DocumentExpiryReminderDays ?? VendorOptions.DefaultExpiryReminderDays;
        var documents = VendorDocumentDto.FromEntities(provider.Documents, reminderDays);
        var soon = DateTime.UtcNow.Date.AddDays(reminderDays);
        var expiringCertificates = (provider.Compliance?.Certifications ?? [])
            .Count(certification => certification.ExpiryDate is { } expiry && expiry.Date <= soon);
        var insuranceExpiring = provider.Compliance?.InsuranceExpiryDate is { } insurance && insurance.Date <= soon ? 1 : 0;

        var response = new ServiceProviderResponse(
            provider.Id ?? string.Empty,
            provider.ServiceProviderName ?? string.Empty,
            provider.Code ?? string.Empty,
            provider.Website,
            provider.PrimaryContact,
            provider.ServiceType,
            provider.Email,
            provider.Country,
            provider.Phone,
            provider.Description,
            provider.Logo,
            provider.BadgeColor,
            provider.Rating,
            ServiceProviderCapabilitiesDto.FromEntity(provider.Capabilities),
            VendorAddressDto.FromEntity(provider.Address),
            VendorContactDto.FromEntities(provider.Contacts),
            ServiceProviderComplianceDto.FromEntity(provider.Compliance),
            documents,
            documents.Count(document => document.ExpiryState is "Expired" or "Expiring Soon") + expiringCertificates + insuranceExpiring,
            ServiceProviderSettingsDto.FromEntity(provider.Settings),
            provider.CreatedBy,
            provider.CreatedAt,
            provider.UpdatedBy,
            provider.UpdatedAt,
            provider.ClientId,
            provider.TenantId,
            provider.Status,
            provider.IsDeleted
        );

        response.Fill(provider);

        return response;
    }
}
