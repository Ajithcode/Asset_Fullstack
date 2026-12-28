using System.Text.Json.Serialization;
using A360.MasterDataManagement.Domain.ValueObjects;

namespace A360.MasterDataManagement.Api.Contracts;

// Tabs shared by the vendor masters (Supplier, Service Provider, AMC Vendor).

public static class VendorOptions
{
    public static readonly string[] PaymentTerms =
        ["Advance", "Cash on Delivery", "Net 15", "Net 30", "Net 45", "Net 60", "Net 90"];

    public static readonly string[] DocumentTypes =
        ["Trade License", "Tax Certificate", "ISO Certificate", "Insurance", "Contract", "Certification",
            "Trade Licence", "VAT Certificate", "Bank Letter", "Other"];

    public static readonly string[] ApprovalStatuses = ["Pending", "Approved", "Suspended", "Blacklisted"];

    public static readonly string[] BadgeColors =
        ["#1E88E5", "#00897B", "#EF6C00", "#8E24AA", "#E53935", "#0288D1", "#43A047", "#F4511E", "#546E7A", "#AB47BC"];

    /// <summary>Documents expiring within this many days are flagged when the vendor sets no reminder.</summary>
    public const int DefaultExpiryReminderDays = 30;
}

public sealed record VendorAddressDto(
    string? AddressLine1,
    string? AddressLine2,
    string? City,
    string? State,
    string? PostalCode,
    string? AlternatePhone,
    string? Fax,
    string? Country = null)
{
    /// <summary>The screens' names for the two address lines.</summary>
    public string? Line1 { get => AddressLine1; init { AddressLine1 ??= value; FromScreen = true; } }

    public string? Line2 { get => AddressLine2; init { AddressLine2 ??= value; FromScreen = true; } }

    // The screens do not show the fax, and send the alternate phone next to the address.
    private bool FromScreen { get; init; }

    public VendorAddress ToEntity(VendorAddress? existing = null)
    {
        var hidden = FromScreen ? existing : null;

        return new VendorAddress
        {
            AddressLine1 = AssetMasterText.TrimOrNull(AddressLine1),
            AddressLine2 = AssetMasterText.TrimOrNull(AddressLine2),
            City = AssetMasterText.TrimOrNull(City),
            State = AssetMasterText.TrimOrNull(State),
            PostalCode = AssetMasterText.TrimOrNull(PostalCode),
            Country = AssetMasterText.TrimOrNull(Country),
            AlternatePhone = AssetMasterText.TrimOrNull(AlternatePhone) ?? hidden?.AlternatePhone,
            Fax = AssetMasterText.TrimOrNull(Fax) ?? hidden?.Fax
        };
    }

    public static VendorAddressDto? FromEntity(VendorAddress? entity)
    {
        return entity is null
            ? null
            : new VendorAddressDto(entity.AddressLine1, entity.AddressLine2, entity.City, entity.State,
                entity.PostalCode, entity.AlternatePhone, entity.Fax, entity.Country);
    }
}

/// <summary>A contact person. Send its Id to keep an existing one; leave it out for a new one.</summary>
public sealed record VendorContactDto(
    string? Id,
    string? Name,
    string? Designation,
    string? Email,
    string? Phone)
{
    public static List<VendorContact> ToEntities(IEnumerable<VendorContactDto>? contacts, IEnumerable<VendorContact>? existing = null)
    {
        var saved = existing?.ToList() ?? [];
        var existingIds = saved.Select(contact => contact.Id).ToHashSet();

        return (contacts ?? [])
            .Select(contact => new VendorContact
            {
                Id = AssetMasterText.KeepOrNewId(contact.Id, existingIds),
                Name = contact.Name!.Trim(),
                Designation = AssetMasterText.TrimOrNull(contact.Designation),
                Email = AssetMasterText.TrimOrNull(contact.Email),
                Phone = AssetMasterText.TrimOrNull(contact.Phone),
                IsPrimary = WasPrimary(contact, saved)
            })
            .ToList();
    }

    // Inventory's supplier screen marks one contact as primary and saves contacts without an id: match by id, else by name.
    private static bool WasPrimary(VendorContactDto contact, List<VendorContact> saved)
    {
        var match = saved.FirstOrDefault(s => !string.IsNullOrEmpty(s.Id) && s.Id == contact.Id)
            ?? saved.FirstOrDefault(s => string.IsNullOrEmpty(s.Id)
                && string.Equals(s.Name?.Trim(), contact.Name?.Trim(), StringComparison.OrdinalIgnoreCase));
        return match?.IsPrimary ?? false;
    }

    public static List<VendorContactDto> FromEntities(IEnumerable<VendorContact>? contacts)
    {
        return (contacts ?? [])
            .Select(contact => new VendorContactDto(contact.Id, contact.Name, contact.Designation, contact.Email, contact.Phone))
            .ToList();
    }
}

