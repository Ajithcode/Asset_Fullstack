using System.Text.RegularExpressions;
using A360.Wip.Domain.Entities;
using A360.Wip.Repository.Repositories.Operations;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.Wip.Api.Operations;

public sealed record CarrierLocation(string? StationId, string? ZoneId, string? LocationId, string? LocationName, DateTime? Since, DateTime? LastSeen, string Source);

/// <summary>
/// WIP item register, item ↔ carrier linking and traceability writing. Rules:
/// one active carrier link per item (also enforced by a unique partial index); transfers close the old link and open
/// the new one; while linked an item's location is its carrier's; after unlinking it keeps its last confirmed location.
/// </summary>
public sealed class WipTrackingService
{
    public const string ItemPrefix = "WIP-";
    public const string LinkPrefix = "LNK-";
    public const string TracePrefix = "TRC-";

    private readonly IWipStore<WipItem> _items;
    private readonly IWipStore<WipCarrierLink> _links;
    private readonly IWipStore<WipCarrierState> _carriers;
    private readonly IWipStore<TraceabilityEvent> _trace;
    private readonly IMongoDatabase _database;

    public WipTrackingService(
        IWipStore<WipItem> items,
        IWipStore<WipCarrierLink> links,
        IWipStore<WipCarrierState> carriers,
        IWipStore<TraceabilityEvent> trace,
        IMongoDatabase database)
    {
        _items = items;
        _links = links;
        _carriers = carriers;
        _trace = trace;
        _database = database;
    }

    public IWipStore<WipItem> Items => _items;

    public IWipStore<WipCarrierLink> Links => _links;

    // ------------------------------------------------------------------ items

    /// <summary>Finds an item by id, WIP item no., serial, barcode, RFID EPC or external ref (exact, case-insensitive).</summary>
    public async Task<WipItem?> ResolveAsync(string? clientId, string? identifier, CancellationToken ct)
    {
        identifier = OperationText.Clean(identifier);
        if (identifier is null) return null;

        if (A360.Repository.Repositories.MongoObjectId.IsValid(identifier))
        {
            var byId = await _items.GetScopedAsync(identifier, clientId, ct);
            if (byId is not null) return byId;
        }

        var rx = new BsonRegularExpression($"^{Regex.Escape(identifier)}$", "i");
        var f = _items.Filter;

        return await _items.FirstOrDefaultAsync(
            _items.Scope(clientId) & f.Or(f.Regex(x => x.WipItemNo, rx), f.Regex(x => x.SerialNo, rx), f.Regex(x => x.Barcode, rx),
                f.Regex(x => x.RfidEpc, rx), f.Regex(x => x.ExternalRef, rx)),
            Builders<WipItem>.Sort.Descending(x => x.CreatedAt), ct);
    }

    /// <summary>Whether another live item already uses this serial / barcode / EPC.</summary>
    public async Task<string?> DuplicateIdentifierAsync(string? clientId, WipItem item, CancellationToken ct)
    {
        var f = _items.Filter;
        var others = _items.Scope(clientId) & f.In(x => x.WipStatus, WipItemStatuses.Active);
        if (!string.IsNullOrWhiteSpace(item.Id)) others &= f.Ne(x => x.Id, item.Id);

        foreach (var (name, value, field) in new[] { ("Serial No.", item.SerialNo, "serial_no"), ("Barcode", item.Barcode, "barcode"), ("RFID EPC", item.RfidEpc, "rfid_epc") })
        {
            if (string.IsNullOrWhiteSpace(value)) continue;
            var rx = new BsonRegularExpression($"^{Regex.Escape(value.Trim())}$", "i");
            if (await _items.CountAsync(others & f.Regex(field, rx), ct) > 0) return $"{name} '{value}' is already on an active WIP item.";
        }

        return null;
    }

