using A360.MasterDataManagement.Domain.ValueObjects;
using AmcVendorEntity = A360.MasterDataManagement.Domain.Entities.AmcVendor;

namespace A360.MasterDataManagement.Api.Contracts;

public static class AmcVendorChoices
{
    public static readonly string[] ContractTypes =
    [
        "Comprehensive AMC", "Non-Comprehensive AMC", "Preventive Maintenance", "Support & Maintenance",
        "On-call Support", "Warranty Extension"
    ];

    public static readonly string[] BillingFrequencies = ["Monthly", "Quarterly", "Half-yearly", "Yearly", "One-Time", "Upfront"];

    public static readonly string[] SupportHours = ["24x7", "Business Hours", "Extended Hours"];

    public const string Upcoming = "Upcoming";
    public const string Active = "Active";
    public const string ExpiringSoon = "Expiring Soon";
    public const string Ended = "Ended";

    /// <summary>Upcoming, Active, Expiring Soon (within the reminder window) or Ended, as of today.</summary>
    public static string ContractState(DateOnly start, DateOnly end, int reminderDays)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        return today < start ? Upcoming
            : today > end ? Ended
            : end <= today.AddDays(reminderDays) ? ExpiringSoon
            : Active;
    }

    /// <summary>Whole months in the contract, both days included (22-Feb-2024 to 21-Feb-2027 is 36).</summary>
    public static int DurationMonths(DateOnly start, DateOnly end)
    {
        var dayAfterEnd = end.AddDays(1);
        var months = (dayAfterEnd.Year - start.Year) * 12 + dayAfterEnd.Month - start.Month;
        return dayAfterEnd.Day < start.Day ? months - 1 : months;
    }
}

// ---- Tabs ----

public sealed record AmcContractDetailsDto(
    string? ContractNumber,
    decimal? ContractValue,
    string? Currency,
    string? BillingFrequency,
    string? PaymentTerms,
    int? PreventiveVisitsPerYear,
    bool IncludesSpareParts,
    bool? IncludesLabour,
    bool AutoRenew,
    int? RenewalNoticeDays,
    string? ScopeOfWork,
    string? Exclusions)
{
    public AmcContractDetails ToEntity()
    {
        return new AmcContractDetails
        {
            ContractNumber = AssetMasterText.TrimOrNull(ContractNumber),
            ContractValue = ContractValue,
            Currency = AssetMasterText.TrimOrNull(Currency)?.ToUpperInvariant(),
            BillingFrequency = PeopleOptions.Match(AmcVendorChoices.BillingFrequencies, BillingFrequency),
            PaymentTerms = PeopleOptions.Match(VendorOptions.PaymentTerms, PaymentTerms) ?? AssetMasterText.TrimOrNull(PaymentTerms),
            PreventiveVisitsPerYear = PreventiveVisitsPerYear,
            IncludesSpareParts = IncludesSpareParts,
            IncludesLabour = IncludesLabour ?? true,
            AutoRenew = AutoRenew,
            RenewalNoticeDays = RenewalNoticeDays,
            ScopeOfWork = AssetMasterText.TrimOrNull(ScopeOfWork),
            Exclusions = AssetMasterText.TrimOrNull(Exclusions)
        };
    }

    public static AmcContractDetailsDto? FromEntity(AmcContractDetails? entity)
    {
        return entity is null
            ? null
            : new AmcContractDetailsDto(entity.ContractNumber, entity.ContractValue, entity.Currency, entity.BillingFrequency,
                entity.PaymentTerms, entity.PreventiveVisitsPerYear, entity.IncludesSpareParts, entity.IncludesLabour,
                entity.AutoRenew, entity.RenewalNoticeDays, entity.ScopeOfWork, entity.Exclusions);
    }
}

/// <summary>Assets are registered assets (Asset service), sent as { id, name } with the asset tag or name.</summary>
public sealed record AmcAssetCoverageDto(
    List<MasterDataReferenceDto>? AdditionalAssetTypes,
    List<MasterDataReferenceDto>? Sites,
    List<MasterDataReferenceDto>? Assets,
    bool? CoverAllOfType)
{
    public AmcAssetCoverage ToEntity()
    {
        return new AmcAssetCoverage
        {
            AdditionalAssetTypes = PeopleContractText.References(AdditionalAssetTypes),
            Sites = PeopleContractText.References(Sites),
            Assets = PeopleContractText.References(Assets),
            CoverAllOfType = CoverAllOfType ?? true
        };
    }

    public static AmcAssetCoverageDto? FromEntity(AmcAssetCoverage? entity)
    {
        return entity is null
            ? null
            : new AmcAssetCoverageDto(
                PeopleContractText.ReferenceDtos(entity.AdditionalAssetTypes),
                PeopleContractText.ReferenceDtos(entity.Sites),
                PeopleContractText.ReferenceDtos(entity.Assets),
                entity.CoverAllOfType);
    }
}

