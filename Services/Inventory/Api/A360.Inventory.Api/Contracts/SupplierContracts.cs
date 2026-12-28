using System.Net.Mail;
using A360.Inventory.Domain.Entities;

namespace A360.Inventory.Api.Contracts;

/// <summary>
/// The Add / Edit Supplier form. A blank Code gets the next SUP-0001; a contract (dates or number) with a blank
/// Contract No. gets the next CONT-2026-001. Payment terms default to 30 Days, currency to INR.
/// </summary>
public sealed record SaveSupplierRequest(
    string? SupplierName,
    string? Category,
    string? ContactPerson,
    string? Email,
    string? Phone = null,
    string? Address = null,
    string? Status = null,
    string? Code = null,
    string? ContractNo = null,
    string? PaymentTerms = null,
    DateTime? ContractStart = null,
    DateTime? ContractEnd = null,
    string? Currency = null,
    string? Website = null,
    string? Country = null,
    string? SupplierLogo = null,
    IReadOnlyList<SupplierContactDto>? Contacts = null,
    string? Notes = null,
    double? Quality = null,
    double? Price = null,
    double? Rating = null)
{
    public Dictionary<string, string[]> Validate()
    {
        var errors = Text.Errors();
        errors.Require(nameof(SupplierName), SupplierName);
        errors.Require(nameof(Category), Category, 100);
        errors.Require(nameof(ContactPerson), ContactPerson, 120);
        errors.Require(nameof(Email), Email, 200);
        if (Text.Clean(Email) is { } email && !IsEmail(email)) errors[nameof(Email)] = ["Email is not a valid address."];
        if (Text.Clean(Phone) is { } phone && (phone.Length > 30 || phone.Any(c => !(char.IsDigit(c) || c is '+' or ' ' or '-' or '(' or ')'))))
        {
            errors[nameof(Phone)] = ["Phone may hold digits, spaces, +, - and brackets (at most 30)."];
        }

        if (Text.Clean(Address) is { Length: > 500 }) errors[nameof(Address)] = ["Address must be at most 500 characters."];
        if (Text.Clean(Status) is { } s && !SupplierStatuses.All.Any(v => Text.Is(v, s))) errors[nameof(Status)] = [$"Status must be one of: {string.Join(", ", SupplierStatuses.All)}."];
        if (Text.Clean(Code) is { Length: > 30 }) errors[nameof(Code)] = ["Code must be at most 30 characters."];
        if (Text.Clean(ContractNo) is { Length: > 40 }) errors[nameof(ContractNo)] = ["Contract No. must be at most 40 characters."];
        if (Text.Clean(PaymentTerms) is { Length: > 40 }) errors[nameof(PaymentTerms)] = ["Payment Terms must be at most 40 characters."];
        if (ContractStart is { } start && ContractEnd is { } end && end.Date < start.Date) errors[nameof(ContractEnd)] = ["Contract End cannot be before Contract Start."];
        if (Text.Clean(Currency) is { } c && (c.Length != 3 || !c.All(char.IsLetter))) errors[nameof(Currency)] = ["Currency is a 3-letter code, e.g. INR."];
        if (Quality is { } quality && !(quality is >= 0 and <= 100)) errors[nameof(Quality)] = ["Quality must be between 0 and 100 percent."];
        if (Price is { } price && !(price is >= 0 and <= 100)) errors[nameof(Price)] = ["Price must be between 0 and 100 percent."];
        if (Rating is { } rating && !(rating is >= 0 and <= 5)) errors[nameof(Rating)] = ["Rating must be between 0 and 5."];
        foreach (var (contact, i) in (Contacts ?? []).Select((x, i) => (x, i)))
        {
            if (Text.Clean(contact.Name) is null) errors[$"Contacts[{i}].Name"] = ["Contact name is required."];
            if (Text.Clean(contact.Email) is { } e && !IsEmail(e)) errors[$"Contacts[{i}].Email"] = ["Email is not a valid address."];
        }

        return errors;
    }

    private static bool IsEmail(string text) => MailAddress.TryCreate(text, out var a) && a.Address == text && text.Contains('.');
}