/// <summary>
/// A document. Send its Id to keep an existing one; leave it out for a new one.
/// In responses, ExpiryState is "Expired", "Expiring Soon" or "Valid" (null without an expiry date).
/// </summary>
public sealed record VendorDocumentDto(
    string? Id,
    string? DocumentType,
    string? DocumentName,
    string? DocumentNumber,
    string? FileUrl,
    DateTime? IssueDate,
    DateTime? ExpiryDate,
    string? ExpiryState = null)
{
    /// <summary>The screens' names for DocumentName, DocumentType and ExpiryDate.</summary>
    public string? Name { get => DocumentName; init { DocumentName ??= value; FromScreen = true; } }

    public string? Type { get => DocumentType; init { DocumentType ??= value ?? "Other"; FromScreen = true; } }

    [JsonConverter(typeof(CalendarDateConverter))]
    public DateTime? Expiry { get => ExpiryDate; init { ExpiryDate ??= value; FromScreen = true; } }

    private bool FromScreen { get; init; }

    public static List<VendorDocument> ToEntities(IEnumerable<VendorDocumentDto>? documents, IEnumerable<VendorDocument>? existing = null)
    {
        var stored = existing?.ToList() ?? [];
        var existingIds = stored.Select(document => document.Id).ToHashSet();

        return (documents ?? [])
            .Select(document =>
            {
                var known = document.FromScreen && string.IsNullOrWhiteSpace(document.Id)
                    ? ScreenText.Take(stored, document.DocumentName, entry => entry.DocumentName)
                    : null;

                return known is null ? document : document with
                {
                    Id = known.Id,
                    DocumentNumber = document.DocumentNumber ?? known.DocumentNumber,
                    FileUrl = document.FileUrl ?? known.FileUrl,
                    IssueDate = document.IssueDate ?? known.IssueDate
                };
            })
            .Select(document => new VendorDocument
            {
                Id = AssetMasterText.KeepOrNewId(document.Id, existingIds),
                DocumentType = PeopleOptions.Match(VendorOptions.DocumentTypes, document.DocumentType)!,
                DocumentName = document.DocumentName!.Trim(),
                DocumentNumber = AssetMasterText.TrimOrNull(document.DocumentNumber),
                FileUrl = AssetMasterText.TrimOrNull(document.FileUrl),
                IssueDate = document.IssueDate?.Date,
                ExpiryDate = document.ExpiryDate?.Date
            })
            .ToList();
    }

    public static List<VendorDocumentDto> FromEntities(IEnumerable<VendorDocument>? documents, int reminderDays)
    {
        var today = DateTime.UtcNow.Date;

        return (documents ?? [])
            .Select(document => new VendorDocumentDto(
                document.Id,
                document.DocumentType,
                document.DocumentName,
                document.DocumentNumber,
                document.FileUrl,
                document.IssueDate,
                document.ExpiryDate,
                document.ExpiryDate is not { } expiry ? null
                    : expiry.Date < today ? "Expired"
                    : expiry.Date <= today.AddDays(reminderDays) ? "Expiring Soon"
                    : "Valid"))
            .ToList();
    }
}
