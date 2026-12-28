using System.Text.RegularExpressions;
using A360.MasterDataManagement.Api.Contracts;

namespace A360.MasterDataManagement.Api.Validation;

public static class SupplierValidationExtensions
{
    private const int MaxListItems = 100;
    private const int MaxProducts = 500;

    private static readonly Regex IbanPattern = new(@"^[A-Z]{2}\d{2}[A-Z0-9]{10,30}$", RegexOptions.Compiled);
    private static readonly Regex SwiftPattern = new(@"^[A-Z]{6}[A-Z0-9]{2}([A-Z0-9]{3})?$", RegexOptions.Compiled);

    public static Dictionary<string, string[]> Validate(
        this CreateSupplierRequest request)
    {
        return request.CheckScreen(ValidateFields(
            request.SupplierName, request.Code, request.Website, request.SupplierLogo, request.PrimaryContact, request.Category, request.Country,
            request.Email, request.Phone, request.Status, request.BadgeColor, request.Rating, request.Address, request.Contacts,
            request.AdditionalCategories, request.ItemCategories, request.Products, request.Financial, request.Documents, request.Settings));
    }

    public static Dictionary<string, string[]> Validate(
        this UpdateSupplierRequest request)
    {
        return request.CheckScreen(ValidateFields(
            request.SupplierName, request.Code, request.Website, request.SupplierLogo, request.PrimaryContact, request.Category, request.Country,
            request.Email, request.Phone, request.Status, request.BadgeColor, request.Rating, request.Address, request.Contacts,
            request.AdditionalCategories, request.ItemCategories, request.Products, request.Financial, request.Documents, request.Settings));
    }

    public static Dictionary<string, string[]> Validate(
        this UpdateSupplierStatusRequest request)
    {
        var errors = new Dictionary<string, string[]>();
        AssetMasterSectionValidation.Status(errors, request.Status, required: true);
        return errors;
    }

