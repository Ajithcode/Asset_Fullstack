using A360.Inventory.Domain.Entities;

namespace A360.Inventory.Api.Contracts;

/// <summary>
/// A material request against a work order (Source WO: ReferenceNo WO-0032, AssetJob) or a WIP job (Source WIP:
/// ReferenceNo WIP-000352, Stage, WorkCell). PostAs Issue or Reservation (default Issue). The warehouse / bin / batch
/// to take it from are picked from the stock when left blank. ExternalReference makes a retried call return the
/// first request.
/// </summary>
public sealed record SaveMaterialRequest(
    string? Source,
    string? ReferenceNo,
    string? ItemId,
    double? Quantity,
    string? PostAs = null,
    string? ReferenceId = null,
    string? AssetJob = null,
    string? Stage = null,
    string? WorkCell = null,
    string? ItemCode = null,
    string? WarehouseId = null,
    string? BinId = null,
    string? BatchNo = null,
    DateTime? RequiredBy = null,
    string? RequestedBy = null,
    string? Remarks = null,
    string? ExternalReference = null)
{
    public Dictionary<string, string[]> Validate()
    {
        var errors = Text.Errors();
        if (IntegrationSources.Parse(Source) is null) errors[nameof(Source)] = ["Source must be WO or WIP."];
        errors.Require(nameof(ReferenceNo), ReferenceNo, 60);
        if (Text.Clean(ItemId) is null && Text.Clean(ItemCode) is null) errors[nameof(ItemId)] = ["Item is required."];
        if (Quantity is not > 0) errors[nameof(Quantity)] = ["Quantity must be more than zero."];
        if (Text.Clean(PostAs) is { } p && !MaterialPostTypes.All.Any(v => Text.Is(v, p))) errors[nameof(PostAs)] = ["Posts must be Issue or Reservation."];
        foreach (var (name, value) in new[] { (nameof(AssetJob), AssetJob), (nameof(Stage), Stage), (nameof(WorkCell), WorkCell), (nameof(RequestedBy), RequestedBy) })
        {
            if (Text.Clean(value) is { Length: > 120 }) errors[name] = [$"{name} must be at most 120 characters."];
        }

        if (Text.Clean(Remarks) is { Length: > 500 }) errors[nameof(Remarks)] = ["Remarks must be at most 500 characters."];
        return errors;
    }
}

public sealed record DecideMaterialRequest(string? Comment);

/// <summary>Issue (part of) an approved Reservation request to the work order / job.</summary>
public sealed record IssueMaterialRequest(double? Quantity, string? PostedBy = null, string? Remarks = null);

/// <summary>
/// Posts directly against a work order / WIP job (what Maintenance and WIP call): Issue, Consumption or Return
/// (unused material back to stock). A return with no warehouse goes back where the last issue to that WO / job came
/// from. ExternalReference makes a retry safe.
/// </summary>
public sealed record PostIntegrationTransaction(
    string? Source,
    string? ReferenceNo,
    string? TransactionType,
    string? ItemId,
    double? Quantity,
    string? ItemCode = null,
    string? ReferenceId = null,
    string? WarehouseId = null,
    string? BinId = null,
    string? BatchNo = null,
    string? PostedBy = null,
    string? Remarks = null,
    string? ExternalReference = null,
    DateTime? TransactionDate = null);

