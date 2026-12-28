using A360.MasterDataManagement.Domain.Entities;
using ManufacturerEntity = A360.MasterDataManagement.Domain.Entities.Manufacturer;

namespace A360.MasterDataManagement.Api.Contracts;

// Models are asset models picked by id. On update, leaving Models out keeps the current models,
// while an empty list removes them all from this manufacturer.
public sealed record CreateManufacturerRequest(
    string? ManufacturerName,
    string? Code,
    string? Country,
    string? Website,
    string? Description,
    string? ContactPerson,
    string? Email,
    string? PhoneNumber,
    List<MasterDataReferenceDto>? Models,
    string? Status,
    string? CreatedBy,
    string? ClientId,
    string? TenantId,
    string? LogoUrl = null,
    string? BadgeColor = null,
    ManufacturerAddressDto? Address = null,
    ManufacturerSupportDto? Support = null,
    ManufacturerDefaultSettingsDto? DefaultSettings = null) : ManufacturerScreenFields
{
    public ManufacturerEntity ToEntity()
    {
        var manufacturer = new ManufacturerEntity
        {
            ManufacturerName = ManufacturerName!.Trim(),
            Code = Code!.Trim(),
            Country = string.IsNullOrWhiteSpace(Country) ? null : Country.Trim(),
            Website = string.IsNullOrWhiteSpace(Website) ? null : Website.Trim(),
            Description = string.IsNullOrWhiteSpace(Description) ? null : Description.Trim(),
            ContactPerson = string.IsNullOrWhiteSpace(ContactPerson) ? null : ContactPerson.Trim(),
            Email = string.IsNullOrWhiteSpace(Email) ? null : Email.Trim(),
            PhoneNumber = string.IsNullOrWhiteSpace(PhoneNumber) ? null : PhoneNumber.Trim(),
            LogoUrl = AssetMasterText.TrimOrNull(LogoUrl),
            BadgeColor = AssetMasterText.TrimOrNull(BadgeColor)?.ToUpperInvariant(),
            Address = Address?.ToEntity(),
            Support = Support?.ToEntity(),
            DefaultSettings = DefaultSettings?.ToEntity(),

            CreatedBy = CreatedBy,
            ClientId = ClientId,
            TenantId = TenantId,
            Status = string.IsNullOrWhiteSpace(Status) ? MasterDataStatuses.Active : Status,

            CreatedAt = DateTime.UtcNow,
            IsDeleted = false
        };

        Apply(manufacturer);

        return manufacturer;
    }
}

public sealed record UpdateManufacturerRequest(
    string? ManufacturerName,
    string? Code,
    string? Country,
    string? Website,
    string? Description,
    string? ContactPerson,
    string? Email,
    string? PhoneNumber,
    List<MasterDataReferenceDto>? Models,
    string? Status,
    string? UpdatedBy,
    string? LogoUrl = null,
    string? BadgeColor = null,
    ManufacturerAddressDto? Address = null,
    ManufacturerSupportDto? Support = null,
    ManufacturerDefaultSettingsDto? DefaultSettings = null) : ManufacturerScreenFields
{
    // The logo, badge colour and tabs are replaced only when sent (null keeps what is stored; "" clears the logo).
    public void ApplyTo(ManufacturerEntity manufacturer)
    {
        manufacturer.ManufacturerName = ManufacturerName!.Trim();
        manufacturer.Code = Code!.Trim();
        manufacturer.Country = string.IsNullOrWhiteSpace(Country) ? null : Country.Trim();
        manufacturer.Website = string.IsNullOrWhiteSpace(Website) ? null : Website.Trim();
        manufacturer.Description = string.IsNullOrWhiteSpace(Description) ? null : Description.Trim();
        manufacturer.ContactPerson = string.IsNullOrWhiteSpace(ContactPerson) ? null : ContactPerson.Trim();
        manufacturer.Email = string.IsNullOrWhiteSpace(Email) ? null : Email.Trim();
        manufacturer.PhoneNumber = string.IsNullOrWhiteSpace(PhoneNumber) ? null : PhoneNumber.Trim();

        if (LogoUrl is not null)
        {
            manufacturer.LogoUrl = AssetMasterText.TrimOrNull(LogoUrl);
        }

        if (BadgeColor is not null)
        {
            manufacturer.BadgeColor = AssetMasterText.TrimOrNull(BadgeColor)?.ToUpperInvariant();
        }

        if (Address is not null)
        {
            manufacturer.Address = Address.ToEntity(manufacturer.Address);
        }

        if (Support is not null)
        {
            manufacturer.Support = Support.ToEntity();
        }

        if (DefaultSettings is not null)
        {
            manufacturer.DefaultSettings = DefaultSettings.ToEntity();
        }

        manufacturer.UpdatedBy = UpdatedBy;
        manufacturer.UpdatedAt = DateTime.UtcNow;

        if (!string.IsNullOrWhiteSpace(Status))
        {
            manufacturer.Status = Status;
        }

        Apply(manufacturer);
    }
}