    public async Task<WipItem> RegisterAsync(WipItem item, OpContext ctx, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        item.WipItemNo = OperationText.Clean(item.WipItemNo) ?? await _items.NextNumberAsync(item.ClientId, "wip_item_no", ItemPrefix, 7, ct);
        item.Status = item.WipStatus;
        item.CreatedAt ??= now;
        item.CreatedBy ??= ctx.UserName;
        item.LastSeenAt ??= ctx.When(now);

        item = await _items.CreateAsync(item, ct);

        await TraceAsync(item, TraceDimensions.Process, "Registered", ctx, ct, remarks: item.ExternalRef is null ? null : $"External ref {item.ExternalRef}");
        return item;
    }

    public async Task SaveItemAsync(WipItem item, OpContext ctx, CancellationToken ct)
    {
        item.Status = item.WipStatus;
        item.UpdatedAt = DateTime.UtcNow;
        item.UpdatedBy = ctx.UserName;
        await _items.UpdateAsync(item.Id, item, ct);
    }

    /// <summary>Moves an item to a stage / station, keeping previous station and stage entry time.</summary>
    public async Task MoveItemToStageAsync(WipItem item, JobOrder order, JobStageInstance stage, string? nextStationId, OpContext ctx, CancellationToken ct)
    {
        var now = ctx.When(DateTime.UtcNow);

        if (item.CurrentStationId != stage.StationId)
        {
            item.PreviousStationId = item.CurrentStationId;
        }

        if (item.CurrentStageNo != stage.StageNo)
        {
            item.StageEntryAt = now;
        }

        item.JobOrderId ??= order.Id;
        item.JobOrderNo ??= order.JobOrderNo;
        item.CurrentProcessCode = order.ProcessCode;
        item.CurrentStageNo = stage.StageNo;
        item.CurrentStageName = stage.StageName;
        item.CurrentStationId = stage.StationId ?? item.CurrentStationId;
        item.NextExpectedStationId = nextStationId;
        item.LastSeenAt = now;
        item.WipStatus = stage.Status == StageStatuses.InProgress ? WipItemStatuses.InProcess
            : stage.Status == StageStatuses.Rework ? WipItemStatuses.Rework
            : WipItemStatuses.InQueue;

        await SaveItemAsync(item, ctx, ct);
        await TraceAsync(item, TraceDimensions.Process, $"Stage {stage.StageNo} {stage.StageName}: {stage.Status}", ctx, ct,
            stageNo: stage.StageNo, stageName: stage.StageName, stationId: stage.StationId);
    }

    // ------------------------------------------------------------------ links

    public Task<WipCarrierLink?> ActiveCarrierLinkAsync(string itemId, CancellationToken ct) =>
        _links.FirstOrDefaultAsync(_links.Filter.Eq(x => x.WipItemId, itemId) & _links.Filter.Eq(x => x.IsActive, true)
            & _links.Filter.Eq(x => x.RelationshipType, WipLinkTypes.ItemOnCarrier) & _links.Filter.Ne(x => x.IsDeleted, true), cancellationToken: ct);

    public Task<List<WipCarrierLink>> CarrierContentsAsync(string? clientId, string carrierId, CancellationToken ct) =>
        _links.FindAsync(_links.Scope(clientId) & _links.Filter.Eq(x => x.CarrierId, carrierId) & _links.Filter.Eq(x => x.IsActive, true)
            & _links.Filter.Eq(x => x.RelationshipType, WipLinkTypes.ItemOnCarrier), Builders<WipCarrierLink>.Sort.Ascending(x => x.LinkedFrom), cancellationToken: ct);