public sealed record MaterialRequestResponse(
    string Id,
    string RequestNumber,
    string Source,
    string ReferenceNo,
    string? ReferenceId,
    string? AssetJob,
    string? Stage,
    string? WorkCell,
    string? StageWorkCell,
    string ItemId,
    string ItemCode,
    string? ItemName,
    string? Uom,
    double Quantity,
    double UnitCost,
    double Value,
    string PostAs,
    string? WarehouseId,
    string? BinId,
    string? BatchNo,
    DateTime? RequiredBy,
    string? RequestedBy,
    DateTime RequestDate,
    string Status,
    string? DecidedBy,
    DateTime? DecidedAt,
    string? DecisionComment,
    string? TransactionId,
    string? TransactionNumber,
    string? ReservationId,
    string? ReservationNumber,
    string? Remarks,
    IReadOnlyList<string> Actions,
    bool PostingPending)
{
    public static MaterialRequestResponse From(MaterialRequest r)
    {
        var stageCell = string.Join(" · ", new[] { r.Stage, r.WorkCell }.Where(x => !string.IsNullOrWhiteSpace(x)));
        IReadOnlyList<string> actions = r.RequestStatus switch
        {
            MaterialRequestStatuses.Pending => ["Approve", "Reject", "Edit", "Delete"],
            MaterialRequestStatuses.Rejected => ["Delete"],
            _ when r.PostingPending => ["Complete", "Delete"],
            _ when r.ReservationId is not null => ["Issue"],
            _ => [],
        };
        return new(r.Id, r.RequestNumber, r.Source, r.ReferenceNumber, r.ReferenceId, r.AssetJob, r.Stage, r.WorkCell, stageCell.Length == 0 ? null : stageCell,
            r.ItemId, r.ItemCode, r.ItemName, r.Uom, r.Quantity, Math.Round(r.UnitCost, 2), Math.Round(r.Quantity * r.UnitCost, 2), r.PostAs, r.WarehouseId, r.BinId,
            r.BatchNo, r.RequiredBy, r.RequestedBy, r.RequestDate, r.RequestStatus, r.DecidedBy, r.DecidedAt, r.DecisionComment, r.TransactionId, r.TransactionNumber,
            r.ReservationId, r.ReservationNumber, r.Remarks, actions, r.PostingPending);
    }
}

/// <summary>One row of Integration Transactions: a ledger entry or a reservation against a WO / WIP job.</summary>
/// <param name="Kind">Transaction or Reservation (which id it is); Held or Request for a Pending one, which has moved no stock yet.</param>
public sealed record IntegrationTransactionRow(
    string Id,
    string Kind,
    DateTime Date,
    string Source,
    string ReferenceNo,
    string TransactionType,
    string? Number,
    string ItemId,
    string? ItemCode,
    string? ItemName,
    double Quantity,
    string? Uom,
    double UnitCost,
    double Total,
    string Status,
    string? Location,
    string? PostedBy,
    string? RequestNumber,
    string? Remarks);

public sealed record IntegrationTransactionPage(IReadOnlyList<IntegrationTransactionRow> Items, long Total, int Page, int PageSize, int TotalPages,
    double TotalValue, DateTime? From, DateTime? To);

public sealed record ConsumptionRow(string Id, DateTime Date, string Source, string ReferenceNo, string? ItemCode, string? ItemName, string? PostedBy, double Quantity,
    string? Uom, double Total, string Status);

/// <summary>Consumption History: totals against work orders and WIP (reversed consumption excluded).</summary>
public sealed record ConsumptionHistory(double TotalConsumption, double AgainstWorkOrders, double AgainstWip, string Currency, IReadOnlyList<ConsumptionRow> Items,
    long Total, int Page, int PageSize);

/// <summary>Tab badges and headline figures.</summary>
public sealed record IntegrationSummary(int PendingWoRequests, int PendingWipRequests, int OpenReservations, int TransactionsLast30Days, double IssuedValueLast30Days,
    double ConsumedValueLast30Days, double ReturnedValueLast30Days);

public sealed record IntegrationFormOptions(IReadOnlyList<string> Sources, IReadOnlyList<string> TransactionTypes, IReadOnlyList<string> Statuses,
    IReadOnlyList<string> RequestStatuses, IReadOnlyList<string> PostTypes, IReadOnlyList<Option> Items, IReadOnlyList<Option> Warehouses, DateTime DefaultFrom,
    DateTime DefaultTo);