public sealed record UpdateManufacturerStatusRequest(
    string? Status,
    string? UpdatedBy);

public sealed record ManufacturerResponse(
    string Id,
    string ManufacturerName,
    string Code,
    string? Country,
    string? Website,
    string? Description,
    string? ContactPerson,
    string? Email,
    string? PhoneNumber,
    IReadOnlyList<MasterDataReferenceDto> Models,
    int ModelCount,
    string? CreatedBy,
    DateTime? CreatedAt,
    string? UpdatedBy,
    DateTime? UpdatedAt,
    string? ClientId,
    string? TenantId,
    string? Status,
    bool IsDeleted,
    string? LogoUrl,
    string? BadgeColor,
    string Initials,
    long AssetCount,
    ManufacturerAddressDto? Address,
    ManufacturerSupportDto? Support,
    ManufacturerDefaultSettingsDto? DefaultSettings) : ManufacturerScreenFields
{
    /// <param name="assetCounts">Registered assets per manufacturer name; null leaves AssetCount at 0.</param>
    public static ManufacturerResponse FromEntity(
        ManufacturerEntity manufacturer,
        IReadOnlyList<MasterDataReferenceDto> models,
        IReadOnlyDictionary<string, long>? assetCounts = null)
    {
        var response = new ManufacturerResponse(
            manufacturer.Id ?? string.Empty,
            manufacturer.ManufacturerName ?? string.Empty,
            manufacturer.Code ?? string.Empty,
            manufacturer.Country,
            manufacturer.Website,
            manufacturer.Description,
            manufacturer.ContactPerson,
            manufacturer.Email,
            manufacturer.PhoneNumber,
            models,
            models.Count,
            manufacturer.CreatedBy,
            manufacturer.CreatedAt,
            manufacturer.UpdatedBy,
            manufacturer.UpdatedAt,
            manufacturer.ClientId,
            manufacturer.TenantId,
            manufacturer.Status,
            manufacturer.IsDeleted,
            manufacturer.LogoUrl,
            manufacturer.BadgeColor,
            InitialsOf(manufacturer.ManufacturerName),
            assetCounts?.GetValueOrDefault(manufacturer.ManufacturerName ?? string.Empty) ?? 0,
            ManufacturerAddressDto.FromEntity(manufacturer.Address),
            ManufacturerSupportDto.FromEntity(manufacturer.Support),
            ManufacturerDefaultSettingsDto.FromEntity(manufacturer.DefaultSettings)
        );

        response.Fill(manufacturer);

        return response;
    }

    /// <summary>The badge text: first letters of the first two words ("Altair Controls" -> "AC"), or the first letter.</summary>
    public static string InitialsOf(string? name)
    {
        var words = (name ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(word => char.IsLetterOrDigit(word[0]))
            .ToList();

        return words.Count switch
        {
            0 => "?",
            1 => char.ToUpperInvariant(words[0][0]).ToString(),
            _ => string.Concat(char.ToUpperInvariant(words[0][0]), char.ToUpperInvariant(words[1][0]))
        };
    }
}

public sealed record ManufacturerAddressDto(
    string? ContactDesignation,
    string? AlternatePhone,
    string? AddressLine1,
    string? AddressLine2,
    string? City,
    string? State,
    string? PostalCode,
    string? Country = null)
{
    /// <summary>The screen's names for the two address lines.</summary>
    public string? Line1 { get => AddressLine1; init { AddressLine1 ??= value; FromScreen = true; } }

    public string? Line2 { get => AddressLine2; init { AddressLine2 ??= value; FromScreen = true; } }

    // The screen sends the designation next to the address and does not show the alternate phone.
    private bool FromScreen { get; init; }

    public ManufacturerAddress ToEntity(ManufacturerAddress? existing = null) => new()
    {
        ContactDesignation = AssetMasterText.TrimOrNull(ContactDesignation) ?? (FromScreen ? existing?.ContactDesignation : null),
        AlternatePhone = AssetMasterText.TrimOrNull(AlternatePhone) ?? (FromScreen ? existing?.AlternatePhone : null),
        AddressLine1 = AssetMasterText.TrimOrNull(AddressLine1),
        AddressLine2 = AssetMasterText.TrimOrNull(AddressLine2),
        City = AssetMasterText.TrimOrNull(City),
        State = AssetMasterText.TrimOrNull(State),
        PostalCode = AssetMasterText.TrimOrNull(PostalCode),
        Country = AssetMasterText.TrimOrNull(Country)
    };

    public static ManufacturerAddressDto? FromEntity(ManufacturerAddress? entity) =>
        entity is null
            ? null
            : new(entity.ContactDesignation, entity.AlternatePhone, entity.AddressLine1, entity.AddressLine2, entity.City, entity.State, entity.PostalCode, entity.Country);
}

public sealed record ManufacturerSupportDto(
    string? SupportEmail,
    string? SupportPhone,
    string? SupportHours,
    string? SupportPortalUrl,
    int? DefaultWarrantyMonths,
    string? WarrantyTerms,
    int? ServiceResponseHours,
    string? AuthorizedServiceCenters)
{
    public ManufacturerSupport ToEntity() => new()
    {
        SupportEmail = AssetMasterText.TrimOrNull(SupportEmail),
        SupportPhone = AssetMasterText.TrimOrNull(SupportPhone),
        SupportHours = AssetMasterText.TrimOrNull(SupportHours),
        SupportPortalUrl = AssetMasterText.TrimOrNull(SupportPortalUrl),
        DefaultWarrantyMonths = DefaultWarrantyMonths,
        WarrantyTerms = AssetMasterText.TrimOrNull(WarrantyTerms),
        ServiceResponseHours = ServiceResponseHours,
        AuthorizedServiceCenters = AssetMasterText.TrimOrNull(AuthorizedServiceCenters)
    };

    public static ManufacturerSupportDto? FromEntity(ManufacturerSupport? entity) =>
        entity is null
            ? null
            : new(entity.SupportEmail, entity.SupportPhone, entity.SupportHours, entity.SupportPortalUrl,
                entity.DefaultWarrantyMonths, entity.WarrantyTerms, entity.ServiceResponseHours, entity.AuthorizedServiceCenters);
}

public sealed record ManufacturerDefaultSettingsDto(
    List<MasterDataReferenceDto>? AssetTypes,
    string? DefaultCurrency,
    int? DefaultLeadTimeDays,
    bool Preferred,
    bool ShowInMobile)
{
    public ManufacturerDefaultSettings ToEntity() => new()
    {
        AssetTypes = (AssetTypes ?? [])
            .Where(type => !string.IsNullOrWhiteSpace(type?.Id))
            .GroupBy(type => type.Id!.Trim())
            .Select(group => group.First().ToReference())
            .ToList(),
        DefaultCurrency = AssetMasterText.TrimOrNull(DefaultCurrency)?.ToUpperInvariant(),
        DefaultLeadTimeDays = DefaultLeadTimeDays,
        Preferred = Preferred,
        ShowInMobile = ShowInMobile
    };

    public static ManufacturerDefaultSettingsDto? FromEntity(ManufacturerDefaultSettings? entity) =>
        entity is null
            ? null
            : new(entity.AssetTypes.Select(MasterDataReferenceDto.FromReference).ToList(),
                entity.DefaultCurrency, entity.DefaultLeadTimeDays, entity.Preferred, entity.ShowInMobile);
}

/// <summary>Duplicate: the copy's name and code; when left out they become "Copy of …" and "…-COPY" (numbered if taken). Models are not copied.</summary>
public sealed record DuplicateManufacturerRequest(
    string? ManufacturerName,
    string? Code,
    string? CreatedBy);

/// <summary>The cards above the Manufacturer list.</summary>
public sealed record ManufacturerSummaryResponse(
    int TotalManufacturers,
    int Active,
    int Inactive,
    int AssetModels);
