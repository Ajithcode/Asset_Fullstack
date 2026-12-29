using MongoDB.Driver;
using A360.Inventory.Api.Contracts;
using A360.Inventory.Domain.Entities;
using A360.Inventory.Repository.Repositories;

namespace A360.Inventory.Api.Ledger;

/// <summary>The result of a document action: the document, or the response that refused it.</summary>
public sealed record DocumentResult(StockDocument? Document, IResult? Problem, int Status = 0, string? Message = null, object? Detail = null)
{
    public static DocumentResult Refused(int status, string message, object? detail = null) =>
        new(null, Results.Json(detail is null ? new { message } : new { message, detail }, statusCode: status), status, message, detail);

    public static DocumentResult Invalid(Dictionary<string, string[]> errors) => new(null, Results.ValidationProblem(errors));
}

/// <summary>
/// Stock Management documents (Receipt, Issue, Transfer, Adjustment, Reservation): drafting, the approval workflow,
/// and posting. Posting writes one ledger entry (or ledger reservation) per line and bin; if any line is refused,
/// what was already posted is reversed, so a document moves all of its stock or none.
/// </summary>
public sealed class StockDocuments(
    IStockDocumentRepository documents,
    IWarehouseRepository warehouses,
    IInventoryStoreRepository stores,
    IStorageBinRepository bins,
    IStockBalanceRepository balances,
    IStockReservationRepository reservations,
    IInventoryItemRepository items,
    StockLedger ledger,
    InventoryNumbers numbers,
    InventoryPreferences preferences,
    IStockReturnRepository returns,
    IItemBatchRepository batches)
{
    /// <summary>SourceModule of the ledger entries and reservations documents make.</summary>
    public const string SourceModule = "Inventory Stock Management";

    // ================================================================ drafting

    public async Task<DocumentResult> CreateAsync(string kind, SaveStockDocumentRequest request, InventoryActor actor, CancellationToken ct)
    {
        var clientId = actor.ClientFor(request.ClientId);
        var document = new StockDocument
        {
            Kind = kind, ClientId = clientId, TenantId = actor.TenantId, CreatedBy = actor.UserName, CreatedAt = DateTime.UtcNow,
            DocumentStatus = StockDocumentStatuses.Draft,
        };

        var problem = await ApplyAsync(document, request, actor, ct);
        if (problem is not null) return problem;

        document.DocumentNumber = await numbers.DocumentAsync(kind, clientId, ct);
        document.History.Add(Event("Created", actor));
        await documents.CreateAsync(document, ct);
        return await FollowUpAsync(document, request.Action, actor, ct);
    }

    /// <summary>Edits a Draft (or Rejected, which goes back to Draft) document.</summary>
    public async Task<DocumentResult> UpdateAsync(string kind, string id, SaveStockDocumentRequest request, InventoryActor actor, CancellationToken ct)
    {
        var document = await FindAsync(kind, id, actor, ct);
        if (document is null) return DocumentResult.Refused(404, $"Stock {kind.ToLowerInvariant()} not found.");
        if (!StockDocumentStatuses.IsEditable(document.DocumentStatus))
        {
            return DocumentResult.Refused(409, $"{document.DocumentNumber} is {document.DocumentStatus} and can no longer be edited.");
        }

        var problem = await ApplyAsync(document, request, actor, ct);
        if (problem is not null) return problem;

        if (document.DocumentStatus == StockDocumentStatuses.Rejected) document.DocumentStatus = StockDocumentStatuses.Draft;
        document.History.Add(Event("Edited", actor));
        await SaveAsync(document, actor, ct);
        return await FollowUpAsync(document, request.Action, actor, ct);
    }

    /// <summary>Deletes a document that never moved stock (Draft, Rejected or Cancelled).</summary>
    public async Task<DocumentResult> DeleteAsync(string kind, string id, InventoryActor actor, CancellationToken ct)
    {
        var document = await FindAsync(kind, id, actor, ct);
        if (document is null) return DocumentResult.Refused(404, $"Stock {kind.ToLowerInvariant()} not found.");
        if (!StockDocumentStatuses.IsEditable(document.DocumentStatus) && document.DocumentStatus != StockDocumentStatuses.Cancelled)
        {
            return DocumentResult.Refused(409, document.DocumentStatus switch
            {
                StockDocumentStatuses.Posted => $"{document.DocumentNumber} is posted to the stock ledger and cannot be deleted. Reverse it instead.",
                StockDocumentStatuses.Reserved => $"{document.DocumentNumber} is holding stock. Release or cancel it first.",
                StockDocumentStatuses.PendingApproval => $"{document.DocumentNumber} is awaiting approval. Cancel or reject it first.",
                _ => $"{document.DocumentNumber} is {document.DocumentStatus} and is kept for the record.",
            });
        }

        await documents.DeleteAsync(id, ct);
        return new DocumentResult(document, null);
    }

    public async Task<StockDocument?> FindAsync(string kind, string id, InventoryActor actor, CancellationToken ct)
    {
        var document = await documents.GetByIdAsync(id, ct);
        return actor.CanSee(document) && document!.Kind == kind ? document : null;
    }

    private async Task<DocumentResult> FollowUpAsync(StockDocument document, string? action, InventoryActor actor, CancellationToken ct)
    {
        var key = new string((Text.Clean(action) ?? "draft").Where(char.IsLetter).ToArray()).ToLowerInvariant();
        var result = key switch
        {
            "post" or "postreceipt" or "postissue" => await PostAsync(document.Kind, document.Id, actor, ct),
            "submit" or "submitforapproval" or "submitreservation" => await SubmitAsync(document.Kind, document.Id, actor, ct),
            _ => new DocumentResult(document, null),
        };
        if (result.Problem is null || result.Message is null) return result;

        // The form was saved; say so, so the screen can reopen the draft.
        var verb = key.StartsWith("post") ? "posted" : "submitted";
        return new DocumentResult(document, Results.Json(new
        {
            message = $"{document.DocumentNumber} was saved as a draft but not {verb}: {result.Message}",
            documentId = document.Id,
            documentNumber = document.DocumentNumber,
            detail = result.Detail,
        }, statusCode: result.Status), result.Status, result.Message, result.Detail);
    }

    // ================================================================ workflow

    /// <summary>
    /// Submit for Approval: Draft / Rejected → Pending Approval, once every line can be met. When Settings switch approval
    /// off for transfers, adjustments or reservations, submitting one approves it and moves (or holds) its stock at once.
    /// </summary>
    public async Task<DocumentResult> SubmitAsync(string kind, string id, InventoryActor actor, CancellationToken ct)
    {
        var document = await FindAsync(kind, id, actor, ct);
        if (document is null) return DocumentResult.Refused(404, $"Stock {kind.ToLowerInvariant()} not found.");
        if (!StockDocumentStatuses.IsEditable(document.DocumentStatus))
        {
            return DocumentResult.Refused(409, $"{document.DocumentNumber} is {document.DocumentStatus}; only a draft can be submitted.");
        }

        var settings = await preferences.GetAsync(document.ClientId, ct);
        if (kind == StockDocumentKinds.Adjustment && settings.StockAdjustment.RequireLineRemarks
            && document.Lines.Where(l => l.Remarks is null).Select(l => l.ItemCode).ToList() is { Count: > 0 } silent)
        {
            return DocumentResult.Refused(400, $"Give a remark on every line: {string.Join(", ", silent)}.");
        }

        var (_, problem) = await PlanAsync(document, ct);
        if (problem is not null) return problem;

        var needsApproval = kind switch
        {
            StockDocumentKinds.Transfer => settings.StockTransfer.RequireApproval,
            StockDocumentKinds.Adjustment => settings.StockAdjustment.RequireApproval,
            StockDocumentKinds.Reservation => settings.Reservation.RequireApproval,
            _ => true,
        };
        if (!needsApproval)
        {
            var submitted = Event("Submitted", actor);
            document.History.Add(submitted);
            var moved = await MoveStockAsync(document, "Approved", "Approval is switched off in Settings", actor, ct);
            if (moved.Problem is null) return moved;
            document.History.Remove(submitted);
            await SaveAsync(document, actor, ct);
            return moved;
        }

        document.DocumentStatus = StockDocumentStatuses.PendingApproval;
        document.History.Add(Event("Submitted", actor));
        await SaveAsync(document, actor, ct);
        return new DocumentResult(document, null);
    }

    /// <summary>
    /// Approve: Pending Approval → Posted (stock moves), or for a reservation → Reserved (stock is held). For a posted and
    /// verified receipt: Inventory's sign-off, the last step of its workflow.
    /// </summary>
    public async Task<DocumentResult> ApproveAsync(string kind, string id, string? comment, InventoryActor actor, CancellationToken ct)
    {
        var document = await FindAsync(kind, id, actor, ct);
        if (document is null) return DocumentResult.Refused(404, $"Stock {kind.ToLowerInvariant()} not found.");
        if (kind == StockDocumentKinds.Receipt && document.DocumentStatus == StockDocumentStatuses.Posted)
        {
            if (document.SignedOffAt is not null) return DocumentResult.Refused(409, $"{document.DocumentNumber} is already approved.");
            if (document.VerifiedAt is null) return DocumentResult.Refused(409, $"{document.DocumentNumber} has to be verified before it is approved.");
            (document.SignedOffAt, document.SignedOffBy) = (DateTime.UtcNow, actor.UserName);
            document.History.Add(Event("Approved", actor, comment));
            await SaveAsync(document, actor, ct);
            return new DocumentResult(document, null);
        }

        if (document.DocumentStatus != StockDocumentStatuses.PendingApproval)
        {
            return DocumentResult.Refused(409, $"{document.DocumentNumber} is {document.DocumentStatus}; only a document awaiting approval can be approved.");
        }

        return await MoveStockAsync(document, "Approved", comment, actor, ct);
    }

    /// <summary>The supervisor's check of a posted receipt, before Inventory approves it. Stock is already in.</summary>
    public async Task<DocumentResult> VerifyAsync(string id, string? comment, InventoryActor actor, CancellationToken ct)
    {
        var document = await FindAsync(StockDocumentKinds.Receipt, id, actor, ct);
        if (document is null) return DocumentResult.Refused(404, "Stock receipt not found.");
        if (document.DocumentStatus != StockDocumentStatuses.Posted) return DocumentResult.Refused(409, $"{document.DocumentNumber} is {document.DocumentStatus}; only a posted receipt can be verified.");
        if (document.VerifiedAt is not null) return DocumentResult.Refused(409, $"{document.DocumentNumber} is already verified.");
        (document.VerifiedAt, document.VerifiedBy) = (DateTime.UtcNow, actor.UserName);
        document.History.Add(Event("Verified", actor, comment));
        await SaveAsync(document, actor, ct);
        return new DocumentResult(document, null);
    }

    /// <summary>GRN (Inbound): Pending QC → Inspected → Completed.</summary>
    public async Task<DocumentResult> AdvanceGrnAsync(string id, string? comment, InventoryActor actor, CancellationToken ct)
    {
        var document = await FindAsync(StockDocumentKinds.Receipt, id, actor, ct);
        if (document is null) return DocumentResult.Refused(404, "Stock receipt not found.");
        if (document.DocumentStatus != StockDocumentStatuses.Posted) return DocumentResult.Refused(409, $"{document.DocumentNumber} is {document.DocumentStatus}; only a posted receipt has a GRN.");
        if (document.GrnStatus == GrnStatuses.Completed) return DocumentResult.Refused(409, $"The GRN of {document.DocumentNumber} is already Completed.");
        document.GrnStatus = document.GrnStatus == GrnStatuses.Inspected ? GrnStatuses.Completed : GrnStatuses.Inspected;
        document.History.Add(Event($"GRN {document.GrnStatus}", actor, comment));
        await SaveAsync(document, actor, ct);
        return new DocumentResult(document, null);
    }

    public async Task<DocumentResult> RejectAsync(string kind, string id, string? comment, InventoryActor actor, CancellationToken ct)
    {
        var document = await FindAsync(kind, id, actor, ct);
        if (document is null) return DocumentResult.Refused(404, $"Stock {kind.ToLowerInvariant()} not found.");
        if (document.DocumentStatus != StockDocumentStatuses.PendingApproval)
        {
            return DocumentResult.Refused(409, $"{document.DocumentNumber} is {document.DocumentStatus}; only a document awaiting approval can be rejected.");
        }

        document.DocumentStatus = StockDocumentStatuses.Rejected;
        document.History.Add(Event("Rejected", actor, comment));
        await SaveAsync(document, actor, ct);
        return new DocumentResult(document, null);
    }

    /// <summary>Withdraw: a document awaiting approval goes back to Draft, so that it can be edited again.</summary>
    public async Task<DocumentResult> WithdrawAsync(string kind, string id, InventoryActor actor, CancellationToken ct)
    {
        var document = await FindAsync(kind, id, actor, ct);
        if (document is null) return DocumentResult.Refused(404, $"Stock {kind.ToLowerInvariant()} not found.");
        if (document.DocumentStatus != StockDocumentStatuses.PendingApproval)
        {
            return DocumentResult.Refused(409, $"{document.DocumentNumber} is {document.DocumentStatus}; only a document awaiting approval can be withdrawn.");
        }

        document.DocumentStatus = StockDocumentStatuses.Draft;
        document.History.Add(Event("Withdrawn", actor));
        await SaveAsync(document, actor, ct);
        return new DocumentResult(document, null);
    }

    /// <summary>Post Receipt / Post Issue: a Draft receipt or issue goes straight to the ledger (other documents are approved).</summary>
    public async Task<DocumentResult> PostAsync(string kind, string id, InventoryActor actor, CancellationToken ct)
    {
        var document = await FindAsync(kind, id, actor, ct);
        if (document is null) return DocumentResult.Refused(404, $"Stock {kind.ToLowerInvariant()} not found.");
        if (StockDocumentKinds.Of(kind).NeedsApproval)
        {
            return DocumentResult.Refused(409, $"A stock {kind.ToLowerInvariant()} needs approval: submit it, and it is posted when approved.");
        }

        if (!StockDocumentStatuses.IsEditable(document.DocumentStatus))
        {
            return DocumentResult.Refused(409, $"{document.DocumentNumber} is {document.DocumentStatus}; only a draft can be posted.");
        }

        return await MoveStockAsync(document, "Posted", null, actor, ct);
    }

    /// <summary>Cancel: a document that has not moved stock is cancelled; a reservation holding stock lets it go first.</summary>
    public async Task<DocumentResult> CancelAsync(string kind, string id, string? comment, InventoryActor actor, CancellationToken ct)
    {
        var document = await FindAsync(kind, id, actor, ct);
        if (document is null) return DocumentResult.Refused(404, $"Stock {kind.ToLowerInvariant()} not found.");

        if (document.DocumentStatus == StockDocumentStatuses.Reserved)
        {
            var released = await ReleaseHeldAsync(document, comment ?? "Reservation cancelled", actor, ct);
            if (released is not null) return released;
        }
        else if (!StockDocumentStatuses.IsEditable(document.DocumentStatus) && document.DocumentStatus != StockDocumentStatuses.PendingApproval)
        {
            return DocumentResult.Refused(409, document.DocumentStatus == StockDocumentStatuses.Posted
                ? $"{document.DocumentNumber} is posted; reverse it instead of cancelling."
                : $"{document.DocumentNumber} is {document.DocumentStatus} and cannot be cancelled.");
        }

        document.DocumentStatus = StockDocumentStatuses.Cancelled;
        document.History.Add(Event("Cancelled", actor, comment));
        await SaveAsync(document, actor, ct);
        return new DocumentResult(document, null);
    }

    /// <summary>Reverse a posted document: every ledger entry it made is reversed (stock goes back to where it was).</summary>
    public async Task<DocumentResult> ReverseAsync(string kind, string id, string? reason, InventoryActor actor, CancellationToken ct)
    {
        var document = await FindAsync(kind, id, actor, ct);
        if (document is null) return DocumentResult.Refused(404, $"Stock {kind.ToLowerInvariant()} not found.");
        if (document.DocumentStatus != StockDocumentStatuses.Posted)
        {
            return DocumentResult.Refused(409, $"{document.DocumentNumber} is {document.DocumentStatus}; only a posted document can be reversed.");
        }

        if (Text.Clean(reason) is null) return DocumentResult.Invalid(new() { ["Comment"] = ["Give a reason for the reversal."] });
        if (kind == StockDocumentKinds.Issue && await returns.FindOneAsync(Builders<StockReturn>.Filter.Eq(x => x.IssueId, document.Id), ct) is { } back)
        {
            return DocumentResult.Refused(409, $"Material was already returned from {document.DocumentNumber} ({back.ReturnNumber}); reversing it would put that stock back twice.");
        }

        foreach (var posting in document.Lines.SelectMany(l => l.Postings).Where(p => p.TransactionId is not null && !p.Reversed))
        {
            var result = await ledger.ReverseAsync(posting.TransactionId!, $"{document.DocumentNumber}: {reason}", actor, ct);
            if (!result.Ok)
            {
                // Keep what was reversed so far; the reversal can be retried once the cause is fixed.
                await SaveAsync(document, actor, ct);
                return DocumentResult.Refused(result.StatusCode,
                    $"{document.DocumentNumber} could not be fully reversed at {posting.TransactionNumber}: {result.Error}", result.Detail);
            }

            posting.Reversed = true;
        }

        document.DocumentStatus = StockDocumentStatuses.Reversed;
        document.History.Add(Event("Reversed", actor, reason));
        await SaveAsync(document, actor, ct);
        return new DocumentResult(document, null);
    }

    /// <summary>Material Issuance (Stores): issues everything a Reserved reservation still holds.</summary>
    public async Task<DocumentResult> IssueReservedAsync(string id, string? comment, InventoryActor actor, CancellationToken ct)
    {
        var document = await FindAsync(StockDocumentKinds.Reservation, id, actor, ct);
        if (document is null) return DocumentResult.Refused(404, "Reservation not found.");
        if (document.DocumentStatus != StockDocumentStatuses.Reserved)
        {
            return DocumentResult.Refused(409, $"{document.DocumentNumber} is {document.DocumentStatus}; only a reserved reservation can be issued.");
        }

        foreach (var line in document.Lines)
        {
            foreach (var posting in line.Postings.Where(p => p.ReservationId is not null && p.TransactionId is null))
            {
                var result = await ledger.IssueReservationAsync(posting.ReservationId!, new IssueReservationRequest(null, null, SourceModule,
                    $"{document.Id}:issue:{posting.ReservationId}", comment ?? $"Issued against {document.DocumentNumber}"), actor, ct);
                if (!result.Ok)
                {
                    await SaveAsync(document, actor, ct);
                    return DocumentResult.Refused(result.StatusCode, $"{line.ItemCode}: {result.Error}", result.Detail);
                }

                (posting.TransactionId, posting.TransactionNumber) = (result.Value!.Id, result.Value.TransactionNumber);
            }
        }

        document.DocumentStatus = StockDocumentStatuses.Issued;
        document.PostedAt = DateTime.UtcNow;
        document.PostedBy = actor.UserName;
        document.History.Add(Event("Issued", actor, comment));
        await SaveAsync(document, actor, ct);
        return new DocumentResult(document, null);
    }

    /// <summary>Lets go of the stock a Reserved reservation holds, without issuing it.</summary>
    public async Task<DocumentResult> ReleaseAsync(string id, string? comment, InventoryActor actor, CancellationToken ct)
    {
        var document = await FindAsync(StockDocumentKinds.Reservation, id, actor, ct);
        if (document is null) return DocumentResult.Refused(404, "Reservation not found.");
        if (document.DocumentStatus != StockDocumentStatuses.Reserved)
        {
            return DocumentResult.Refused(409, $"{document.DocumentNumber} is {document.DocumentStatus}; only a reserved reservation can be released.");
        }

        var problem = await ReleaseHeldAsync(document, comment ?? "Released", actor, ct);
        if (problem is not null) return problem;

        document.DocumentStatus = StockDocumentStatuses.Released;
        document.History.Add(Event("Released", actor, comment));
        await SaveAsync(document, actor, ct);
        return new DocumentResult(document, null);
    }

    private async Task<DocumentResult?> ReleaseHeldAsync(StockDocument document, string reason, InventoryActor actor, CancellationToken ct)
    {
        foreach (var posting in document.Lines.SelectMany(l => l.Postings).Where(p => p.ReservationId is not null && !p.Reversed))
        {
            var held = await reservations.GetByIdAsync(posting.ReservationId!, ct);
            if (held is not null && held.Status is ReservationStatuses.Active or ReservationStatuses.PartiallyIssued)
            {
                var result = await ledger.ReleaseAsync(held.Id, new ReleaseReservationRequest(null, reason), actor, ct);
                if (!result.Ok) return DocumentResult.Refused(result.StatusCode, result.Error ?? "The reservation could not be released.", result.Detail);
            }

            posting.Reversed = true;
        }

        return null;
    }

    // ================================================================ attachments

    public async Task<DocumentResult> AttachAsync(string kind, string id, AttachmentRequest request, InventoryActor actor, CancellationToken ct)
    {
        var errors = Text.Errors();
        errors.Require(nameof(request.FileName), request.FileName, 260);
        if (Text.Clean(request.Url) is { Length: > 2000 }) errors[nameof(request.Url)] = ["Url must be at most 2000 characters."];
        if (errors.Count > 0) return DocumentResult.Invalid(errors);

        var document = await FindAsync(kind, id, actor, ct);
        if (document is null) return DocumentResult.Refused(404, $"Stock {kind.ToLowerInvariant()} not found.");

        document.Attachments.Add(Attachment(request, actor));
        await SaveAsync(document, actor, ct);
        return new DocumentResult(document, null);
    }

    public async Task<DocumentResult> DetachAsync(string kind, string id, string attachmentId, InventoryActor actor, CancellationToken ct)
    {
        var document = await FindAsync(kind, id, actor, ct);
        if (document is null) return DocumentResult.Refused(404, $"Stock {kind.ToLowerInvariant()} not found.");
        if (document.Attachments.RemoveAll(a => a.Id == attachmentId) == 0) return DocumentResult.Refused(404, "Attachment not found.");
        await SaveAsync(document, actor, ct);
        return new DocumentResult(document, null);
    }

    private static StockDocumentAttachment Attachment(AttachmentRequest request, InventoryActor actor) => new()
    {
        FileName = request.FileName!.Trim(), Url = Text.Clean(request.Url), SizeBytes = request.SizeBytes, ContentType = Text.Clean(request.ContentType),
        UploadedBy = actor.UserName, UploadedAt = DateTime.UtcNow,
    };

    // ================================================================ reading stock

    /// <summary>The bins a place covers: its bin, the bins of its store, or null for the whole warehouse.</summary>
    public async Task<HashSet<string>?> ScopeAsync(StockPlace place, string? binOverride, CancellationToken ct)
    {
        if ((Text.Clean(binOverride) ?? place.BinId) is { } bin) return [bin];
        if (place.StoreId is null) return null;
        return (await bins.FindAsync(Builders<StorageBin>.Filter.Eq(x => x.StoreId, place.StoreId), cancellationToken: ct)).Select(b => b.Id).ToHashSet();
    }

    public async Task<List<StockBalance>> BalancesAsync(IEnumerable<string> itemIds, IEnumerable<string> warehouseIds, CancellationToken ct) =>
        await balances.FindAsync(Builders<StockBalance>.Filter.In(x => x.ItemId, itemIds.Distinct()) & Builders<StockBalance>.Filter.In(x => x.WarehouseId, warehouseIds.Distinct()),
            cancellationToken: ct);

    public static IEnumerable<StockBalance> InScope(IEnumerable<StockBalance> rows, string itemId, string warehouseId, HashSet<string>? scope, string? batch = null) =>
        rows.Where(b => b.ItemId == itemId && b.WarehouseId == warehouseId && (scope is null || scope.Contains(b.BinId))
                        && (Text.Clean(batch) is not { } wanted || b.BatchNo == wanted));

    // ================================================================ saving a form onto a document

    private async Task<DocumentResult?> ApplyAsync(StockDocument document, SaveStockDocumentRequest request, InventoryActor actor, CancellationToken ct)
    {
        var kind = document.Kind;
        var errors = Text.Errors();
        var type = Text.Clean(request.Type) ?? (kind is StockDocumentKinds.Receipt or StockDocumentKinds.Issue or StockDocumentKinds.Transfer
            ? (kind == StockDocumentKinds.Receipt ? StockDocumentKinds.ReceiptTypes : kind == StockDocumentKinds.Issue ? StockDocumentKinds.IssueTypes : StockDocumentKinds.TransferTypes)[0]
            : null);
        if (type is null) errors["Type"] = [$"{kind} Type is required."];
        var adjustmentType = kind == StockDocumentKinds.Adjustment && type is not null ? AdjustmentTypeOf(type) : null;
        if (kind == StockDocumentKinds.Adjustment && type is not null && adjustmentType is null)
        {
            errors["Type"] = [$"Adjustment Type must be one of: {string.Join(", ", StockDocumentKinds.AdjustmentTypes)}."];
        }

        switch (kind)
        {
            case StockDocumentKinds.Receipt when Text.Is(type, "Purchase Receipt"):
                errors.Require("ReferenceNo", request.ReferenceNo, 60);
                errors.Require("Supplier", request.Supplier);
                break;
            case StockDocumentKinds.Issue:
                errors.Require("IssueToType", request.IssueToType, 60);
                errors.Require("IssueTo", request.IssueTo);
                break;
            case StockDocumentKinds.Adjustment:
                errors.Require("ReasonCategory", request.ReasonCategory, 100);
                break;
            case StockDocumentKinds.Reservation:
                errors.Require("RequestedBy", request.RequestedBy);
                if (request.RequiredFrom is null) errors["RequiredFrom"] = ["Required From is required."];
                if (request.RequiredTo is null) errors["RequiredTo"] = ["Required To is required."];
                else if (request.RequiredFrom is { } from && request.RequiredTo.Value.Date < from.Date) errors["RequiredTo"] = ["Required To cannot be before Required From."];
                break;
        }

        if (Text.Clean(request.WarehouseId) is null) errors["WarehouseId"] = [kind == StockDocumentKinds.Transfer ? "From Warehouse/Store is required." : "Warehouse is required."];
        if (kind == StockDocumentKinds.Transfer && Text.Clean(request.ToWarehouseId) is null) errors["ToWarehouseId"] = ["Select the destination warehouse/store."];
        if (errors.Count > 0) return DocumentResult.Invalid(errors);

        var clientId = document.ClientId;
        // Receipts and issues name their bin; adjustments their store (when the warehouse has stores).
        var needs = kind switch
        {
            StockDocumentKinds.Receipt or StockDocumentKinds.Issue => (Store: true, Bin: true),
            StockDocumentKinds.Adjustment => (Store: true, Bin: false),
            _ => (Store: false, Bin: false),
        };
        var (place, placeError) = await PlaceAsync(request.WarehouseId, request.StoreId, request.BinId, clientId, needs.Store, needs.Bin, "WarehouseId", ct);
        if (placeError is not null) errors[placeError.Value.Field] = [placeError.Value.Message];
        StockPlace? destination = null;
        if (kind == StockDocumentKinds.Transfer)
        {
            (destination, var destinationError) = await PlaceAsync(request.ToWarehouseId, request.ToStoreId, request.ToBinId, clientId, false, false, "ToWarehouseId", ct);
            if (destinationError is not null) errors[destinationError.Value.Field] = [destinationError.Value.Message];
            else if (place is not null && place.WarehouseId == destination!.WarehouseId && place.StoreId == destination.StoreId && place.BinId == destination.BinId)
            {
                errors["ToWarehouseId"] = ["Source and destination are the same."];
            }
        }

        if (errors.Count > 0) return DocumentResult.Invalid(errors);

        // Lines.
        var lines = new List<StockDocumentLine>();
        var lineRequests = request.Items ?? [];
        var resolved = new List<(StockDocumentLineRequest Request, InventoryItem Item)>();
        for (var i = 0; i < lineRequests.Count; i++)
        {
            var line = lineRequests[i];
            var item = await ledger.FindItemAsync(Text.Clean(line.ItemId), Text.Clean(line.ItemCode), clientId, ct);
            if (item is null) errors[$"Items[{i}].ItemId"] = ["Item not found."];
            else resolved.Add((line, item));
        }

        if (errors.Count > 0) return DocumentResult.Invalid(errors);

        var stock = await BalancesAsync(resolved.Select(r => r.Item.Id), [place!.WarehouseId], ct);
        var storeBins = await ScopeAsync(place, null, ct);
        for (var i = 0; i < resolved.Count; i++)
        {
            var (line, item) = resolved[i];
            var field = $"Items[{i}]";
            double quantity;
            var counts = false;
            if (kind == StockDocumentKinds.Adjustment)
            {
                if (adjustmentType == PhysicalCount || (adjustmentType == CountVariance && line.CountedQty is not null))
                {
                    counts = true;
                    if (line.CountedQty is not { } counted || counted < 0) { errors[$"{field}.CountedQty"] = ["Counted Qty is required for a physical count and cannot be negative."]; continue; }
                    quantity = 0;
                }
                else
                {
                    var entered = line.Quantity ?? 0;
                    quantity = adjustmentType switch { "Increase" => Math.Abs(entered), "Decrease" => -Math.Abs(entered), _ => entered };
                    if (adjustmentType == WriteOff && quantity > 0) { errors[$"{field}.Quantity"] = ["A write-off removes stock: give a negative quantity."]; continue; }
                }
            }
            else
            {
                quantity = line.Quantity ?? 0;
                if (quantity < 0) { errors[$"{field}.Quantity"] = ["Quantity cannot be negative."]; continue; }
            }

            if (line.UnitCost is < 0) { errors[$"{field}.UnitCost"] = ["Unit cost cannot be negative."]; continue; }
            if (line.OrderedQty is < 0) { errors[$"{field}.OrderedQty"] = ["Ordered Qty cannot be negative."]; continue; }

            if (Text.Clean(line.BinId) is { } binId && !await BinInAsync(binId, place, ct)) { errors[$"{field}.BinId"] = ["Bin not found in the chosen warehouse / store."]; continue; }
            if (Text.Clean(line.ToBinId) is { } toBinId && (destination is null || !await BinInAsync(toBinId, destination, ct)))
            {
                errors[$"{field}.ToBinId"] = ["Bin not found in the destination warehouse / store."];
                continue;
            }

            var scope = Text.Clean(line.BinId) is { } own ? [own] : storeBins;
            var here = InScope(stock, item.Id, place.WarehouseId, scope, line.BatchNo).ToList();
            var onHand = here.Sum(b => b.QuantityOnHand);
            var averageCost = onHand > 0 ? here.Sum(b => b.QuantityOnHand * b.AverageCost) / onHand : (double?)null;
            var takesIn = kind == StockDocumentKinds.Receipt || (kind == StockDocumentKinds.Adjustment && quantity > 0);

            lines.Add(new StockDocumentLine
            {
                LineNo = i + 1,
                ItemId = item.Id,
                ItemCode = item.ItemCode,
                ItemName = item.ItemName,
                Specification = item.Description ?? string.Join(" ", new[] { item.Brand, item.Model }.OfType<string>()).NullIfEmpty(),
                Uom = item.Uom,
                OrderedQty = kind == StockDocumentKinds.Receipt ? line.OrderedQty : null,
                Quantity = quantity,
                SystemQty = kind == StockDocumentKinds.Adjustment ? onHand : null,
                CountedQty = counts ? line.CountedQty : null,
                UnitCost = Math.Round(line.UnitCost ?? (takesIn ? item.UnitCost : averageCost ?? item.UnitCost), 4),
                BinId = Text.Clean(line.BinId),
                ToBinId = Text.Clean(line.ToBinId),
                BatchNo = Text.Clean(line.BatchNo),
                RequiredFrom = kind == StockDocumentKinds.Reservation && (line.RequiredFrom ?? request.RequiredFrom) is { } lf ? Day(lf) : null,
                RequiredTo = kind == StockDocumentKinds.Reservation && (line.RequiredTo ?? request.RequiredTo) is { } lt ? Day(lt) : null,
                Remarks = Text.Clean(line.Remarks),
            });
        }

        if (errors.Count > 0) return DocumentResult.Invalid(errors);

        document.DocumentDate = Day(request.Date ?? DateTime.UtcNow);
        document.DocumentType = type;
        document.ReasonCategory = kind == StockDocumentKinds.Adjustment ? Text.Clean(request.ReasonCategory) : null;
        document.ReferenceNo = Text.Clean(request.ReferenceNo);
        document.Supplier = kind == StockDocumentKinds.Receipt ? Text.Clean(request.Supplier) : null;
        document.Warehouse = place;
        document.ToWarehouse = destination;
        document.IssueToType = kind == StockDocumentKinds.Issue ? Text.Clean(request.IssueToType) : null;
        document.IssueTo = kind == StockDocumentKinds.Issue ? Text.Clean(request.IssueTo) : null;
        document.RequestedBy = Text.Clean(request.RequestedBy);
        document.Department = Text.Clean(request.Department);
        document.Project = Text.Clean(request.Project) is { } project && !project.StartsWith("--") && !Text.Is(project, "None") ? project : null;
        document.RequiredFrom = kind == StockDocumentKinds.Reservation && request.RequiredFrom is { } rf ? Day(rf) : null;
        document.RequiredTo = kind == StockDocumentKinds.Reservation && request.RequiredTo is { } rt ? Day(rt) : null;
        document.Remarks = Text.Clean(request.Remarks);
        document.Lines = lines;
        if (request.Attachments is { Count: > 0 })
        {
            foreach (var attachment in request.Attachments.Where(a => Text.Clean(a.FileName) is not null)) document.Attachments.Add(Attachment(attachment, actor));
        }

        return null;
    }

    private const string PhysicalCount = "Physical Count";
    private const string CountVariance = "Physical Count Variance";
    private const string WriteOff = "Write-off";

    /// <summary>
    /// How the lines' quantities are read. Increase / Decrease: the size, whatever its sign. Physical Count: from the counted
    /// quantity. Quantity Adjustment, Value Adjustment, Write-off and Physical Count Variance: signed, as entered.
    /// </summary>
    private static string? AdjustmentTypeOf(string type)
    {
        if (new[] { "Quantity Adjustment", "Value Adjustment", WriteOff, CountVariance }.FirstOrDefault(t => Text.Is(t, type)) is { } signed) return signed;
        var key = type.ToLowerInvariant();
        return key.Contains("count") || key.Contains("physical") ? PhysicalCount
            : key.Contains("decrease") || key.Contains("out") || key.Contains("negative") || key.Contains("write") ? "Decrease"
            : key.Contains("increase") || key.Contains("in") || key.Contains("positive") ? "Increase"
            : null;
    }

    private async Task<(StockPlace? Place, (string Field, string Message)? Error)> PlaceAsync(string? warehouseId, string? storeId, string? binId, string? clientId,
        bool needStore, bool needBin, string field, CancellationToken ct)
    {
        var prefix = field.StartsWith("To") ? "To" : string.Empty;
        var warehouse = await warehouses.GetByIdAsync(warehouseId!.Trim(), ct);
        if (warehouse is null || warehouse.ClientId != clientId) return (null, (field, "Warehouse not found."));
        if (warehouse.Status == RecordStatuses.Inactive) return (null, (field, $"Warehouse {warehouse.Code} is inactive."));

        var place = new StockPlace { WarehouseId = warehouse.Id, WarehouseCode = warehouse.Code, WarehouseName = warehouse.Name };
        if (Text.Clean(storeId) is { } sid)
        {
            var store = await stores.GetByIdAsync(sid, ct);
            if (store is null || store.WarehouseId != warehouse.Id) return (null, ($"{prefix}StoreId", $"Store not found in {warehouse.Code}."));
            (place.StoreId, place.StoreCode, place.StoreName) = (store.Id, store.Code, store.Name);
        }
        else if (needStore && await stores.CountAsync(Builders<InventoryStore>.Filter.Eq(x => x.WarehouseId, warehouse.Id), ct) > 0)
        {
            return (null, ($"{prefix}StoreId", "Store is required."));
        }

        if (Text.Clean(binId) is { } bid)
        {
            var bin = await bins.GetByIdAsync(bid, ct);
            if (bin is null || bin.WarehouseId != warehouse.Id || (place.StoreId is not null && bin.StoreId != place.StoreId))
            {
                return (null, ($"{prefix}BinId", "Bin not found in the chosen warehouse / store."));
            }

            (place.BinId, place.BinCode, place.BinName) = (bin.Id, bin.Code, bin.Name);
            if (place.StoreId is null && bin.StoreId is not null)
            {
                var store = await stores.GetByIdAsync(bin.StoreId, ct);
                (place.StoreId, place.StoreCode, place.StoreName) = (store?.Id, store?.Code, store?.Name);
            }
        }
        else if (needBin && place.StoreId is not null && await bins.CountAsync(Builders<StorageBin>.Filter.Eq(x => x.StoreId, place.StoreId), ct) > 0)
        {
            return (null, ($"{prefix}BinId", "Bin is required."));
        }

        return (place, null);
    }

    private async Task<bool> BinInAsync(string binId, StockPlace place, CancellationToken ct)
    {
        var bin = await bins.GetByIdAsync(binId, ct);
        return bin is not null && bin.WarehouseId == place.WarehouseId && (place.StoreId is null || bin.StoreId == place.StoreId);
    }

    // ================================================================ posting

    /// <summary>One ledger entry or ledger reservation a line will make.</summary>
    private sealed record Step(StockDocumentLine Line, PostStockTransactionRequest? Post, CreateReservationRequest? Reserve, string WarehouseId, string? BinId,
        string? BinCode, double Quantity);

    /// <summary>
    /// Works out every ledger entry the document needs (taking stock from the fullest bins first) and checks there is
    /// enough of everything, without changing anything.
    /// </summary>
    private async Task<(List<Step> Steps, DocumentResult? Problem)> PlanAsync(StockDocument document, CancellationToken ct)
    {
        await AssignBatchesAsync(document, ct);
        var kind = document.Kind;
        var lines = document.Lines.Where(l => l.Quantity > 0 || l.Quantity < 0 || l.CountedQty is not null).ToList();
        if (lines.Count == 0) return ([], DocumentResult.Refused(400, $"{document.DocumentNumber} has no items with a quantity."));

        var place = document.Warehouse!;
        var warehouseIds = new[] { place.WarehouseId, document.ToWarehouse?.WarehouseId }.OfType<string>().ToList();
        var stock = await BalancesAsync(lines.Select(l => l.ItemId), warehouseIds, ct);
        var binCodes = (await bins.FindAsync(Builders<StorageBin>.Filter.In(x => x.WarehouseId, warehouseIds), cancellationToken: ct)).ToDictionary(b => b.Id);
        var itemRows = (await items.FindAsync(Builders<InventoryItem>.Filter.In(x => x.Id, lines.Select(l => l.ItemId).Distinct()), cancellationToken: ct))
            .ToDictionary(i => i.Id);
        var storeScope = await ScopeAsync(place, null, ct);
        // Warehouse → one of its own stores: what already lies in that store is not moved again.
        if (kind == StockDocumentKinds.Transfer && document.ToWarehouse is { } target && target.WarehouseId == place.WarehouseId && place.BinId is null
            && await ScopeAsync(target, null, ct) is { } there)
        {
            stock = stock.Where(b => b.WarehouseId != target.WarehouseId || !there.Contains(b.BinId)).ToList();
        }

        var taken = new Dictionary<string, double>();   // planned outflow per balance
        var steps = new List<Step>();
        var shortages = new List<string>();

        foreach (var line in lines)
        {
            if (!itemRows.TryGetValue(line.ItemId, out var item) || item.IsDeleted)
            {
                shortages.Add($"Item {line.ItemCode} no longer exists.");
                continue;
            }

            var scope = line.BinId is not null ? [line.BinId] : storeScope;
            var here = InScope(stock, line.ItemId, place.WarehouseId, scope, line.BatchNo).ToList();
            var quantity = line.Quantity;
            if (kind == StockDocumentKinds.Adjustment)
            {
                line.SystemQty = here.Sum(b => b.QuantityOnHand);
                if (line.CountedQty is { } counted) quantity = line.Quantity = Math.Round(counted - line.SystemQty.Value, 6);
                if (Math.Abs(quantity) < 1e-9) continue;   // count matches the system: nothing to post
            }
            else if (quantity <= 0)
            {
                shortages.Add($"Item {line.ItemCode}: quantity must be greater than zero.");
                continue;
            }

            var inbound = kind == StockDocumentKinds.Receipt || (kind == StockDocumentKinds.Adjustment && quantity > 0);
            if (inbound)
            {
                if (item.BatchTracked && line.BatchNo is null)
                {
                    shortages.Add($"Item {line.ItemCode} is batch tracked: give a batch number.");
                    continue;
                }

                // No bin chosen: where the item already sits in the store, else the store's first bin.
                var binId = line.BinId ?? place.BinId
                            ?? (place.StoreId is null ? null : here.Where(b => b.BinId != string.Empty).MaxBy(b => b.QuantityOnHand)?.BinId)
                            ?? FirstBin(binCodes.Values, place);
                var type = kind == StockDocumentKinds.Adjustment ? StockTransactionTypes.AdjustmentIn
                    : (document.DocumentType ?? string.Empty).Contains("Return", StringComparison.OrdinalIgnoreCase) ? StockTransactionTypes.Return
                    : StockTransactionTypes.Receipt;
                steps.Add(new Step(line, Post(document, line, type, Math.Abs(quantity), line.UnitCost, place.WarehouseId, binId, null, null, line.BatchNo), null,
                    place.WarehouseId, binId, binId is null ? null : binCodes.GetValueOrDefault(binId)?.Code, Math.Abs(quantity)));
                continue;
            }

            // Stock goes out: take it from the fullest bins first.
            var need = Math.Abs(quantity);
            var pieces = new List<(StockBalance Balance, double Quantity)>();
            foreach (var balance in here.OrderByDescending(b => b.QuantityAvailable - taken.GetValueOrDefault(b.Id)).ThenBy(b => b.BinCode))
            {
                var free = balance.QuantityAvailable - taken.GetValueOrDefault(balance.Id);
                if (free <= 1e-9 || need <= 1e-9) continue;
                var piece = Math.Min(free, need);
                pieces.Add((balance, piece));
                need -= piece;
            }

            if (need > 1e-9)
            {
                var available = here.Sum(b => b.QuantityAvailable - taken.GetValueOrDefault(b.Id));
                shortages.Add($"Insufficient stock of {line.ItemCode} in {PlaceLabel(place, line.BinId, binCodes)}: {Math.Max(0, available)} {line.Uom} available, " +
                              $"{Math.Abs(quantity)} requested.");
                continue;
            }

            foreach (var (balance, piece) in pieces)
            {
                taken[balance.Id] = taken.GetValueOrDefault(balance.Id) + piece;
                var fromBin = balance.BinId == string.Empty ? null : balance.BinId;
                var batch = balance.BatchNo == string.Empty ? null : balance.BatchNo;
                var step = kind switch
                {
                    StockDocumentKinds.Reservation => new Step(line, null, new CreateReservationRequest(line.ItemId, null, place.WarehouseId, null, fromBin, null, batch,
                        piece, $"Stock {kind}", document.Id, document.DocumentNumber, SourceModule, Reference(document, line, steps.Count),
                        line.RequiredFrom ?? document.RequiredFrom, document.RequestedBy, line.Remarks ?? document.Remarks, document.ClientId),
                        place.WarehouseId, fromBin, balance.BinCode, piece),
                    StockDocumentKinds.Transfer => TransferStep(document, line, place, fromBin, balance.BinCode, batch, piece, binCodes, steps.Count),
                    StockDocumentKinds.Adjustment => new Step(line, Post(document, line, StockTransactionTypes.AdjustmentOut, piece, null, place.WarehouseId, fromBin, null,
                        null, batch, steps.Count), null, place.WarehouseId, fromBin, balance.BinCode, piece),
                    _ => new Step(line, Post(document, line, IssueTypeOf(document.DocumentType), piece, null, place.WarehouseId, fromBin, null, null, batch, steps.Count),
                        null, place.WarehouseId, fromBin, balance.BinCode, piece),
                };
                steps.Add(step);
            }
        }

        if (shortages.Count > 0)
        {
            return ([], DocumentResult.Refused(409, shortages.Count == 1 ? shortages[0] : $"{shortages.Count} items cannot be met.", new { problems = shortages }));
        }

        return (steps, null);
    }

    /// <summary>
    /// The screens ask for no batch number. Stock coming in for a batch-tracked item without one goes to the batch an
    /// adjustment finds in stock there, else to a new LOT number.
    /// </summary>
    private async Task AssignBatchesAsync(StockDocument document, CancellationToken ct)
    {
        var place = document.Warehouse!;
        var lines = document.Lines.Where(l => l.BatchNo is null
            && (document.Kind == StockDocumentKinds.Receipt || (document.Kind == StockDocumentKinds.Adjustment && (l.Quantity > 0 || l.CountedQty > 0)))).ToList();
        if (lines.Count == 0) return;
        var tracked = (await items.FindAsync(Builders<InventoryItem>.Filter.In(x => x.Id, lines.Select(l => l.ItemId).Distinct())
            & Builders<InventoryItem>.Filter.Eq(x => x.BatchTracked, true), cancellationToken: ct)).Select(i => i.Id).ToHashSet();
        lines = lines.Where(l => tracked.Contains(l.ItemId)).ToList();
        if (lines.Count == 0) return;

        var stock = await BalancesAsync(lines.Select(l => l.ItemId), [place.WarehouseId], ct);
        var scope = await ScopeAsync(place, null, ct);
        var known = await batches.FindAsync(Builders<ItemBatch>.Filter.Eq(x => x.ClientId, document.ClientId), cancellationToken: ct);
        foreach (var line in lines)
        {
            var held = InScope(stock, line.ItemId, place.WarehouseId, line.BinId is null ? scope : [line.BinId]).Where(b => b.BatchNo != string.Empty && b.QuantityOnHand > 0).ToList();
            if (document.Kind == StockDocumentKinds.Adjustment)
            {
                // A count covers every batch there, so with several of them it is only added to one when stock was found.
                if (line.CountedQty is { } counted && counted <= held.Sum(b => b.QuantityOnHand)) continue;
                if (held.MaxBy(b => b.QuantityOnHand) is { } largest && line.CountedQty is null)
                {
                    line.BatchNo = largest.BatchNo;
                    continue;
                }

                if (held.Count == 1) line.BatchNo = held[0].BatchNo;
                if (held.Count > 0) continue;
            }

            line.BatchNo = Endpoints.BatchSerialEndpoints.NextBatchNo(known);
            known.Add(new ItemBatch { ItemId = line.ItemId, BatchNo = line.BatchNo });
        }
    }

    /// <summary>A received batch gets its record, so that its dates and serial numbers can be filled in under Batch / Lot / Serial.</summary>
    private async Task RecordBatchesAsync(StockDocument document, InventoryActor actor, CancellationToken ct)
    {
        if (document.Kind is not (StockDocumentKinds.Receipt or StockDocumentKinds.Adjustment)) return;
        foreach (var lot in document.Lines.Where(l => l.BatchNo is not null && l.Quantity > 0).GroupBy(l => (l.ItemId, l.BatchNo)))
        {
            if (await batches.CountAsync(Builders<ItemBatch>.Filter.Eq(x => x.ItemId, lot.Key.ItemId) & Builders<ItemBatch>.Filter.Eq(x => x.BatchNo, lot.Key.BatchNo), ct) > 0) continue;
            var line = lot.First();
            var quantity = lot.Sum(l => l.Quantity);
            try
            {
                await batches.CreateAsync(new ItemBatch
                {
                    ItemId = line.ItemId, ItemCode = line.ItemCode, ItemName = line.ItemName, BatchNo = line.BatchNo!, ReceivedQty = quantity, AvailableQty = quantity,
                    Supplier = document.Supplier, PoNo = document.ReferenceNo?.ToUpperInvariant(), Remarks = $"Received on {document.DocumentNumber}", ClientId = document.ClientId,
                    TenantId = document.TenantId, CreatedBy = actor.UserName, CreatedAt = DateTime.UtcNow, Status = BatchStatuses.Active,
                }, ct);
            }
            catch (MongoWriteException exception) when (exception.WriteError?.Category == ServerErrorCategory.DuplicateKey)
            {
                // Recorded in the meantime.
            }
        }
    }

    private Step TransferStep(StockDocument document, StockDocumentLine line, StockPlace from, string? fromBin, string? fromBinCode, string? batch, double quantity,
        Dictionary<string, StorageBin> binCodes, int index)
    {
        var to = document.ToWarehouse!;
        var toBin = line.ToBinId ?? to.BinId ?? FirstBin(binCodes.Values, to);
        return new Step(line, Post(document, line, StockTransactionTypes.Transfer, quantity, null, from.WarehouseId, fromBin, to.WarehouseId, toBin, batch, index), null,
            from.WarehouseId, fromBin, fromBinCode, quantity);
    }

    private static string? FirstBin(IEnumerable<StorageBin> all, StockPlace place) =>
        place.StoreId is null ? null
            : all.Where(b => b.StoreId == place.StoreId && b.Status != RecordStatuses.Inactive).OrderBy(b => b.Code).FirstOrDefault()?.Id;

    private static string IssueTypeOf(string? issueType) =>
        (issueType ?? string.Empty).ToLowerInvariant() switch
        {
            var t when t.Contains("consum") => StockTransactionTypes.Consumption,
            var t when t.Contains("scrap") || t.Contains("write") => StockTransactionTypes.Scrap,
            _ => StockTransactionTypes.Issue,
        };

    private static string PlaceLabel(StockPlace place, string? binId, Dictionary<string, StorageBin> binCodes) =>
        binId is not null ? $"{place.WarehouseCode}/{binCodes.GetValueOrDefault(binId)?.Code}"
        : place.BinCode is not null ? $"{place.WarehouseCode}/{place.BinCode}"
        : place.StoreCode is not null ? $"{place.WarehouseCode}/{place.StoreCode}"
        : place.WarehouseCode ?? place.WarehouseId;

    private static string Reference(StockDocument document, StockDocumentLine line, int index) => $"{document.Id}:{document.PostAttempts}:{line.LineNo}:{index}";

    private PostStockTransactionRequest Post(StockDocument document, StockDocumentLine line, string type, double quantity, double? unitCost, string warehouseId,
        string? binId, string? toWarehouseId, string? toBinId, string? batch, int index = 0) =>
        new(type, line.ItemId, null, quantity, unitCost, warehouseId, null, binId, null, toWarehouseId, null, toBinId, null, batch,
            $"Stock {document.Kind}", document.Id, document.DocumentNumber, SourceModule, Reference(document, line, index), null,
            document.Kind == StockDocumentKinds.Receipt ? document.Supplier : null,
            document.Kind switch
            {
                StockDocumentKinds.Adjustment => document.ReasonCategory,
                StockDocumentKinds.Issue => $"{document.IssueToType}: {document.IssueTo}",
                _ => document.DocumentType,
            },
            line.Remarks ?? document.Remarks, document.DocumentDate.Date == DateTime.UtcNow.Date ? null : document.DocumentDate, document.ClientId);

    /// <summary>Posts (or for a reservation, holds) the document's stock: all of it, or — after undoing what was done — none.</summary>
    private async Task<DocumentResult> MoveStockAsync(StockDocument document, string action, string? comment, InventoryActor actor, CancellationToken ct)
    {
        document.PostAttempts++;
        await documents.UpdateAsync(document.Id, document, ct);

        var (steps, problem) = await PlanAsync(document, ct);
        if (problem is not null) return problem;

        var done = new List<(Step Step, StockLinePosting Posting)>();
        foreach (var step in steps)
        {
            string? error = null;
            int status = 409;
            object? detail = null;
            var posting = new StockLinePosting { WarehouseId = step.WarehouseId, BinId = step.BinId, BinCode = step.BinCode, Quantity = step.Quantity };
            if (step.Post is not null)
            {
                var result = await ledger.PostAsync(step.Post, actor, ct);
                if (result.Ok) (posting.TransactionId, posting.TransactionNumber) = (result.Value!.Id, result.Value.TransactionNumber);
                else (error, status, detail) = (result.Error, result.StatusCode, result.Detail);
            }
            else
            {
                var result = await ledger.ReserveAsync(step.Reserve!, actor, ct);
                if (result.Ok) (posting.ReservationId, posting.ReservationNumber) = (result.Value!.Id, result.Value.ReservationNumber);
                else (error, status, detail) = (result.Error, result.StatusCode, result.Detail);
            }

            if (error is not null)
            {
                await UndoAsync(document, done, actor, ct);
                return DocumentResult.Refused(status, $"{step.Line.ItemCode}: {error} Nothing was posted for {document.DocumentNumber}.", detail);
            }

            done.Add((step, posting));
        }

        foreach (var line in document.Lines) line.Postings = done.Where(d => d.Step.Line == line).Select(d => d.Posting).ToList();
        document.DocumentStatus = document.Kind == StockDocumentKinds.Reservation ? StockDocumentStatuses.Reserved : StockDocumentStatuses.Posted;
        if (document.Kind != StockDocumentKinds.Reservation) (document.PostedAt, document.PostedBy) = (DateTime.UtcNow, actor.UserName);
        document.History.Add(Event(action, actor, comment));
        if (action == "Approved" && document.Kind != StockDocumentKinds.Reservation) document.History.Add(Event("Posted", actor));
        await SaveAsync(document, actor, ct);
        await RecordBatchesAsync(document, actor, ct);
        return new DocumentResult(document, null);
    }

    private async Task UndoAsync(StockDocument document, List<(Step Step, StockLinePosting Posting)> done, InventoryActor actor, CancellationToken ct)
    {
        foreach (var (_, posting) in Enumerable.Reverse(done))
        {
            if (posting.TransactionId is not null) await ledger.ReverseAsync(posting.TransactionId, $"{document.DocumentNumber}: posting rolled back", actor, ct);
            else if (posting.ReservationId is not null) await ledger.ReleaseAsync(posting.ReservationId, new ReleaseReservationRequest(null, "Reservation rolled back"), actor, ct);
        }
    }

    // ================================================================ helpers

    private async Task SaveAsync(StockDocument document, InventoryActor actor, CancellationToken ct)
    {
        document.UpdatedBy = actor.UserName;
        document.UpdatedAt = DateTime.UtcNow;
        await documents.UpdateAsync(document.Id, document, ct);
    }

    /// <summary>A form date as the calendar day it names (UTC midnight), whatever time zone the client sent it in.</summary>
    private static DateTime Day(DateTime value) => DateTime.SpecifyKind(value.Date, DateTimeKind.Utc);

    private static StockDocumentEvent Event(string action, InventoryActor actor, string? comment = null) => new()
    {
        Action = action,
        Status = action switch
        {
            "Submitted" => StockDocumentStatuses.PendingApproval,
            "Approved" => StockDocumentStatuses.Approved,
            "Rejected" => StockDocumentStatuses.Rejected,
            "Posted" => StockDocumentStatuses.Posted,
            "Issued" => StockDocumentStatuses.Issued,
            "Released" => StockDocumentStatuses.Released,
            "Cancelled" => StockDocumentStatuses.Cancelled,
            "Reversed" => StockDocumentStatuses.Reversed,
            _ when action == "Verified" || action.StartsWith("GRN ", StringComparison.Ordinal) => StockDocumentStatuses.Posted,
            _ => StockDocumentStatuses.Draft,
        },
        By = actor.UserName,
        At = DateTime.UtcNow,
        Comment = Text.Clean(comment),
    };
}

internal static class StringExtensions
{
    public static string? NullIfEmpty(this string text) => string.IsNullOrWhiteSpace(text) ? null : text;
}