public sealed record SupplierContactDto(string? Name, string? Designation = null, string? Phone = null, string? Email = null, bool? IsPrimary = null);

public sealed record SupplierStatusRequest(string? Status, string? Reason = null);

/// <param name="ContractState">No Contract, Not Started, Active, Expiring Soon (within the Settings' window) or Expired.</param>
/// <param name="Quality">Quality (Defect Free), percent, as entered.</param>
/// <param name="Price">Price Competitiveness, percent, as entered.</param>
/// <param name="SpendYtd">This and the next two are filled on the list and the detail panel, null elsewhere.</param>
/// <param name="OnTimeDelivery">Null too when nothing was delivered yet this year.</param>
public sealed record SupplierResponse(
    string Id,
    string Code,
    string SupplierName,
    string? Category,
    string Status,
    string? ContactPerson,
    string? Phone,
    string? Email,
    string? Address,
    string? Website,
    string? Country,
    string? SupplierLogo,
    string? ContractNo,
    string? PaymentTerms,
    DateTime? ContractStart,
    DateTime? ContractEnd,
    string? Currency,
    string ContractState,
    int? ContractDaysLeft,
    IReadOnlyList<SupplierContact> Contacts,
    string? Notes,
    int SuppliedItems,
    string? CreatedBy,
    DateTime? CreatedAt,
    string? UpdatedBy,
    DateTime? UpdatedAt,
    double? Rating = null,
    double? Quality = null,
    double? Price = null,
    double? SpendYtd = null,
    int? TotalOrders = null,
    double? OnTimeDelivery = null);

/// <summary>The detail panel: Overview, Spend Summary and recent activity.</summary>
public sealed record SupplierDetail(SupplierResponse Supplier, SupplierSpend Spend, IReadOnlyList<SupplierActivity> RecentActivity,
    IReadOnlyList<SupplierTrendPoint> Trend);

/// <summary>One of the last 12 months of the performance trend.</summary>
/// <param name="OnTime">Percent delivered on time that month; null with no delivery.</param>
/// <param name="Quality">The quality figure in force at the end of the month; null before the first was entered.</param>
public sealed record SupplierTrendPoint(string Month, double? OnTime, double? Quality);

/// <summary>A row of the Purchase Orders tab: a purchase request, or stock received against an order number that has none here.</summary>
/// <param name="Status">Open, Partially Received or Received.</param>
public sealed record SupplierOrderRow(string Number, DateTime Date, int Items, double Amount, string Status, string Source, DateTime? RequiredBy);

/// <param name="SpendYtd">Receipts from the supplier this calendar year (stock ledger, reversals excluded).</param>
/// <param name="TotalOrders">Purchase requests (not cancelled) with a line for the supplier this year.</param>
/// <param name="OnTimeDelivery">Share of received purchase requests received by their Required By date; null with none received.</param>
public sealed record SupplierSpend(string Currency, double SpendYtd, double SpendLastYear, int Receipts, int TotalOrders, int OpenOrders, int Delivered, int OnTime,
    double? OnTimeDelivery, DateTime? LastReceiptAt, IReadOnlyList<MonthlySpend> Monthly);

public sealed record MonthlySpend(string Month, double Amount);

public sealed record SupplierActivity(DateTime At, string Type, string Reference, string? ItemCode, double? Quantity, double? Amount, string? Status);

public sealed record SuppliedItem(string ItemId, string ItemCode, string ItemName, string? Category, string Uom, bool Preferred, double UnitCost, double LastPrice,
    double QuantityReceived, DateTime? LastReceivedAt, double OnHand, int? LeadDays = null);

/// <summary>The tiles.</summary>
public sealed record SupplierSummary(int TotalSuppliers, int ActiveSuppliers, int WithContract, int ContractsExpiring, int ContractsExpired, int OnHold, int Inactive,
    int Blacklisted, double TotalSpendYtd = 0);

public sealed record SupplierFormOptions(string NextCode, string NextContractNo, IReadOnlyList<string> Categories, IReadOnlyList<string> Statuses,
    IReadOnlyList<string> PaymentTerms, IReadOnlyList<string> Currencies, IReadOnlyList<string> ContractStates, string DefaultPaymentTerms, string DefaultCurrency);
