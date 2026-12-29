using System.Text.Json.Serialization;
using A360.MasterDataManagement.Domain.ValueObjects;
using SupplierEntity = A360.MasterDataManagement.Domain.Entities.Supplier;

namespace A360.MasterDataManagement.Api.Contracts;

public static class SupplierOptions
{
    // Suggestions for the Category dropdown; other categories are accepted as typed.
    public static readonly string[] Categories =
    [
        "Spare Parts", "Electrical Equipment", "Mechanical", "Tools & Hardware", "IT Hardware", "HVAC Equipment",
        "Safety Equipment", "Office Supplies", "Consumables", "Vehicles & Material Handling", "Services"
    ];
}

// ---- Tabs ----

/// <summary>A product. Pick Item from the item list (ProductName then defaults to the item's name) or type a name.</summary>
public sealed record SupplierProductDto(
    string? Id,
    MasterDataReferenceDto? Item,
    string? ProductName,
    string? SupplierPartNumber,
    decimal? UnitPrice,
    int? LeadTimeDays,
    decimal? MinimumOrderQuantity)
{
    public static List<SupplierProduct> ToEntities(IEnumerable<SupplierProductDto>? products, IEnumerable<SupplierProduct>? existing = null)
    {
        var stored = existing?.ToList() ?? [];
        var existingIds = stored.Select(product => product.Id).ToHashSet();

        return (products ?? [])
            // A product given by name only keeps the prices and terms already stored for it.
            .Select(product => product == new SupplierProductDto(null, null, product.ProductName, null, null, null, null)
                && ScreenText.Take(stored, product.ProductName, entry => entry.ProductName) is { } known
                    ? FromEntities([known])[0]
                    : product)
            .Select(product => new SupplierProduct
            {
                Id = AssetMasterText.KeepOrNewId(product.Id, existingIds),
                Item = AssetMasterText.ReferenceOrNull(product.Item),
                ProductName = AssetMasterText.TrimOrNull(product.ProductName) ?? string.Empty,
                SupplierPartNumber = AssetMasterText.TrimOrNull(product.SupplierPartNumber),
                UnitPrice = product.UnitPrice,
                LeadTimeDays = product.LeadTimeDays,
                MinimumOrderQuantity = product.MinimumOrderQuantity
            })
            .ToList();
    }

    public static List<SupplierProductDto> FromEntities(IEnumerable<SupplierProduct>? products)
    {
        return (products ?? [])
            .Select(product => new SupplierProductDto(
                product.Id,
                AssetMasterText.ReferenceDtoOrNull(product.Item),
                product.ProductName,
                product.SupplierPartNumber,
                product.UnitPrice,
                product.LeadTimeDays,
                product.MinimumOrderQuantity))
            .ToList();
    }
}

public sealed record SupplierFinancialDto(
    string? TaxNumber,
    string? RegistrationNumber,
    string? Currency,
    string? PaymentTerms,
    decimal? CreditLimit,
    string? BankName,
    string? AccountName,
    string? AccountNumber,
    string? Iban,
    string? SwiftCode)
{
    public SupplierFinancial ToEntity()
    {
        return new SupplierFinancial
        {
            TaxNumber = AssetMasterText.TrimOrNull(TaxNumber),
            RegistrationNumber = AssetMasterText.TrimOrNull(RegistrationNumber),
            Currency = AssetMasterText.TrimOrNull(Currency)?.ToUpperInvariant(),
            PaymentTerms = PeopleOptions.Match(VendorOptions.PaymentTerms, PaymentTerms) ?? AssetMasterText.TrimOrNull(PaymentTerms),
            CreditLimit = CreditLimit,
            BankName = AssetMasterText.TrimOrNull(BankName),
            AccountName = AssetMasterText.TrimOrNull(AccountName),
            AccountNumber = AssetMasterText.TrimOrNull(AccountNumber),
            // IBAN and SWIFT are kept without spaces, in capitals.
            Iban = AssetMasterText.TrimOrNull(Iban)?.Replace(" ", string.Empty).ToUpperInvariant(),
            SwiftCode = AssetMasterText.TrimOrNull(SwiftCode)?.Replace(" ", string.Empty).ToUpperInvariant()
        };
    }

    public static SupplierFinancialDto? FromEntity(SupplierFinancial? entity)
    {
        return entity is null
            ? null
            : new SupplierFinancialDto(entity.TaxNumber, entity.RegistrationNumber, entity.Currency, entity.PaymentTerms,
                entity.CreditLimit, entity.BankName, entity.AccountName, entity.AccountNumber, entity.Iban, entity.SwiftCode);
    }
}