public sealed record AmcServiceLevelDto(
    string? SupportHours,
    double? ResponseTimeHours,
    double? ResolutionTimeHours,
    double? UptimeCommitmentPercent,
    string? PenaltyTerms,
    string? EscalationContactName,
    string? EscalationContactPhone,
    string? EscalationContactEmail)
{
    public AmcServiceLevel ToEntity()
    {
        return new AmcServiceLevel
        {
            SupportHours = PeopleOptions.Match(AmcVendorChoices.SupportHours, SupportHours),
            ResponseTimeHours = ResponseTimeHours,
            ResolutionTimeHours = ResolutionTimeHours,
            UptimeCommitmentPercent = UptimeCommitmentPercent,
            PenaltyTerms = AssetMasterText.TrimOrNull(PenaltyTerms),
            EscalationContactName = AssetMasterText.TrimOrNull(EscalationContactName),
            EscalationContactPhone = AssetMasterText.TrimOrNull(EscalationContactPhone),
            EscalationContactEmail = AssetMasterText.TrimOrNull(EscalationContactEmail)
        };
    }

    public static AmcServiceLevelDto? FromEntity(AmcServiceLevel? entity)
    {
        return entity is null
            ? null
            : new AmcServiceLevelDto(entity.SupportHours, entity.ResponseTimeHours, entity.ResolutionTimeHours,
                entity.UptimeCommitmentPercent, entity.PenaltyTerms, entity.EscalationContactName,
                entity.EscalationContactPhone, entity.EscalationContactEmail);
    }
}

public sealed record AmcVendorSettingsDto(
    bool IsPreferred,
    int? ContractExpiryReminderDays,
    int? DocumentExpiryReminderDays,
    bool AutoCreatePreventiveWorkOrders,
    int? NotifyBeforeVisitDays,
    string? Notes)
{
    public static readonly AmcVendorSettingsDto Defaults =
        new(false, VendorOptions.DefaultExpiryReminderDays, VendorOptions.DefaultExpiryReminderDays, false, null, null);

    public AmcVendorSettings ToEntity()
    {
        return new AmcVendorSettings
        {
            IsPreferred = IsPreferred,
            ContractExpiryReminderDays = ContractExpiryReminderDays,
            DocumentExpiryReminderDays = DocumentExpiryReminderDays,
            AutoCreatePreventiveWorkOrders = AutoCreatePreventiveWorkOrders,
            NotifyBeforeVisitDays = NotifyBeforeVisitDays,
            Notes = AssetMasterText.TrimOrNull(Notes)
        };
    }

    public static AmcVendorSettingsDto? FromEntity(AmcVendorSettings? entity)
    {
        return entity is null
            ? null
            : new AmcVendorSettingsDto(entity.IsPreferred, entity.ContractExpiryReminderDays, entity.DocumentExpiryReminderDays,
                entity.AutoCreatePreventiveWorkOrders, entity.NotifyBeforeVisitDays, entity.Notes);
    }
}

// ---- Requests ----

/// <summary>
/// Dates are sent and returned as "yyyy-MM-dd". On update, a tab left out (null) is kept as it is; send an
/// empty list to clear a list.
/// </summary>
public sealed record CreateAmcVendorRequest(
    string? AmcVendorName,
    string? Code,
    DateOnly? StartDate,
    DateOnly? EndDate,
    string? PrimaryContact,
    MasterDataReferenceDto? AssetType,
    string? Email,
    string? ContractType,
    string? Status,
    string? Phone,
    string? Website,
    string? Logo,
    string? BadgeColor,
    AmcContractDetailsDto? ContractDetails,
    AmcAssetCoverageDto? AssetCoverage,
    AmcServiceLevelDto? ServiceLevel,
    VendorAddressDto? Address,
    List<VendorContactDto>? Contacts,
    List<VendorDocumentDto>? Documents,
    AmcVendorSettingsDto? Settings,
    string? CreatedBy,
    string? ClientId,
    string? TenantId) : AmcVendorScreenFields
{
    public AmcVendorEntity ToEntity()
    {
        var vendor = new AmcVendorEntity
        {
            CreatedBy = CreatedBy,
            ClientId = ClientId,
            TenantId = TenantId,
            Status = string.IsNullOrWhiteSpace(Status) ? MasterDataStatuses.Active : PeopleContractText.ActiveInactive(Status),
            CreatedAt = DateTime.UtcNow,
            IsDeleted = false
        };

        AmcVendorFields.ApplyBasic(vendor, AmcVendorName, Code, StartDate, EndDate, PrimaryContact, AssetType, Email, ContractType,
            Phone, Website, Logo, BadgeColor);
        vendor.ContractDetails = ContractDetails?.ToEntity();
        vendor.AssetCoverage = AssetCoverage?.ToEntity();
        vendor.ServiceLevel = ServiceLevel?.ToEntity();
        vendor.Address = Address?.ToEntity();
        vendor.Contacts = VendorContactDto.ToEntities(Contacts);
        vendor.Documents = VendorDocumentDto.ToEntities(Documents);
        vendor.Settings = (Settings ?? AmcVendorSettingsDto.Defaults).ToEntity();

        Apply(vendor);

        return vendor;
    }
}

