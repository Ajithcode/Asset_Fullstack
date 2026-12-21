using A360.MasterDataManagement.Api.Contracts;

namespace A360.MasterDataManagement.Api.Validation;

/// <summary>Checks for the tabs shared by the vendor masters (Supplier, Service Provider, AMC Vendor).</summary>
internal static class VendorValidation
{
    private const int MaxListItems = 100;

    public static void Address(Dictionary<string, string[]> errors, VendorAddressDto? address)
    {
        if (address is not null)
        {
            PeopleValidation.MaxLength(errors, "Address.AddressLine1", address.AddressLine1, "Address line 1");
            PeopleValidation.MaxLength(errors, "Address.AddressLine2", address.AddressLine2, "Address line 2");
            PeopleValidation.MaxLength(errors, "Address.City", address.City, "City", 100);
            PeopleValidation.MaxLength(errors, "Address.State", address.State, "State", 100);
            PeopleValidation.MaxLength(errors, "Address.PostalCode", address.PostalCode, "Postal code", 20);
            AssetMasterSectionValidation.Phone(errors, "Address.AlternatePhone", address.AlternatePhone);
            AssetMasterSectionValidation.Phone(errors, "Address.Fax", address.Fax);
        }

        if (address is not null)
        {
            PeopleValidation.MaxLength(errors, "Address.Country", address.Country, "Country", 100);
        }
    }

    public static void Contacts(Dictionary<string, string[]> errors, List<VendorContactDto>? contacts)
    {
        if (contacts is not null)
        {
            if (contacts.Count > MaxListItems)
            {
                errors["Contacts"] = [$"A supplier can have at most {MaxListItems} contacts"];
            }

            for (var i = 0; i < contacts.Count && contacts.Count <= MaxListItems; i++)
            {
                var contact = contacts[i];
                var prefix = $"Contacts[{i}]";

                if (contact is null || string.IsNullOrWhiteSpace(contact.Name))
                {
                    errors[$"{prefix}.Name"] = ["Contact name is required"];
                    continue;
                }

                PeopleValidation.MaxLength(errors, $"{prefix}.Name", contact.Name, "Contact name", 150);
                PeopleValidation.MaxLength(errors, $"{prefix}.Designation", contact.Designation, "Designation", 100);
                AssetMasterSectionValidation.Email(errors, $"{prefix}.Email", contact.Email, "Email");
                AssetMasterSectionValidation.Phone(errors, $"{prefix}.Phone", contact.Phone);

                if (string.IsNullOrWhiteSpace(contact.Email) && string.IsNullOrWhiteSpace(contact.Phone))
                {
                    errors[$"{prefix}.Email"] = ["Give an email or a phone number for the contact"];
                }
            }
        }
    }

    public static void Documents(Dictionary<string, string[]> errors, List<VendorDocumentDto>? documents)
    {
        if (documents is not null)
        {
            if (documents.Count > MaxListItems)
            {
                errors["Documents"] = [$"A vendor can have at most {MaxListItems} documents"];
            }

            for (var i = 0; i < documents.Count && documents.Count <= MaxListItems; i++)
            {
                var document = documents[i];
                var prefix = $"Documents[{i}]";

                if (document is null)
                {
                    errors[prefix] = ["Document is required"];
                    continue;
                }

                if (PeopleOptions.Match(VendorOptions.DocumentTypes, document.DocumentType) is null)
                {
                    errors[$"{prefix}.DocumentType"] = [$"Document type must be one of: {string.Join(", ", VendorOptions.DocumentTypes)}"];
                }

                AssetMasterSectionValidation.Required(errors, $"{prefix}.DocumentName", document.DocumentName, "Document name", 150);
                PeopleValidation.MaxLength(errors, $"{prefix}.DocumentNumber", document.DocumentNumber, "Document number", 100);

                if (!string.IsNullOrWhiteSpace(document.FileUrl) && !document.FileUrl.Trim().StartsWith('/'))
                {
                    AssetMasterSectionValidation.Url(errors, $"{prefix}.FileUrl", document.FileUrl, "File link");
                }

                if (document.IssueDate is { } issued && document.ExpiryDate is { } expires && expires.Date < issued.Date)
                {
                    errors[$"{prefix}.ExpiryDate"] = ["Expiry date cannot be before the issue date"];
                }
            }
        }
    }

    /// <summary>Basic Information fields every vendor form has.</summary>
    public static void Basics(
        Dictionary<string, string[]> errors,
        string? website,
        string? logo,
        string logoField,
        string? badgeColor,
        string? primaryContact,
        string? email,
        string? phone,
        double? rating)
    {
        AssetMasterSectionValidation.Url(errors, "Website", website, "Website");
        AssetMasterSectionValidation.Image(errors, logoField, logo);
        AssetMasterSectionValidation.HexColor(errors, "BadgeColor", badgeColor, "Badge colour");
        PeopleValidation.MaxLength(errors, "PrimaryContact", primaryContact, "Primary contact", 150);
        ContactValidation.ValidateEmailAndPhone(errors, email, phone, "Phone");
        AssetMasterSectionValidation.Range(errors, "Rating", rating, 0, 5, "Rating");
    }

    public static void ApprovalStatus(Dictionary<string, string[]> errors, string? approvalStatus)
    {
        if (!string.IsNullOrWhiteSpace(approvalStatus)
            && PeopleOptions.Match(VendorOptions.ApprovalStatuses, approvalStatus) is null)
        {
            errors["Settings.ApprovalStatus"] = [$"Approval status must be one of: {string.Join(", ", VendorOptions.ApprovalStatuses)}"];
        }
    }

    public static void ReminderDays(Dictionary<string, string[]> errors, string field, int? days, string label)
    {
        if (days is < 1 or > 365)
        {
            errors[field] = [$"{label} must be between 1 and 365 days"];
        }
    }
}