public sealed record SupplierSettingsDto(
    string? ApprovalStatus,
    bool IsPreferred,
    int? DefaultLeadTimeDays,
    bool? RequiresPurchaseOrder,
    int? DocumentExpiryReminderDays,
    string? Notes)
{
    public static readonly SupplierSettingsDto Defaults =
        new("Approved", false, null, true, VendorOptions.DefaultExpiryReminderDays, null);

    public SupplierSettings ToEntity()
    {
        return new SupplierSettings
        {
            ApprovalStatus = PeopleOptions.Match(VendorOptions.ApprovalStatuses, ApprovalStatus) ?? "Approved",
            IsPreferred = IsPreferred,
            DefaultLeadTimeDays = DefaultLeadTimeDays,
            RequiresPurchaseOrder = RequiresPurchaseOrder ?? true,
            DocumentExpiryReminderDays = DocumentExpiryReminderDays,
            Notes = AssetMasterText.TrimOrNull(Notes)
        };
    }

    public static SupplierSettingsDto? FromEntity(SupplierSettings? entity)
    {
        return entity is null
            ? null
            : new SupplierSettingsDto(entity.ApprovalStatus, entity.IsPreferred, entity.DefaultLeadTimeDays,
                entity.RequiresPurchaseOrder, entity.DocumentExpiryReminderDays, entity.Notes);
    }
}

// ---- Requests ----

/// <summary>On update, a tab left out (null) is kept as it is; send an empty list to clear a list.</summary>
public sealed record CreateSupplierRequest(
    string? SupplierName,
    string? Code,
    string? Website,
    string? SupplierLogo,
    string? PrimaryContact,
    string? Category,
    string? Email,
    string? Country,
    string? Phone,
    string? Status,
    string? BadgeColor,
    double? Rating,
    VendorAddressDto? Address,
    List<VendorContactDto>? Contacts,
    List<string>? AdditionalCategories,
    List<MasterDataReferenceDto>? ItemCategories,
    [property: JsonConverter(typeof(SupplierProductListConverter))] List<SupplierProductDto>? Products,
    SupplierFinancialDto? Financial,
    List<VendorDocumentDto>? Documents,
    SupplierSettingsDto? Settings,
    string? CreatedBy,
    string? ClientId,
    string? TenantId) : SupplierScreenFields
{
    public SupplierEntity ToEntity()
    {
        var supplier = new SupplierEntity
        {
            CreatedBy = CreatedBy,
            ClientId = ClientId,
            TenantId = TenantId,
            Status = string.IsNullOrWhiteSpace(Status) ? MasterDataStatuses.Active : PeopleContractText.ActiveInactive(Status),
            CreatedAt = DateTime.UtcNow,
            IsDeleted = false
        };

        SupplierFields.ApplyBasic(supplier, SupplierName, Code, Website, SupplierLogo, PrimaryContact, Category, Email, Country, Phone, BadgeColor, Rating);
        supplier.Address = Address?.ToEntity();
        supplier.Contacts = VendorContactDto.ToEntities(Contacts);
        supplier.AdditionalCategories = SupplierFields.Categories(AdditionalCategories, supplier.Category);
        supplier.ItemCategories = PeopleContractText.References(ItemCategories);
        supplier.Products = SupplierProductDto.ToEntities(Products);
        supplier.Financial = Financial?.ToEntity();
        supplier.Documents = VendorDocumentDto.ToEntities(Documents);
        supplier.Settings = (Settings ?? SupplierSettingsDto.Defaults).ToEntity();

        Apply(supplier);

        return supplier;
    }
}

public sealed record UpdateSupplierRequest(
    string? SupplierName,
    string? Code,
    string? Website,
    string? SupplierLogo,
    string? PrimaryContact,
    string? Category,
    string? Email,
    string? Country,
    string? Phone,
    string? Status,
    string? BadgeColor,
    double? Rating,
    VendorAddressDto? Address,
    List<VendorContactDto>? Contacts,
    List<string>? AdditionalCategories,
    List<MasterDataReferenceDto>? ItemCategories,
    [property: JsonConverter(typeof(SupplierProductListConverter))] List<SupplierProductDto>? Products,
    SupplierFinancialDto? Financial,
    List<VendorDocumentDto>? Documents,
    SupplierSettingsDto? Settings,
    string? UpdatedBy) : SupplierScreenFields
{
    public void ApplyTo(SupplierEntity supplier)
    {
        SupplierFields.ApplyBasic(supplier, SupplierName, Code, Website, SupplierLogo, PrimaryContact, Category, Email, Country, Phone,
            BadgeColor, Rating ?? supplier.Rating);

        if (Address is not null)
        {
            supplier.Address = Address.ToEntity(supplier.Address);
        }

        if (Contacts is not null)
        {
            supplier.Contacts = VendorContactDto.ToEntities(Contacts, supplier.Contacts);
        }

        supplier.AdditionalCategories = SupplierFields.Categories(AdditionalCategories ?? supplier.AdditionalCategories, supplier.Category);

        if (ItemCategories is not null)
        {
            supplier.ItemCategories = PeopleContractText.References(ItemCategories);
        }

        if (Products is not null)
        {
            supplier.Products = SupplierProductDto.ToEntities(Products, supplier.Products);
        }

        if (Financial is not null)
        {
            supplier.Financial = Financial.ToEntity();
        }

        if (Documents is not null)
        {
            supplier.Documents = VendorDocumentDto.ToEntities(Documents, supplier.Documents);
        }

        if (Settings is not null)
        {
            supplier.Settings = Settings.ToEntity();
        }

        supplier.UpdatedBy = UpdatedBy;
        supplier.UpdatedAt = DateTime.UtcNow;

        if (!string.IsNullOrWhiteSpace(Status))
        {
            supplier.Status = PeopleContractText.ActiveInactive(Status);
        }

        Apply(supplier);
    }
}