    /// <summary>Puts an item on a carrier. Refuses if the item is already active on another carrier (use transfer).</summary>
    public async Task<OperationResult<WipCarrierLink>> LinkAsync(
        WipItem item, string carrierId, string? jobOrderId, string? jobOrderNo, string? method, string? locationId, OpContext ctx, CancellationToken ct, string? remarks = null)
    {
        carrierId = carrierId.Trim();

        if (item.WipStatus is WipItemStatuses.Completed or WipItemStatuses.Scrapped)
        {
            return OperationResult<WipCarrierLink>.Conflict($"{Label(item)} is {item.WipStatus} and cannot be linked.");
        }

        var active = await ActiveCarrierLinkAsync(item.Id, ct);

        if (active is not null)
        {
            return string.Equals(active.CarrierId, carrierId, StringComparison.OrdinalIgnoreCase)
                ? OperationResult<WipCarrierLink>.Success(active)
                : OperationResult<WipCarrierLink>.Conflict($"{Label(item)} is already on carrier {active.CarrierId} (link {active.LinkNo}). Use transfer to move it.");
        }

        var now = ctx.When(DateTime.UtcNow);
        var location = await CarrierLocationAsync(item.ClientId, carrierId, ct);
        var link = new WipCarrierLink
        {
            LinkNo = await _links.NextNumberAsync(item.ClientId, "link_no", LinkPrefix, 7, ct),
            RelationshipType = WipLinkTypes.ItemOnCarrier,
            JobOrderId = jobOrderId ?? item.JobOrderId,
            JobOrderNo = jobOrderNo ?? item.JobOrderNo,
            CarrierId = carrierId,
            WipItemId = item.Id,
            ChildRef = item.WipItemNo,
            SerialNo = item.SerialNo,
            BatchNo = item.BatchNo,
            Quantity = item.Quantity,
            LinkedFrom = now,
            LinkedBy = ctx.UserName,
            LinkLocationId = OperationText.Clean(locationId) ?? location?.LocationId ?? item.LastLocationId,
            LinkMethod = LinkMethods.Normalize(method),
            IsActive = true,
            Status = "Active",
            Remarks = OperationText.Clean(remarks),
            ClientId = item.ClientId,
            TenantId = item.TenantId,
            CreatedBy = ctx.UserName,
            CreatedAt = DateTime.UtcNow
        };

        try
        {
            link = await _links.CreateAsync(link, ct);
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            return OperationResult<WipCarrierLink>.Conflict($"{Label(item)} was linked to another carrier at the same moment. Refresh and retry.");
        }

        item.CarrierId = carrierId;
        if (location is not null) ApplyLocation(item, location, "Carrier");
        await SaveItemAsync(item, ctx, ct);
        await TraceAsync(item, TraceDimensions.Link, $"Linked to carrier {carrierId}", ctx, ct, carrierId: carrierId, locationId: link.LinkLocationId);

        return OperationResult<WipCarrierLink>.Success(link);
    }

    /// <summary>Takes an item off its carrier. The item keeps the carrier's last location as its last confirmed location.</summary>
    public async Task<OperationResult<WipCarrierLink>> UnlinkAsync(WipItem item, string? locationId, OpContext ctx, CancellationToken ct, string? remarks = null)
    {
        var active = await ActiveCarrierLinkAsync(item.Id, ct);
        if (active is null) return OperationResult<WipCarrierLink>.Conflict($"{Label(item)} is not on a carrier.");

        var location = await CarrierLocationAsync(item.ClientId, active.CarrierId!, ct);
        var now = ctx.When(DateTime.UtcNow);

        active.IsActive = false;
        active.Status = "Closed";
        active.LinkedUntil = now;
        active.UnlinkedBy = ctx.UserName;
        active.UnlinkLocationId = OperationText.Clean(locationId) ?? location?.LocationId ?? item.LastLocationId;
        active.Remarks = OperationText.Clean(remarks) ?? active.Remarks;
        active.UpdatedAt = DateTime.UtcNow;
        active.UpdatedBy = ctx.UserName;
        await _links.UpdateAsync(active.Id, active, ct);

        if (location is not null) ApplyLocation(item, location, "Carrier (last)");
        if (OperationText.Clean(locationId) is { } explicitLocation) { item.LastLocationId = explicitLocation; item.LocationSource = ctx.Source; }
        item.CarrierId = null;
        await SaveItemAsync(item, ctx, ct);
        await TraceAsync(item, TraceDimensions.Link, $"Removed from carrier {active.CarrierId}", ctx, ct, carrierId: active.CarrierId, locationId: active.UnlinkLocationId);

        return OperationResult<WipCarrierLink>.Success(active);
    }

