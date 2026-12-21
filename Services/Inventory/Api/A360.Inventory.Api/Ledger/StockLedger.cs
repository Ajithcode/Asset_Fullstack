using MongoDB.Driver;
using A360.Inventory.Api.Contracts;
using A360.Inventory.Domain.Entities;
using A360.Inventory.Repository.Repositories;
using A360.Repository.Transactions;

namespace A360.Inventory.Api.Ledger;

/// <summary>The outcome of a ledger command: the record, or an HTTP status with the reason it was refused.</summary>
public sealed record LedgerResult<T>(T? Value, int StatusCode, string? Error = null, bool Duplicate = false, object? Detail = null)
{
    public bool Ok => StatusCode is >= 200 and < 300;

    public static LedgerResult<T> Success(T value, int status = 200, bool duplicate = false) => new(value, status, Duplicate: duplicate);

    public static LedgerResult<T> Fail(int status, string error, object? detail = null) => new(default, status, error, Detail: detail);
}

/// <summary>Raised inside a posting when a balance has too little stock; rolls the whole posting back.</summary>
public sealed class InsufficientStockException(string message, double available) : Exception(message)
{
    public double Available { get; } = available;
}

/// <summary>
/// The stock ledger. Posting a transaction moves balances and writes the ledger entry in one MongoDB transaction
/// (on a replica set; on a standalone server the steps run in order without one). Every balance change checks its
/// own quantity atomically, so stock never goes negative.
/// </summary>
public sealed class StockLedger(
    IInventoryItemRepository items,
    IWarehouseRepository warehouses,
    IStorageBinRepository bins,
    IStockBalanceRepository balances,
    IStockTransactionRepository transactions,
    IStockReservationRepository reservations,
    IMongoClient client,
    InventoryNumbers numbers)
{
    private sealed record Place(Warehouse Warehouse, StorageBin? Bin);

    // ---------------------------------------------------------------- transactions

    public async Task<LedgerResult<StockTransaction>> PostAsync(PostStockTransactionRequest request, InventoryActor actor, CancellationToken ct)
    {
        var type = StockTransactionTypes.Of(request.TransactionType);
        if (type is null || type == StockTransactionTypes.Reversal)
        {
            return LedgerResult<StockTransaction>.Fail(400, $"Transaction type must be one of: {string.Join(", ", StockTransactionTypes.Postable)}.");
        }

        if (!(request.Quantity > 0))
        {
            return LedgerResult<StockTransaction>.Fail(400, "Quantity must be greater than zero.");
        }

        if (request.UnitCost is < 0)
        {
            return LedgerResult<StockTransaction>.Fail(400, "Unit cost cannot be negative.");
        }

        var clientId = actor.ClientFor(request.ClientId);
        var sourceModule = InventoryActor.Clean(request.SourceModule) ?? InventoryNumbers.Module;
        var externalReference = InventoryActor.Clean(request.ExternalReference);

        if (externalReference is not null)
        {
            var existing = await transactions.FindOneAsync(
                Builders<StockTransaction>.Filter.Eq(x => x.ClientId, clientId)
                & Builders<StockTransaction>.Filter.Eq(x => x.SourceModule, sourceModule)
                & Builders<StockTransaction>.Filter.Eq(x => x.ExternalReference, externalReference), ct);
            if (existing is not null)
            {
                return LedgerResult<StockTransaction>.Success(existing, 200, duplicate: true);
            }
        }

        var item = await FindItemAsync(request.ItemId, request.ItemCode, clientId, ct);
        if (item is null)
        {
            return LedgerResult<StockTransaction>.Fail(404, "Item not found.");
        }

        if (type == StockTransactionTypes.Receipt && item.Status == RecordStatuses.Inactive)
        {
            return LedgerResult<StockTransaction>.Fail(409, $"Item {item.ItemCode} is inactive and cannot be received.");
        }

        var batch = InventoryActor.Clean(request.BatchNo);
        if (item.BatchTracked && batch is null)
        {
            return LedgerResult<StockTransaction>.Fail(400, $"Item {item.ItemCode} is batch tracked: a batch number is required.");
        }

        var (source, sourceError) = await FindPlaceAsync(request.WarehouseId, request.WarehouseCode, request.BinId, request.BinCode, clientId, "Warehouse", ct);
        if (source is null)
        {
            return LedgerResult<StockTransaction>.Fail(sourceError!.Value.Status, sourceError.Value.Message);
        }

        if (StockTransactionTypes.IsInbound(type) && source.Warehouse.Status == RecordStatuses.Inactive)
        {
            return LedgerResult<StockTransaction>.Fail(409, $"Warehouse {source.Warehouse.Code} is inactive and cannot take in stock.");
        }

        Place? destination = null;
        if (type == StockTransactionTypes.Transfer)
        {
            if (string.IsNullOrWhiteSpace(request.ToWarehouseId) && string.IsNullOrWhiteSpace(request.ToWarehouseCode))
            {
                return LedgerResult<StockTransaction>.Fail(400, "A transfer needs a destination warehouse.");
            }

            (destination, var destinationError) = await FindPlaceAsync(request.ToWarehouseId, request.ToWarehouseCode, request.ToBinId, request.ToBinCode,
                clientId, "Destination warehouse", ct);
            if (destination is null)
            {
                return LedgerResult<StockTransaction>.Fail(destinationError!.Value.Status, destinationError.Value.Message);
            }

            if (destination.Warehouse.Status == RecordStatuses.Inactive)
            {
                return LedgerResult<StockTransaction>.Fail(409, $"Warehouse {destination.Warehouse.Code} is inactive and cannot take in stock.");
            }

            if (destination.Warehouse.Id == source.Warehouse.Id && destination.Bin?.Id == source.Bin?.Id)
            {
                return LedgerResult<StockTransaction>.Fail(400, "Source and destination are the same.");
            }
        }

        StockReservation? reservation = null;
        if (InventoryActor.Clean(request.ReservationId) is { } reservationId)
        {
            if (type is not (StockTransactionTypes.Issue or StockTransactionTypes.Consumption))
            {
                return LedgerResult<StockTransaction>.Fail(400, "Only an issue or a consumption can be made against a reservation.");
            }

            reservation = await reservations.GetByIdAsync(reservationId, ct);
            if (reservation is null || reservation.ClientId != clientId)
            {
                return LedgerResult<StockTransaction>.Fail(404, "Reservation not found.");
            }

            if (!ReservationStatuses.IsOpen(reservation.Status))
            {
                return LedgerResult<StockTransaction>.Fail(409, $"Reservation {reservation.ReservationNumber} is {reservation.Status}.");
            }

            if (reservation.ItemId != item.Id || reservation.WarehouseId != source.Warehouse.Id
                || (reservation.BinId ?? string.Empty) != (source.Bin?.Id ?? string.Empty)
                || (reservation.BatchNo ?? string.Empty) != (batch ?? string.Empty))
            {
                return LedgerResult<StockTransaction>.Fail(400, "The reservation is for a different item, warehouse, bin or batch.");
            }

            if (request.Quantity > reservation.QuantityOpen + 1e-9)
            {
                return LedgerResult<StockTransaction>.Fail(409, $"Only {reservation.QuantityOpen} {item.Uom} is still reserved on {reservation.ReservationNumber}.");
            }
        }

        var now = DateTime.UtcNow;
        var entry = new StockTransaction
        {
            TransactionType = type,
            TransactionDate = request.TransactionDate?.ToUniversalTime() ?? now,
            ItemId = item.Id,
            ItemCode = item.ItemCode,
            ItemName = item.ItemName,
            Uom = item.Uom,
            Quantity = request.Quantity,
            WarehouseId = source.Warehouse.Id,
            WarehouseCode = source.Warehouse.Code,
            BinId = source.Bin?.Id,
            BinCode = source.Bin?.Code,
            ToWarehouseId = destination?.Warehouse.Id,
            ToWarehouseCode = destination?.Warehouse.Code,
            ToBinId = destination?.Bin?.Id,
            ToBinCode = destination?.Bin?.Code,
            BatchNo = batch,
            ReferenceType = InventoryActor.Clean(request.ReferenceType),
            ReferenceId = InventoryActor.Clean(request.ReferenceId),
            ReferenceNumber = InventoryActor.Clean(request.ReferenceNumber),
            SourceModule = sourceModule,
            ExternalReference = externalReference,
            ReservationId = reservation?.Id,
            Supplier = InventoryActor.Clean(request.Supplier),
            Reason = InventoryActor.Clean(request.Reason),
            Remarks = InventoryActor.Clean(request.Remarks),
            PostedBy = InventoryActor.Clean(request.PostedBy),
            ClientId = clientId,
            TenantId = actor.TenantId,
            CreatedBy = actor.UserName,
            CreatedAt = now,
            Status = StockTransactionStatuses.Posted,
        };

        // Refuse a plain shortage before a number is taken. The atomic check while posting still decides races.
        if (StockTransactionTypes.IsOutbound(type))
        {
            var key = Key(entry, item, source);
            var balance = await balances.GetAsync(key, ct);
            var available = Math.Max(0, (balance?.QuantityAvailable ?? 0) + (reservation is null ? 0 : entry.Quantity));
            if (available + 1e-9 < entry.Quantity)
            {
                var shortage = Shortage(item, source, key, available, entry.Quantity);
                return LedgerResult<StockTransaction>.Fail(409, shortage.Message, new { available });
            }
        }

        // Numbers come from their own counters, outside the posting transaction (a posting refused later leaves a gap).
        entry.TransactionNumber = await numbers.TransactionAsync(type, clientId, ct);

        try
        {
            await MongoTransactions.RunAsync(client, async token =>
            {
                StockReservation? held = null;
                if (reservation is not null)
                {
                    // Re-read inside the transaction: another issue may have used the reservation meanwhile.
                    held = await reservations.GetByIdAsync(reservation.Id, token);
                    if (held is null || !ReservationStatuses.IsOpen(held.Status) || entry.Quantity > held.QuantityOpen + 1e-9)
                    {
                        throw new InsufficientStockException(
                            $"Only {Math.Max(0, held?.QuantityOpen ?? 0)} {item.Uom} is still reserved on {reservation.ReservationNumber}.", Math.Max(0, held?.QuantityOpen ?? 0));
                    }
                }

                await ApplyAsync(entry, item, source, destination, held is null ? 0 : entry.Quantity, request.UnitCost, reverse: false, now, token);
                await transactions.CreateAsync(entry, token);

                if (held is not null)
                {
                    held.QuantityIssued += entry.Quantity;
                    CloseIfDone(held, now);
                    held.UpdatedBy = actor.UserName;
                    held.UpdatedAt = now;
                    await reservations.UpdateAsync(held.Id, held, token);
                }
            }, ct);
        }
        catch (InsufficientStockException exception)
        {
            return LedgerResult<StockTransaction>.Fail(409, exception.Message, new { available = exception.Available });
        }
        catch (MongoWriteException exception) when (exception.WriteError?.Category == ServerErrorCategory.DuplicateKey && externalReference is not null)
        {
            // The same posting arrived twice at once; the other one won.
            var winner = await transactions.FindOneAsync(
                Builders<StockTransaction>.Filter.Eq(x => x.ClientId, clientId)
                & Builders<StockTransaction>.Filter.Eq(x => x.SourceModule, sourceModule)
                & Builders<StockTransaction>.Filter.Eq(x => x.ExternalReference, externalReference), ct);
            if (winner is not null) return LedgerResult<StockTransaction>.Success(winner, 200, duplicate: true);
            throw;
        }

        return LedgerResult<StockTransaction>.Success(entry, 201);
    }

    /// <summary>Undoes a posted entry with an opposite Reversal entry and marks the original Reversed.</summary>
    public async Task<LedgerResult<StockTransaction>> ReverseAsync(string id, string? reason, InventoryActor actor, CancellationToken ct)
    {
        var original = await transactions.GetByIdAsync(id, ct);
        if (!actor.CanSee(original))
        {
            return LedgerResult<StockTransaction>.Fail(404, "Transaction not found.");
        }

        if (original!.TransactionType == StockTransactionTypes.Reversal)
        {
            return LedgerResult<StockTransaction>.Fail(409, "A reversal cannot itself be reversed.");
        }

        if (original.Status == StockTransactionStatuses.Reversed)
        {
            return LedgerResult<StockTransaction>.Fail(409, $"{original.TransactionNumber} is already reversed.");
        }

        if (InventoryActor.Clean(reason) is null)
        {
            return LedgerResult<StockTransaction>.Fail(400, "A reason is required to reverse a transaction.");
        }

        var item = await items.GetByIdAsync(original.ItemId, ct);
        var warehouse = await warehouses.GetByIdAsync(original.WarehouseId, ct);
        if (item is null || warehouse is null)
        {
            return LedgerResult<StockTransaction>.Fail(409, "The item or warehouse of this transaction no longer exists.");
        }

        var source = new Place(warehouse, original.BinId is null ? null : await bins.GetByIdAsync(original.BinId, ct));
        Place? destination = null;
        if (original.ToWarehouseId is not null)
        {
            var to = await warehouses.GetByIdAsync(original.ToWarehouseId, ct);
            if (to is null) return LedgerResult<StockTransaction>.Fail(409, "The destination warehouse of this transfer no longer exists.");
            destination = new Place(to, original.ToBinId is null ? null : await bins.GetByIdAsync(original.ToBinId, ct));
        }

        var now = DateTime.UtcNow;
        var reversal = new StockTransaction
        {
            TransactionType = StockTransactionTypes.Reversal,
            TransactionDate = now,
            ItemId = original.ItemId,
            ItemCode = original.ItemCode,
            ItemName = original.ItemName,
            Uom = original.Uom,
            Quantity = original.Quantity,
            UnitCost = original.UnitCost,
            TotalCost = original.TotalCost,
            WarehouseId = original.WarehouseId,
            WarehouseCode = original.WarehouseCode,
            BinId = original.BinId,
            BinCode = original.BinCode,
            ToWarehouseId = original.ToWarehouseId,
            ToWarehouseCode = original.ToWarehouseCode,
            ToBinId = original.ToBinId,
            ToBinCode = original.ToBinCode,
            BatchNo = original.BatchNo,
            ReferenceType = original.ReferenceType,
            ReferenceId = original.ReferenceId,
            ReferenceNumber = original.ReferenceNumber,
            SourceModule = InventoryNumbers.Module,
            ReversalOfId = original.Id,
            Reason = InventoryActor.Clean(reason),
            Remarks = $"Reversal of {original.TransactionNumber} ({original.TransactionType})",
            ClientId = original.ClientId,
            TenantId = original.TenantId,
            CreatedBy = actor.UserName,
            CreatedAt = now,
            Status = StockTransactionStatuses.Posted,
        };
        reversal.TransactionNumber = await numbers.TransactionAsync(StockTransactionTypes.Reversal, original.ClientId, ct);

        try
        {
            await MongoTransactions.RunAsync(client, async token =>
            {
                // Re-read inside the transaction so two reversals of the same entry cannot both pass.
                var current = await transactions.GetByIdAsync(original.Id, token);
                if (current is null || current.Status == StockTransactionStatuses.Reversed)
                {
                    throw new InvalidOperationException($"{original.TransactionNumber} is already reversed.");
                }

                var shadow = new StockTransaction { TransactionType = original.TransactionType, Quantity = original.Quantity, UnitCost = original.UnitCost, BatchNo = original.BatchNo, ClientId = original.ClientId, TenantId = original.TenantId };
                await ApplyAsync(shadow, item, source, destination, 0, original.UnitCost, reverse: true, now, token);
                reversal.BalanceAfter = shadow.BalanceAfter;
                await transactions.CreateAsync(reversal, token);

                current.Status = StockTransactionStatuses.Reversed;
                current.ReversedById = reversal.Id;
                current.ReversedAt = now;
                current.ReversedBy = actor.UserName;
                current.UpdatedAt = now;
                current.UpdatedBy = actor.UserName;
                await transactions.UpdateAsync(current.Id, current, token);
            }, ct);
        }
        catch (InsufficientStockException exception)
        {
            return LedgerResult<StockTransaction>.Fail(409, $"Cannot reverse {original.TransactionNumber}: {exception.Message}", new { available = exception.Available });
        }
        catch (InvalidOperationException exception)
        {
            return LedgerResult<StockTransaction>.Fail(409, exception.Message);
        }

        return LedgerResult<StockTransaction>.Success(reversal, 201);
    }

    /// <summary>
    /// Moves the balances for one entry and fills in its cost and balance after. <paramref name="reverse"/> moves stock
    /// the other way (a reversal). <paramref name="fromReserved"/> is the part of an outbound quantity that was reserved.
    /// </summary>
    private async Task ApplyAsync(StockTransaction entry, InventoryItem item, Place source, Place? destination, double fromReserved, double? requestedCost,
        bool reverse, DateTime now, CancellationToken ct)
    {
        var sourceKey = Key(entry, item, source);
        var labels = Labels(item, source, entry.TenantId);

        var inbound = StockTransactionTypes.IsInbound(entry.TransactionType);
        var outbound = StockTransactionTypes.IsOutbound(entry.TransactionType);
        if (reverse) (inbound, outbound) = (outbound && entry.TransactionType != StockTransactionTypes.Transfer, inbound);

        if (entry.TransactionType == StockTransactionTypes.Transfer)
        {
            var from = reverse ? destination! : source;
            var to = reverse ? source : destination!;
            var taken = await TakeAsync(Key(entry, item, from), item, from, entry.Quantity, 0, now, ct);
            var cost = reverse ? entry.UnitCost : taken.AverageCost;
            await balances.AddAsync(Key(entry, item, to), Labels(item, to, entry.TenantId), entry.Quantity, cost, now, ct);
            entry.UnitCost = cost;
            entry.TotalCost = Math.Round(cost * entry.Quantity, 4);
            entry.BalanceAfter = taken.QuantityOnHand;
            return;
        }

        if (inbound)
        {
            // A receipt is valued at its own cost; a return / gain at the balance's current cost (else the item's standard cost).
            var current = reverse ? null : await balances.GetAsync(sourceKey, ct);
            var cost = requestedCost
                       ?? (entry.TransactionType == StockTransactionTypes.Receipt || current is null || current.AverageCost <= 0 ? item.UnitCost : current.AverageCost);
            var added = await balances.AddAsync(sourceKey, labels, entry.Quantity, cost, now, ct);
            entry.UnitCost = cost;
            entry.TotalCost = Math.Round(cost * entry.Quantity, 4);
            entry.BalanceAfter = added.QuantityOnHand;
        }
        else if (outbound)
        {
            var taken = await TakeAsync(sourceKey, item, source, entry.Quantity, fromReserved, now, ct);
            if (!reverse)
            {
                entry.UnitCost = taken.AverageCost;
                entry.TotalCost = Math.Round(taken.AverageCost * entry.Quantity, 4);
            }

            entry.BalanceAfter = taken.QuantityOnHand;
        }
    }

    private async Task<StockBalance> TakeAsync(BalanceKey key, InventoryItem item, Place place, double quantity, double fromReserved, DateTime now, CancellationToken ct)
    {
        var taken = await balances.TakeAsync(key, quantity, fromReserved, now, ct);
        if (taken is not null) return taken;

        var balance = await balances.GetAsync(key, ct);
        var available = balance is null ? 0 : balance.QuantityAvailable + fromReserved;
        throw Shortage(item, place, key, Math.Max(0, available), quantity);
    }

    private static InsufficientStockException Shortage(InventoryItem item, Place place, BalanceKey key, double available, double quantity)
    {
        var where = place.Bin is null ? place.Warehouse.Code : $"{place.Warehouse.Code}/{place.Bin.Code}";
        var batch = string.IsNullOrEmpty(key.Batch) ? string.Empty : $" batch {key.Batch}";
        return new InsufficientStockException($"Insufficient stock of {item.ItemCode}{batch} in {where}: {available} {item.Uom} available, {quantity} requested.", available);
    }

    // ---------------------------------------------------------------- reservations

    public async Task<LedgerResult<StockReservation>> ReserveAsync(CreateReservationRequest request, InventoryActor actor, CancellationToken ct)
    {
        if (!(request.Quantity > 0))
        {
            return LedgerResult<StockReservation>.Fail(400, "Quantity must be greater than zero.");
        }

        var clientId = actor.ClientFor(request.ClientId);
        var sourceModule = InventoryActor.Clean(request.SourceModule) ?? InventoryNumbers.Module;
        var externalReference = InventoryActor.Clean(request.ExternalReference);
        if (externalReference is not null)
        {
            var existing = await reservations.FindOneAsync(
                Builders<StockReservation>.Filter.Eq(x => x.ClientId, clientId)
                & Builders<StockReservation>.Filter.Eq(x => x.SourceModule, sourceModule)
                & Builders<StockReservation>.Filter.Eq(x => x.ExternalReference, externalReference), ct);
            if (existing is not null) return LedgerResult<StockReservation>.Success(existing, 200, duplicate: true);
        }

        var item = await FindItemAsync(request.ItemId, request.ItemCode, clientId, ct);
        if (item is null) return LedgerResult<StockReservation>.Fail(404, "Item not found.");

        var batch = InventoryActor.Clean(request.BatchNo);
        if (item.BatchTracked && batch is null)
        {
            return LedgerResult<StockReservation>.Fail(400, $"Item {item.ItemCode} is batch tracked: a batch number is required.");
        }

        var (place, error) = await FindPlaceAsync(request.WarehouseId, request.WarehouseCode, request.BinId, request.BinCode, clientId, "Warehouse", ct);
        if (place is null) return LedgerResult<StockReservation>.Fail(error!.Value.Status, error.Value.Message);

        var now = DateTime.UtcNow;
        var reservation = new StockReservation
        {
            ItemId = item.Id,
            ItemCode = item.ItemCode,
            ItemName = item.ItemName,
            Uom = item.Uom,
            WarehouseId = place.Warehouse.Id,
            WarehouseCode = place.Warehouse.Code,
            BinId = place.Bin?.Id,
            BinCode = place.Bin?.Code,
            BatchNo = batch,
            Quantity = request.Quantity,
            ReferenceType = InventoryActor.Clean(request.ReferenceType),
            ReferenceId = InventoryActor.Clean(request.ReferenceId),
            ReferenceNumber = InventoryActor.Clean(request.ReferenceNumber),
            SourceModule = sourceModule,
            ExternalReference = externalReference,
            RequiredBy = request.RequiredBy?.ToUniversalTime(),
            RequestedBy = InventoryActor.Clean(request.RequestedBy) ?? actor.UserName,
            Remarks = InventoryActor.Clean(request.Remarks),
            ClientId = clientId,
            TenantId = actor.TenantId,
            CreatedBy = actor.UserName,
            CreatedAt = now,
            Status = ReservationStatuses.Active,
        };
        reservation.ReservationNumber = await numbers.ReservationAsync(clientId, ct);

        try
        {
            await MongoTransactions.RunAsync(client, async token =>
            {
                var key = new BalanceKey(clientId, item.Id, place.Warehouse.Id, place.Bin?.Id, batch);
                if (await balances.ReserveAsync(key, request.Quantity, token) is null)
                {
                    var balance = await balances.GetAsync(key, token);
                    var available = Math.Max(0, balance?.QuantityAvailable ?? 0);
                    throw new InsufficientStockException(
                        $"Insufficient stock of {item.ItemCode} in {place.Warehouse.Code} to reserve: {available} {item.Uom} available, {request.Quantity} requested.", available);
                }

                await reservations.CreateAsync(reservation, token);
            }, ct);
        }
        catch (InsufficientStockException exception)
        {
            return LedgerResult<StockReservation>.Fail(409, exception.Message, new { available = exception.Available });
        }

        return LedgerResult<StockReservation>.Success(reservation, 201);
    }

    /// <summary>Issues reserved stock (all that is still open when no quantity is given).</summary>
    public async Task<LedgerResult<StockTransaction>> IssueReservationAsync(string id, IssueReservationRequest request, InventoryActor actor, CancellationToken ct)
    {
        var reservation = await reservations.GetByIdAsync(id, ct);
        if (!actor.CanSee(reservation)) return LedgerResult<StockTransaction>.Fail(404, "Reservation not found.");

        var type = StockTransactionTypes.Of(request.TransactionType) ?? StockTransactionTypes.Issue;
        return await PostAsync(new PostStockTransactionRequest(
            TransactionType: type,
            ItemId: reservation!.ItemId,
            ItemCode: null,
            Quantity: request.Quantity ?? reservation.QuantityOpen,
            UnitCost: null,
            WarehouseId: reservation.WarehouseId,
            WarehouseCode: null,
            BinId: reservation.BinId,
            BinCode: null,
            ToWarehouseId: null,
            ToWarehouseCode: null,
            ToBinId: null,
            ToBinCode: null,
            BatchNo: reservation.BatchNo,
            ReferenceType: reservation.ReferenceType,
            ReferenceId: reservation.ReferenceId,
            ReferenceNumber: reservation.ReferenceNumber,
            SourceModule: request.SourceModule ?? reservation.SourceModule,
            ExternalReference: request.ExternalReference,
            ReservationId: reservation.Id,
            Supplier: null,
            Reason: null,
            Remarks: request.Remarks ?? $"Issued against {reservation.ReservationNumber}",
            TransactionDate: null,
            ClientId: reservation.ClientId), actor, ct);
    }

    /// <summary>Gives open reserved stock back (all of it when no quantity is given).</summary>
    public async Task<LedgerResult<StockReservation>> ReleaseAsync(string id, ReleaseReservationRequest request, InventoryActor actor, CancellationToken ct)
    {
        var reservation = await reservations.GetByIdAsync(id, ct);
        if (!actor.CanSee(reservation)) return LedgerResult<StockReservation>.Fail(404, "Reservation not found.");
        if (!ReservationStatuses.IsOpen(reservation!.Status))
        {
            return LedgerResult<StockReservation>.Fail(409, $"Reservation {reservation.ReservationNumber} is {reservation.Status}.");
        }

        var quantity = request.Quantity ?? reservation.QuantityOpen;
        if (!(quantity > 0) || quantity > reservation.QuantityOpen + 1e-9)
        {
            return LedgerResult<StockReservation>.Fail(400, $"Quantity must be between 0 and the open {reservation.QuantityOpen} {reservation.Uom}.");
        }

        var now = DateTime.UtcNow;
        await MongoTransactions.RunAsync(client, async token =>
        {
            var key = new BalanceKey(reservation.ClientId, reservation.ItemId, reservation.WarehouseId, reservation.BinId, reservation.BatchNo);
            await balances.UnreserveAsync(key, quantity, token);
            reservation.QuantityReleased += quantity;
            CloseIfDone(reservation, now);
            if (InventoryActor.Clean(request.Reason) is { } reason)
            {
                reservation.Remarks = string.IsNullOrWhiteSpace(reservation.Remarks) ? $"Released: {reason}" : $"{reservation.Remarks} · Released: {reason}";
            }

            reservation.UpdatedBy = actor.UserName;
            reservation.UpdatedAt = now;
            await reservations.UpdateAsync(reservation.Id, reservation, token);
        }, ct);

        return LedgerResult<StockReservation>.Success(reservation);
    }

    private static void CloseIfDone(StockReservation reservation, DateTime now)
    {
        if (reservation.QuantityOpen <= 1e-9)
        {
            reservation.Status = reservation.QuantityIssued > 0 ? ReservationStatuses.Issued : ReservationStatuses.Released;
            reservation.ClosedAt = now;
        }
        else
        {
            reservation.Status = reservation.QuantityIssued > 0 ? ReservationStatuses.PartiallyIssued : ReservationStatuses.Active;
        }
    }

    // ---------------------------------------------------------------- lookups

    public async Task<InventoryItem?> FindItemAsync(string? id, string? code, string? clientId, CancellationToken ct)
    {
        InventoryItem? item = null;
        if (InventoryActor.Clean(id) is { } itemId)
        {
            item = await items.GetByIdAsync(itemId, ct);
        }
        else if (InventoryActor.Clean(code) is { } itemCode)
        {
            item = await items.FindOneAsync(Builders<InventoryItem>.Filter.Eq(x => x.ClientId, clientId) & Builders<InventoryItem>.Filter.Eq(x => x.ItemCode, itemCode), ct);
        }

        return item is not null && item.ClientId == clientId && !item.IsDeleted ? item : null;
    }

    private async Task<(Place? Place, (int Status, string Message)? Error)> FindPlaceAsync(string? warehouseId, string? warehouseCode, string? binId, string? binCode,
        string? clientId, string label, CancellationToken ct)
    {
        Warehouse? warehouse = null;
        if (InventoryActor.Clean(warehouseId) is { } wid)
        {
            warehouse = await warehouses.GetByIdAsync(wid, ct);
        }
        else if (InventoryActor.Clean(warehouseCode) is { } wcode)
        {
            warehouse = await warehouses.FindOneAsync(Builders<Warehouse>.Filter.Eq(x => x.ClientId, clientId) & Builders<Warehouse>.Filter.Eq(x => x.Code, wcode), ct);
        }
        else
        {
            return (null, (400, $"{label} is required."));
        }

        if (warehouse is null || warehouse.ClientId != clientId)
        {
            return (null, (404, $"{label} not found."));
        }

        StorageBin? bin = null;
        if (InventoryActor.Clean(binId) is { } bid)
        {
            bin = await bins.GetByIdAsync(bid, ct);
        }
        else if (InventoryActor.Clean(binCode) is { } bcode)
        {
            bin = await bins.FindOneAsync(Builders<StorageBin>.Filter.Eq(x => x.WarehouseId, warehouse.Id) & Builders<StorageBin>.Filter.Eq(x => x.Code, bcode), ct);
            if (bin is null) return (null, (404, $"Bin {bcode} not found in {warehouse.Code}."));
        }

        if (bin is not null && bin.WarehouseId != warehouse.Id)
        {
            return (null, (400, $"The bin is not in warehouse {warehouse.Code}."));
        }

        return (new Place(warehouse, bin), null);
    }

    private static BalanceKey Key(StockTransaction entry, InventoryItem item, Place place) =>
        new(entry.ClientId, item.Id, place.Warehouse.Id, place.Bin?.Id, entry.BatchNo);

    private static BalanceLabels Labels(InventoryItem item, Place place, string? tenantId) =>
        new(item.ItemCode, item.ItemName, item.Uom, place.Warehouse.Code, place.Bin?.Code, tenantId);
}
