using A360.MovementCustody.Domain.Entities;

namespace A360.MovementCustody.Api.Contracts;

/// <summary>New Temporary Transfer (POST) and edit while still Requested (PUT).</summary>
/// <param name="AssetId">Asset _id, registration id or tag (Assets).</param>
/// <param name="TransferType">Inter-site, Intra-site, Department, Project or External.</param>
/// <param name="To">Where the asset goes. Either ids (checked) or the typed text, which is looked up by name.</param>
/// <param name="GenerateGatePass">Missing: on for Inter-site and External transfers.</param>
public sealed record TemporaryTransferRequest(
    string? AssetId,
    string? TransferType,
    TransferDestinationRequest? To,
    TransferBorrowerRequest? Borrower,
    DateTime? StartDate,
    DateTime? ExpectedReturnDate,
    string? Purpose,
    bool? GenerateGatePass = null,
    string? ClientId = null);

/// <param name="Type">Site, Department, Project or External Party; missing: follows the transfer type.</param>
/// <param name="SiteId">Site _id or code (Master Data).</param>
/// <param name="ZoneId">Zone of that site, _id or code (Master Data).</param>
/// <param name="DepartmentId">Department _id or code (Master Data).</param>
/// <param name="ProjectId">Project _id or code (WIP).</param>
/// <param name="PartyId">Supplier / contractor _id or code (Master Data); optional for External Party.</param>
/// <param name="Text">What was typed in "To", e.g. "Central Warehouse › Zone A", "Project Orion", "Al Naboodah Contracting".</param>
public sealed record TransferDestinationRequest(
    string? Type = null,
    string? SiteId = null,
    string? ZoneId = null,
    string? DepartmentId = null,
    string? ProjectId = null,
    string? PartyId = null,
    string? Text = null);

/// <param name="UserId">User id, username or email (User Management); the name and department are taken from there.</param>
/// <param name="Name">Required when no user is given (external borrowers).</param>
public sealed record TransferBorrowerRequest(
    string? UserId = null,
    string? Name = null,
    string? Type = null,
    string? Department = null,
    string? Email = null,
    string? Phone = null,
    string? Company = null);

public sealed record IssueTransferRequest(string? ConditionOut = null, DateTime? IssuedAt = null, string? Remarks = null);

public sealed record InitiateReturnRequest(string? Remarks = null);

public sealed record ReturnTransferRequest(string? ConditionIn = null, DateTime? ReturnedAt = null, string? Remarks = null);

public sealed record CancelTransferRequest(string? Reason);

public sealed record ExtensionRequest(DateTime? NewExpectedReturnDate, string? Reason);

public sealed record ExtensionDecisionRequest(string? Remarks = null);

public sealed record TemporaryTransferResponse(
    string Id,
    string TransferNumber,
    string TransferType,
    string Status,
    string DisplayStatus,
    bool IsOverdue,
    int? DaysRemaining,
    bool ExtensionRequested,
    TransferAsset Asset,
    TransferLocation FromLocation,
    TransferDestination To,
    TransferBorrower Borrower,
    DateTime StartDate,
    DateTime ExpectedReturnDate,
    string Purpose,
    bool GenerateGatePass,
    TransferGatePass? GatePass,
    string MovementId,
    string MovementNumber,
    string MovementType,
    string? MovementStatus,
    string? CurrentApprover,
    string? RequestedBy,
    DateTime? RequestedAt,
    string? ApprovedBy,
    DateTime? ApprovedAt,
    string? RejectionReason,
    string? IssuedBy,
    DateTime? IssuedAt,
    string? ConditionOut,
    DateTime? ReturnInitiatedAt,
    string? ReturnedBy,
    DateTime? ReturnedAt,
    string? ConditionIn,
    string? ReturnRemarks,
    DateTime? CancelledAt,
    string? CancelReason,
    TransferExtension? PendingExtension,
    List<TransferExtension> Extensions,
    DateTime? CreatedAt,
    DateTime? UpdatedAt);

public sealed record TemporaryTransferOptionsResponse(
    IReadOnlyList<string> TransferTypes,
    IReadOnlyList<string> DestinationTypes,
    IReadOnlyList<string> BorrowerTypes,
    IReadOnlyList<string> Statuses,
    IReadOnlyList<string> Conditions,
    IReadOnlyDictionary<string, string> MovementTypeByTransferType,
    IReadOnlyList<string> GatePassByDefaultFor,
    int MaxDurationDays);

public sealed record TemporaryTransferSummaryResponse(
    int ActiveLoans,
    int Overdue,
    int ReturnedThisMonth,
    double? AverageLoanDays,
    int ExtensionsRequested,
    IReadOnlyDictionary<string, int> ByStatus);

/// <summary>What the form shows once an asset is picked: the asset, "From" (its current location) and whether it can go.</summary>
public sealed record TransferAssetSourceResponse(
    TransferAsset Asset,
    string? OperationalStatus,
    TransferLocation FromLocation,
    bool Available,
    IReadOnlyList<string> Blocks);

/// <summary>An entry of the "To" list.</summary>
public sealed record TransferDestinationOption(string Type, string Id, string? Code, string Name, string Label, string? SiteName, string? Status);

/// <summary>An entry of the Borrower / Custodian list.</summary>
public sealed record TransferBorrowerOption(string UserId, string Name, string? Department, string? Email, string? JobTitle);