    private static Dictionary<string, string[]> ValidateFields(
        string? supplierName,
        string? code,
        string? website,
        string? supplierLogo,
        string? primaryContact,
        string? category,
        string? country,
        string? email,
        string? phone,
        string? status,
        string? badgeColor,
        double? rating,
        VendorAddressDto? address,
        List<VendorContactDto>? contacts,
        List<string>? additionalCategories,
        List<MasterDataReferenceDto>? itemCategories,
        List<SupplierProductDto>? products,
        SupplierFinancialDto? financial,
        List<VendorDocumentDto>? documents,
        SupplierSettingsDto? settings)
    {
        var errors = new Dictionary<string, string[]>();

        // Basic Information
        AssetMasterSectionValidation.Required(errors, "SupplierName", supplierName, "Supplier name", AssetMasterSectionValidation.NameMaxLength);
        AssetMasterSectionValidation.Required(errors, "Code", code, "Code", AssetMasterSectionValidation.CodeMaxLength);
        AssetMasterSectionValidation.Required(errors, "Category", category, "Category", 100);
        AssetMasterSectionValidation.Required(errors, "Country", country, "Country", 100);
        AssetMasterSectionValidation.Url(errors, "Website", website, "Website");
        AssetMasterSectionValidation.Image(errors, "SupplierLogo", supplierLogo);
        AssetMasterSectionValidation.HexColor(errors, "BadgeColor", badgeColor, "Badge colour");
        PeopleValidation.MaxLength(errors, "PrimaryContact", primaryContact, "Primary contact", 150);
        ContactValidation.ValidateEmailAndPhone(errors, email, phone, "Phone");
        AssetMasterSectionValidation.Status(errors, status);
        AssetMasterSectionValidation.Range(errors, "Rating", rating, 0, 5, "Rating");

        // Address & Contact
        VendorValidation.Address(errors, address);
        VendorValidation.Contacts(errors, contacts);

        // Products & Categories
        if (additionalCategories?.Count > MaxListItems)
        {
            errors["AdditionalCategories"] = [$"At most {MaxListItems} categories"];
        }

        if (itemCategories is not null
            && itemCategories.Any(category => category is null || string.IsNullOrWhiteSpace(category.Id)))
        {
            errors["ItemCategories"] = ["Every item category must be picked from the list (it needs an id)"];
        }

        if (products is not null)
        {
            if (products.Count > MaxProducts)
            {
                errors["Products"] = [$"A supplier can have at most {MaxProducts} products"];
            }

            for (var i = 0; i < products.Count && products.Count <= MaxProducts; i++)
            {
                var product = products[i];
                var prefix = $"Products[{i}]";

                if (product is null
                    || (string.IsNullOrWhiteSpace(product.ProductName) && string.IsNullOrWhiteSpace(product.Item?.Id)))
                {
                    errors[$"{prefix}.ProductName"] = ["Pick an item or enter a product name"];
                    continue;
                }

                AssetMasterSectionValidation.Reference(errors, $"{prefix}.Item", product.Item, "Item", required: false);
                PeopleValidation.MaxLength(errors, $"{prefix}.ProductName", product.ProductName, "Product name", 150);
                PeopleValidation.MaxLength(errors, $"{prefix}.SupplierPartNumber", product.SupplierPartNumber, "Part number", 100);

                if (product.UnitPrice is < 0)
                {
                    errors[$"{prefix}.UnitPrice"] = ["Unit price cannot be negative"];
                }

                if (product.LeadTimeDays is < 0 or > 365)
                {
                    errors[$"{prefix}.LeadTimeDays"] = ["Lead time must be between 0 and 365 days"];
                }

                if (product.MinimumOrderQuantity is <= 0)
                {
                    errors[$"{prefix}.MinimumOrderQuantity"] = ["Minimum order quantity must be more than 0"];
                }
            }
        }

        // Financial
        if (financial is not null)
        {
            PeopleValidation.MaxLength(errors, "Financial.TaxNumber", financial.TaxNumber, "Tax number", 50);
            PeopleValidation.MaxLength(errors, "Financial.RegistrationNumber", financial.RegistrationNumber, "Registration number", 50);
            PeopleValidation.MaxLength(errors, "Financial.PaymentTerms", financial.PaymentTerms, "Payment terms", 50);
            PeopleValidation.MaxLength(errors, "Financial.BankName", financial.BankName, "Bank name", 150);
            PeopleValidation.MaxLength(errors, "Financial.AccountName", financial.AccountName, "Account name", 150);
            PeopleValidation.MaxLength(errors, "Financial.AccountNumber", financial.AccountNumber, "Account number", 34);

            if (!string.IsNullOrWhiteSpace(financial.Currency) && financial.Currency.Trim().Length != 3)
            {
                errors["Financial.Currency"] = ["Currency must be a 3-letter code such as INR"];
            }

            if (financial.CreditLimit is < 0)
            {
                errors["Financial.CreditLimit"] = ["Credit limit cannot be negative"];
            }

            if (!string.IsNullOrWhiteSpace(financial.Iban)
                && !IbanPattern.IsMatch(financial.Iban.Replace(" ", string.Empty).ToUpperInvariant()))
            {
                errors["Financial.Iban"] = ["IBAN must start with a country code and check digits, e.g. AE070331234567890123456"];
            }

            if (!string.IsNullOrWhiteSpace(financial.SwiftCode)
                && !SwiftPattern.IsMatch(financial.SwiftCode.Replace(" ", string.Empty).ToUpperInvariant()))
            {
                errors["Financial.SwiftCode"] = ["SWIFT / BIC must be 8 or 11 letters and digits"];
            }
        }

        // Documents
        VendorValidation.Documents(errors, documents);

        // Settings
        if (settings is not null)
        {
            if (!string.IsNullOrWhiteSpace(settings.ApprovalStatus)
                && PeopleOptions.Match(VendorOptions.ApprovalStatuses, settings.ApprovalStatus) is null)
            {
                errors["Settings.ApprovalStatus"] = [$"Approval status must be one of: {string.Join(", ", VendorOptions.ApprovalStatuses)}"];
            }

            if (settings.DefaultLeadTimeDays is < 0 or > 365)
            {
                errors["Settings.DefaultLeadTimeDays"] = ["Default lead time must be between 0 and 365 days"];
            }

            if (settings.DocumentExpiryReminderDays is < 1 or > 365)
            {
                errors["Settings.DocumentExpiryReminderDays"] = ["Expiry reminder must be between 1 and 365 days"];
            }

            PeopleValidation.MaxLength(errors, "Settings.Notes", settings.Notes, "Notes", 2000);
        }

        return errors;
    }
}