public sealed record UpdateAmcVendorRequest(
    string? AmcVendorName,
    string? Code,
    DateOnly? StartDate,
    DateOnly? EndDate,
    string? PrimaryContact,
    MasterDataReferenceDto? AssetType,
    string? Email,
    string? ContractType,
    string? Status,
    string? Phone,
    string? Website,
    string? Logo,
    string? BadgeColor,
    AmcContractDetailsDto? ContractDetails,
    AmcAssetCoverageDto? AssetCoverage,
    AmcServiceLevelDto? ServiceLevel,
    VendorAddressDto? Address,
    List<VendorContactDto>? Contacts,
    List<VendorDocumentDto>? Documents,
    AmcVendorSettingsDto? Settings,
    string? UpdatedBy) : AmcVendorScreenFields
{
    public void ApplyTo(AmcVendorEntity vendor)
    {
        AmcVendorFields.ApplyBasic(vendor, AmcVendorName, Code, StartDate, EndDate, PrimaryContact, AssetType, Email, ContractType,
            Phone, Website, Logo, BadgeColor);

        if (ContractDetails is not null)
        {
            vendor.ContractDetails = ContractDetails.ToEntity();
        }

        if (AssetCoverage is not null)
        {
            vendor.AssetCoverage = AssetCoverage.ToEntity();
        }

        if (ServiceLevel is not null)
        {
            vendor.ServiceLevel = ServiceLevel.ToEntity();
        }

        if (Address is not null)
        {
            vendor.Address = Address.ToEntity(vendor.Address);
        }

        if (Contacts is not null)
        {
            vendor.Contacts = VendorContactDto.ToEntities(Contacts, vendor.Contacts);
        }

        if (Documents is not null)
        {
            vendor.Documents = VendorDocumentDto.ToEntities(Documents, vendor.Documents);
        }

        if (Settings is not null)
        {
            vendor.Settings = Settings.ToEntity();
        }

        vendor.UpdatedBy = UpdatedBy;
        vendor.UpdatedAt = DateTime.UtcNow;

        if (!string.IsNullOrWhiteSpace(Status))
        {
            vendor.Status = PeopleContractText.ActiveInactive(Status);
        }

        Apply(vendor);
    }
}

internal static class AmcVendorFields
{
    public static void ApplyBasic(
        AmcVendorEntity vendor,
        string? name,
        string? code,
        DateOnly? startDate,
        DateOnly? endDate,
        string? primaryContact,
        MasterDataReferenceDto? assetType,
        string? email,
        string? contractType,
        string? phone,
        string? website,
        string? logo,
        string? badgeColor)
    {
        vendor.AmcVendorName = name!.Trim();
        vendor.Code = code!.Trim();
        vendor.StartDate = startDate!.Value;
        vendor.EndDate = endDate!.Value;
        vendor.PrimaryContact = AssetMasterText.TrimOrNull(primaryContact);
        vendor.AssetType = AssetMasterText.ReferenceOrNull(assetType);
        vendor.Email = AssetMasterText.TrimOrNull(email);
        vendor.ContractType = PeopleOptions.Match(AmcVendorChoices.ContractTypes, contractType) ?? AssetMasterText.TrimOrNull(contractType);
        vendor.Phone = AssetMasterText.TrimOrNull(phone);
        vendor.Website = AssetMasterText.TrimOrNull(website);
        vendor.Logo = AssetMasterText.TrimOrNull(logo);
        vendor.BadgeColor = AssetMasterText.TrimOrNull(badgeColor)?.ToUpperInvariant();
    }
}