    /// <summary>Moves an item from its current carrier to another: closes the old link, opens the new one, restores on failure.</summary>
    public async Task<OperationResult<WipCarrierLink>> TransferAsync(WipItem item, string toCarrierId, string? method, OpContext ctx, CancellationToken ct, string? remarks = null)
    {
        var active = await ActiveCarrierLinkAsync(item.Id, ct);

        if (active is not null && string.Equals(active.CarrierId, toCarrierId.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return OperationResult<WipCarrierLink>.Success(active);
        }

        if (active is not null)
        {
            var closed = await UnlinkAsync(item, null, ctx, ct, remarks ?? $"Transferred to {toCarrierId}");
            if (!closed.Ok) return closed;
        }

        var opened = await LinkAsync(item, toCarrierId, active?.JobOrderId, active?.JobOrderNo, method, null, ctx, ct, remarks);

        if (!opened.Ok && active is not null)
        {
            // Put the item back on its original carrier so it never ends up unaccounted for.
            active.IsActive = true;
            active.Status = "Active";
            active.LinkedUntil = null;
            active.UnlinkedBy = null;
            await _links.UpdateAsync(active.Id, active, ct);
            item.CarrierId = active.CarrierId;
            await SaveItemAsync(item, ctx, ct);
            return opened;
        }

        if (opened.Ok && active is not null)
        {
            active.TransferredToLinkId = opened.Value!.Id;
            await _links.UpdateAsync(active.Id, active, ct);
        }

        return opened;
    }

    /// <summary>A job-level association (carrier / machine / material / item on job).</summary>
    public async Task<OperationResult<WipCarrierLink>> LinkToJobAsync(
        JobOrder order, string relationshipType, string childRef, double quantity, string? method, OpContext ctx, CancellationToken ct, string? remarks = null)
    {
        var type = WipLinkTypes.Normalize(relationshipType);

        if (type is null or WipLinkTypes.ItemOnCarrier)
        {
            return OperationResult<WipCarrierLink>.Invalid("RelationshipType", "Use CarrierOnJob, MachineOnJob, MaterialOnJob, ItemOnJob or ProductInBatch.");
        }

        var existing = await _links.FirstOrDefaultAsync(_links.Scope(order.ClientId) & _links.Filter.Eq(x => x.JobOrderId, order.Id)
            & _links.Filter.Eq(x => x.RelationshipType, type) & _links.Filter.Eq(x => x.ChildRef, childRef.Trim()) & _links.Filter.Eq(x => x.IsActive, true), cancellationToken: ct);

        if (existing is not null) return OperationResult<WipCarrierLink>.Success(existing);

        var link = await _links.CreateAsync(new WipCarrierLink
        {
            LinkNo = await _links.NextNumberAsync(order.ClientId, "link_no", LinkPrefix, 7, ct),
            RelationshipType = type,
            JobOrderId = order.Id,
            JobOrderNo = order.JobOrderNo,
            CarrierId = type == WipLinkTypes.CarrierOnJob ? childRef.Trim() : null,
            ChildRef = childRef.Trim(),
            Quantity = quantity <= 0 ? 1 : quantity,
            LinkedFrom = ctx.When(DateTime.UtcNow),
            LinkedBy = ctx.UserName,
            LinkMethod = LinkMethods.Normalize(method),
            IsActive = true,
            Status = "Active",
            Remarks = OperationText.Clean(remarks),
            ClientId = order.ClientId,
            TenantId = order.TenantId,
            CreatedBy = ctx.UserName,
            CreatedAt = DateTime.UtcNow
        }, ct);

        return OperationResult<WipCarrierLink>.Success(link);
    }

    public async Task<OperationResult<WipCarrierLink>> CloseJobLinkAsync(WipCarrierLink link, OpContext ctx, CancellationToken ct)
    {
        if (!link.IsActive) return OperationResult<WipCarrierLink>.Success(link);

        link.IsActive = false;
        link.Status = "Closed";
        link.LinkedUntil = ctx.When(DateTime.UtcNow);
        link.UnlinkedBy = ctx.UserName;
        link.UpdatedAt = DateTime.UtcNow;
        await _links.UpdateAsync(link.Id, link, ct);

        return OperationResult<WipCarrierLink>.Success(link);
    }

    // ------------------------------------------------------------------ carrier location

    /// <summary>
    /// The carrier's last known location: WIP's own carrier state (fed by device events), else the latest
    /// Tracking LocationEvent of the asset (read-only), else null.
    /// </summary>
    public async Task<CarrierLocation?> CarrierLocationAsync(string? clientId, string carrierId, CancellationToken ct)
    {
        var state = await _carriers.FirstOrDefaultAsync(_carriers.Scope(clientId) & _carriers.Filter.Eq(x => x.CarrierId, carrierId), cancellationToken: ct);

        if (state is not null)
        {
            return new CarrierLocation(state.StationId, state.ZoneId, state.LocationId, state.LocationName, state.EnteredAt, state.LastSeenAt, state.Source ?? "Tracking");
        }

        try
        {
            var events = _database.GetCollection<BsonDocument>("LocationEvent");
            var latest = await events.Find(Builders<BsonDocument>.Filter.Eq("asset_id", carrierId))
                .Sort(Builders<BsonDocument>.Sort.Descending("event_time"))
                .Limit(1)
                .FirstOrDefaultAsync(ct);

            if (latest is null) return null;

            var zone = latest.TryGetValue("zone_name", out var z) && z.IsString ? z.AsString : null;
            DateTime? at = latest.TryGetValue("event_time", out var t) && t.IsValidDateTime ? t.ToUniversalTime() : null;

            return new CarrierLocation(null, zone, zone, zone, at, at, "Tracking LocationEvent");
        }
        catch (MongoException)
        {
            return null;
        }
    }

    /// <summary>Updates the carrier's WIP-side position and the location of every item currently on it.</summary>
    public async Task<WipCarrierState> UpdateCarrierPositionAsync(
        string? clientId, string? tenantId, string carrierId, string? trackerId, string? stationId, string? zoneId, string? locationId, string? locationName,
        OpContext ctx, CancellationToken ct)
    {
        var now = ctx.When(DateTime.UtcNow);
        var state = await _carriers.FirstOrDefaultAsync(_carriers.Scope(clientId) & _carriers.Filter.Eq(x => x.CarrierId, carrierId), cancellationToken: ct);
        var moved = state is null || state.StationId != stationId || state.ZoneId != zoneId;

        state ??= new WipCarrierState { CarrierId = carrierId, ClientId = clientId, TenantId = tenantId, CreatedAt = DateTime.UtcNow };
        state.TrackerId = trackerId ?? state.TrackerId;
        state.StationId = stationId;
        state.ZoneId = zoneId;
        state.LocationId = locationId ?? zoneId;
        state.LocationName = locationName ?? state.LocationName;
        state.LastSeenAt = now;
        state.Source = ctx.Source;
        if (moved) state.EnteredAt = now;
        state.UpdatedAt = DateTime.UtcNow;

        if (string.IsNullOrWhiteSpace(state.Id)) state = await _carriers.CreateAsync(state, ct);
        else await _carriers.UpdateAsync(state.Id, state, ct);

        if (moved)
        {
            var location = new CarrierLocation(stationId, zoneId, state.LocationId, state.LocationName, state.EnteredAt, now, "Carrier");

            foreach (var link in await CarrierContentsAsync(clientId, carrierId, ct))
            {
                if (link.WipItemId is null || await _items.GetByIdAsync(link.WipItemId, ct) is not { } item) continue;

                if (item.CurrentStationId != stationId && stationId is not null)
                {
                    item.PreviousStationId = item.CurrentStationId;
                    item.CurrentStationId = stationId;
                }

                ApplyLocation(item, location, "Carrier");
                await SaveItemAsync(item, ctx, ct);
                await TraceAsync(item, TraceDimensions.Location, $"Moved with carrier {carrierId} to {stationId ?? zoneId ?? locationId}", ctx, ct,
                    carrierId: carrierId, stationId: stationId, zoneId: zoneId, locationId: state.LocationId);
            }
        }

        return state;
    }

    public Task<List<WipCarrierState>> CarrierStatesAsync(string? clientId, CancellationToken ct) =>
        _carriers.FindAsync(_carriers.Scope(clientId), cancellationToken: ct);

    private static void ApplyLocation(WipItem item, CarrierLocation location, string source)
    {
        item.LastLocationId = location.LocationId ?? item.LastLocationId;
        item.LastZoneId = location.ZoneId ?? item.LastZoneId;
        item.LastLocationName = location.LocationName ?? item.LastLocationName;
        item.LocationSource = source;
        if (location.LastSeen is { } seen && (item.LastSeenAt is null || seen > item.LastSeenAt)) item.LastSeenAt = seen;
    }

    // ------------------------------------------------------------------ traceability

    public async Task<TraceabilityEvent> TraceAsync(
        WipItem? item,
        string dimension,
        string eventType,
        OpContext ctx,
        CancellationToken ct,
        JobOrder? order = null,
        int? stageNo = null,
        string? stageName = null,
        string? carrierId = null,
        string? stationId = null,
        string? zoneId = null,
        string? locationId = null,
        string? machineId = null,
        IEnumerable<string>? inputBatches = null,
        IEnumerable<string>? inputItemCodes = null,
        string? batchNo = null,
        string? parentBatch = null,
        IEnumerable<string>? childBatches = null,
        double? quantity = null,
        string? result = null,
        string? remarks = null,
        bool isManual = false,
        string? manualReason = null)
    {
        var now = DateTime.UtcNow;

        return await _trace.CreateAsync(new TraceabilityEvent
        {
            TraceNo = await _trace.NextNumberAsync(item?.ClientId ?? order?.ClientId, "trace_no", TracePrefix, 8, ct),
            Dimension = dimension,
            EventType = eventType,
            WipItemId = item?.Id,
            SerialNo = item?.SerialNo,
            BatchNo = batchNo ?? item?.BatchNo ?? order?.BatchNo,
            ProductCode = item?.ItemCode ?? order?.ProductCode,
            JobOrderId = item?.JobOrderId ?? order?.Id,
            JobOrderNo = item?.JobOrderNo ?? order?.JobOrderNo,
            StageNo = stageNo ?? item?.CurrentStageNo ?? order?.CurrentStageNo,
            StageName = stageName ?? item?.CurrentStageName ?? order?.CurrentStageName,
            CarrierId = carrierId ?? item?.CarrierId,
            StationId = stationId ?? ctx.StationId ?? item?.CurrentStationId,
            ZoneId = zoneId ?? item?.LastZoneId,
            LocationId = locationId ?? item?.LastLocationId,
            Operator = ctx.UserName,
            MachineId = machineId,
            InputBatches = OperationText.CleanList(inputBatches),
            InputItemCodes = OperationText.CleanList(inputItemCodes),
            ParentBatch = OperationText.Clean(parentBatch),
            ChildBatches = OperationText.CleanList(childBatches),
            Quantity = quantity,
            Result = result,
            EventTime = ctx.When(now),
            Source = EventSources.Normalize(ctx.Source),
            DeviceEventId = ctx.DeviceEventId,
            IsManual = isManual,
            ManualReason = OperationText.Clean(manualReason),
            Remarks = OperationText.Clean(remarks),
            ClientId = item?.ClientId ?? order?.ClientId,
            TenantId = item?.TenantId ?? order?.TenantId,
            CreatedBy = ctx.UserName,
            CreatedAt = now
        }, ct);
    }

    public static string Label(WipItem item) => item.SerialNo ?? item.WipItemNo;
}