internal static class SupplierFields
{
    public static void ApplyBasic(
        SupplierEntity supplier,
        string? supplierName,
        string? code,
        string? website,
        string? supplierLogo,
        string? primaryContact,
        string? category,
        string? email,
        string? country,
        string? phone,
        string? badgeColor,
        double? rating)
    {
        supplier.SupplierName = supplierName!.Trim();
        supplier.Code = code!.Trim();
        supplier.Website = AssetMasterText.TrimOrNull(website);
        supplier.SupplierLogo = AssetMasterText.TrimOrNull(supplierLogo);
        supplier.PrimaryContact = AssetMasterText.TrimOrNull(primaryContact);
        supplier.Category = PeopleOptions.Match(SupplierOptions.Categories, category) ?? AssetMasterText.TrimOrNull(category);
        supplier.Email = AssetMasterText.TrimOrNull(email);
        supplier.Country = AssetMasterText.TrimOrNull(country);
        supplier.Phone = AssetMasterText.TrimOrNull(phone);
        supplier.BadgeColor = AssetMasterText.TrimOrNull(badgeColor)?.ToUpperInvariant();
        supplier.Rating = rating is { } value ? Math.Round(value, 1) : null;
    }

    /// <summary>Distinct extra categories, in their listed spelling, without repeating the main category.</summary>
    public static List<string> Categories(IEnumerable<string>? categories, string? mainCategory)
    {
        return AssetMasterText.CleanOptions(categories)
            .Select(category => PeopleOptions.Match(SupplierOptions.Categories, category) ?? category)
            .Where(category => !string.Equals(category, mainCategory, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}

public sealed record UpdateSupplierStatusRequest(
    string? Status,
    string? UpdatedBy);

public sealed record NextSupplierCodeResponse(string Code);

/// <summary>Dropdown choices; CountriesInUse / CategoriesInUse feed the list filters.</summary>
public sealed record SupplierOptionsResponse(
    string[] Categories,
    string[] PaymentTerms,
    string[] DocumentTypes,
    string[] ApprovalStatuses,
    string[] BadgeColors,
    string[] Statuses,
    IReadOnlyCollection<string> CountriesInUse,
    IReadOnlyCollection<string> CategoriesInUse);

// ---- Responses ----

/// <summary>ExpiringDocuments counts documents that are expired or expiring soon.</summary>
public sealed record SupplierResponse(
    string Id,
    string SupplierName,
    string Code,
    string? Website,
    string? SupplierLogo,
    string? PrimaryContact,
    string? Category,
    string? Email,
    string? Country,
    string? Phone,
    string? BadgeColor,
    double? Rating,
    VendorAddressDto? Address,
    List<VendorContactDto> Contacts,
    List<string> AdditionalCategories,
    List<MasterDataReferenceDto> ItemCategories,
    List<string> Products,
    List<SupplierProductDto> ProductDetails,
    SupplierFinancialDto? Financial,
    List<VendorDocumentDto> Documents,
    int ExpiringDocuments,
    SupplierSettingsDto? Settings,
    string? CreatedBy,
    DateTime? CreatedAt,
    string? UpdatedBy,
    DateTime? UpdatedAt,
    string? ClientId,
    string? TenantId,
    string? Status,
    bool IsDeleted) : SupplierScreenFields
{
    public static SupplierResponse FromEntity(SupplierEntity supplier)
    {
        var documents = VendorDocumentDto.FromEntities(
            supplier.Documents,
            supplier.Settings?.DocumentExpiryReminderDays ?? VendorOptions.DefaultExpiryReminderDays);

        var response = new SupplierResponse(
            supplier.Id ?? string.Empty,
            supplier.SupplierName ?? string.Empty,
            supplier.Code ?? string.Empty,
            supplier.Website,
            supplier.SupplierLogo,
            supplier.PrimaryContact,
            supplier.Category,
            supplier.Email,
            supplier.Country,
            supplier.Phone,
            supplier.BadgeColor,
            supplier.Rating,
            VendorAddressDto.FromEntity(supplier.Address),
            VendorContactDto.FromEntities(supplier.Contacts),
            supplier.AdditionalCategories ?? [],
            PeopleContractText.ReferenceDtos(supplier.ItemCategories),
            (supplier.Products ?? []).Select(product => product.ProductName).ToList(),
            SupplierProductDto.FromEntities(supplier.Products),
            SupplierFinancialDto.FromEntity(supplier.Financial),
            documents,
            documents.Count(document => document.ExpiryState is "Expired" or "Expiring Soon"),
            SupplierSettingsDto.FromEntity(supplier.Settings),
            supplier.CreatedBy,
            supplier.CreatedAt,
            supplier.UpdatedBy,
            supplier.UpdatedAt,
            supplier.ClientId,
            supplier.TenantId,
            supplier.Status,
            supplier.IsDeleted
        );

        response.Fill(supplier);

        return response;
    }
}