public sealed record UpdateAmcVendorStatusRequest(
    string? Status,
    string? UpdatedBy);

public sealed record NextAmcVendorCodeResponse(string Code);

public sealed record AmcVendorOptionsResponse(
    string[] ContractTypes,
    string[] BillingFrequencies,
    string[] SupportHours,
    string[] PaymentTerms,
    string[] DocumentTypes,
    string[] BadgeColors,
    string[] Statuses,
    string[] ContractStates);

// ---- Responses ----

/// <summary>
/// DurationMonths is the "12 months" hint under the dates; ContractState (Upcoming / Active / Expiring Soon /
/// Ended) drives the "Ended" tag in the list; DaysRemaining is negative once ended.
/// CoveredAssetTypes is the main asset type plus the additional ones.
/// </summary>
public sealed record AmcVendorResponse(
    string Id,
    string AmcVendorName,
    string Code,
    DateOnly StartDate,
    DateOnly EndDate,
    int DurationMonths,
    string ContractState,
    int DaysRemaining,
    string? PrimaryContact,
    MasterDataReferenceDto? AssetType,
    string? Email,
    string? ContractType,
    string? Phone,
    string? Website,
    string? Logo,
    string? BadgeColor,
    AmcContractDetailsDto? ContractDetails,
    AmcAssetCoverageDto? AssetCoverage,
    List<MasterDataReferenceDto> CoveredAssetTypes,
    AmcServiceLevelDto? ServiceLevel,
    VendorAddressDto? Address,
    List<VendorContactDto> Contacts,
    List<VendorDocumentDto> Documents,
    int ExpiringDocuments,
    AmcVendorSettingsDto? Settings,
    string? CreatedBy,
    DateTime? CreatedAt,
    string? UpdatedBy,
    DateTime? UpdatedAt,
    string? ClientId,
    string? TenantId,
    string? Status,
    bool IsDeleted) : AmcVendorScreenFields
{
    public static AmcVendorResponse FromEntity(AmcVendorEntity vendor)
    {
        var documents = VendorDocumentDto.FromEntities(
            vendor.Documents,
            vendor.Settings?.DocumentExpiryReminderDays ?? VendorOptions.DefaultExpiryReminderDays);
        var assetTypes = new List<MasterDataReference>();

        if (vendor.AssetType is not null)
        {
            assetTypes.Add(vendor.AssetType);
        }

        assetTypes.AddRange(vendor.AssetCoverage?.AdditionalAssetTypes ?? []);

        var response = new AmcVendorResponse(
            vendor.Id ?? string.Empty,
            vendor.AmcVendorName ?? string.Empty,
            vendor.Code ?? string.Empty,
            vendor.StartDate,
            vendor.EndDate,
            AmcVendorChoices.DurationMonths(vendor.StartDate, vendor.EndDate),
            AmcVendorChoices.ContractState(vendor.StartDate, vendor.EndDate,
                vendor.Settings?.ContractExpiryReminderDays ?? VendorOptions.DefaultExpiryReminderDays),
            vendor.EndDate.DayNumber - DateOnly.FromDateTime(DateTime.UtcNow).DayNumber,
            vendor.PrimaryContact,
            vendor.AssetType is null
                ? null
                : MasterDataReferenceDto.FromReference(vendor.AssetType),
            vendor.Email,
            vendor.ContractType,
            vendor.Phone,
            vendor.Website,
            vendor.Logo,
            vendor.BadgeColor,
            AmcContractDetailsDto.FromEntity(vendor.ContractDetails),
            AmcAssetCoverageDto.FromEntity(vendor.AssetCoverage),
            PeopleContractText.ReferenceDtos(assetTypes.DistinctBy(type => type.Id ?? type.Name)),
            AmcServiceLevelDto.FromEntity(vendor.ServiceLevel),
            VendorAddressDto.FromEntity(vendor.Address),
            VendorContactDto.FromEntities(vendor.Contacts),
            documents,
            documents.Count(document => document.ExpiryState is "Expired" or "Expiring Soon"),
            AmcVendorSettingsDto.FromEntity(vendor.Settings),
            vendor.CreatedBy,
            vendor.CreatedAt,
            vendor.UpdatedBy,
            vendor.UpdatedAt,
            vendor.ClientId,
            vendor.TenantId,
            vendor.Status,
            vendor.IsDeleted
        );

        response.Fill(vendor);

        return response;
    }
}
