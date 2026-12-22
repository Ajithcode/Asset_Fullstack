using System.Text.RegularExpressions;
using A360.Security;
using A360.Wip.Api.Operations;
using A360.Wip.Domain.Entities;
using A360.Wip.Repository.Repositories;
using A360.Wip.Repository.Repositories.Operations;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.Wip.Api.Endpoints;

public sealed record DeviceEventRequest(
    string? SourceSystem,
    string? SourceEventId,
    string? EventType,
    string? Technology,
    string? DeviceId,
    string? AssetId,
    string? Identifier,
    string? JobOrderNo,
    string? StationId,
    string? ZoneId,
    string? LocationId,
    double? Value,
    string? Unit,
    string? Result,
    DateTime? EventTime,
    Dictionary<string, object?>? Payload);

public sealed record SaveWorkCenterRequest(
    string? WorkCenterCode,
    string? WorkCenterName,
    string? Plant,
    string? ProductionLine,
    string? LocationId,
    string? SiteId,
    int? Capacity,
    int? MaxWip,
    List<string>? EquipmentAssetIds,
    string? CalendarId,
    List<WorkStationDto>? Stations,
    string? Status,
    double? TargetCycleMinutes = null,
    double? CapacityHoursPerDay = null);

public sealed record WorkStationDto(
    string? StationCode,
    string? StationName,
    string? StationType,
    string? LocationId,
    string? ZoneId,
    int? Capacity,
    int? MaxWip,
    int? MaxDwellMinutes,
    List<string>? EquipmentAssetIds,
    bool? IsActive);

/// <summary>
/// Phase 3 – IoT-enabled visibility:
/// /api/wip-device-events (ingest normalized device events, idempotent), /api/work-centers (Operational Locations &amp; Work
/// Centers mapped to central locations / zones), /api/live-wip (live KPIs, station occupancy, search, queues, aging, blink).
/// </summary>
public static class LiveWipEndpoints
{
    public static IEndpointRouteBuilder MapLiveWipEndpoints(this IEndpointRouteBuilder routes)
    {
        var events = routes.MapGroup("/api/wip-device-events").WithTags("WipDeviceEvents");
        events.MapPost("", IngestAsync).WithName("IngestWipDeviceEvent");
        events.MapPost("/batch", IngestBatchAsync).WithName("IngestWipDeviceEvents");
        events.MapGet("", EventsAsync).WithName("GetWipDeviceEvents");
        events.MapGet("/types", () => Results.Ok(DeviceEventTypes.All)).WithName("GetWipDeviceEventTypes");

        var centers = routes.MapGroup("/api/work-centers").WithTags("OperationalLocations");
        centers.MapGet("", WorkCentersAsync).WithName("GetWorkCenters");
        centers.MapGet("/stations", StationsAsync).WithName("GetWorkStations");
        centers.MapGet("/{id}", WorkCenterAsync).WithName("GetWorkCenterById");
        centers.MapPost("", CreateWorkCenterAsync).WithName("CreateWorkCenter");
        centers.MapPut("/{id}", UpdateWorkCenterAsync).WithName("UpdateWorkCenter");
        centers.MapDelete("/{id}", DeleteWorkCenterAsync).WithName("DeleteWorkCenter");

        var live = routes.MapGroup("/api/live-wip").WithTags("LiveWip");
        live.MapGet("/summary", SummaryAsync).WithName("GetLiveWipSummary");
        live.MapGet("/stations", OccupancyAsync).WithName("GetLiveWipStations");
        live.MapGet("/items", ItemsAsync).WithName("GetLiveWipItems");
        live.MapGet("/search", SearchAsync).WithName("SearchLiveWip");
        live.MapGet("/queues", QueuesAsync).WithName("GetLiveWipQueues");
        live.MapGet("/aging", AgingAsync).WithName("GetLiveWipAging");
        live.MapPost("/monitor/run", RunMonitorAsync).WithName("RunWipMonitor");
        live.MapPost("/carriers/{carrierId}/blink", BlinkAsync).WithName("BlinkCarrierTracker");

        return routes;
    }

    // ------------------------------------------------------------------ device events

    private static async Task<IResult> IngestAsync(DeviceEventRequest request, DeviceEventService service, ICurrentUserAccessor user, CancellationToken ct)
    {
        var (ev, error) = Build(request, user);
        if (ev is null) return error!;

        var (saved, duplicate) = await service.IngestAsync(ev, ct);
        return duplicate ? Results.Ok(new { duplicate = true, saved.Id, saved.ProcessingStatus }) : Results.Ok(saved);
    }

    private static async Task<IResult> IngestBatchAsync(List<DeviceEventRequest> requests, DeviceEventService service, ICurrentUserAccessor user, CancellationToken ct)
    {
        if (requests is not { Count: > 0 and <= 1000 }) return Results.ValidationProblem(new Dictionary<string, string[]> { ["Events"] = ["Send 1–1000 events."] });

        var results = new List<object>();

        // Device clocks decide the order: offline buffers replayed late are processed in event-time order.
        foreach (var request in requests.OrderBy(r => r.EventTime ?? DateTime.MaxValue))
        {
            var (ev, error) = Build(request, user);
            if (ev is null) { results.Add(new { request.SourceEventId, status = "Rejected" }); continue; }

            var (saved, duplicate) = await service.IngestAsync(ev, ct);
            results.Add(new { saved.SourceEventId, saved.Id, status = duplicate ? "Duplicate" : saved.ProcessingStatus, notes = saved.ProcessingNotes });
        }

        return Results.Ok(results);
    }

    private static async Task<IResult> EventsAsync(
        DeviceEventService service, ICurrentUserAccessor user, CancellationToken ct,
        string? eventType = null, string? deviceId = null, string? assetId = null, string? status = null, int page = 1, int pageSize = 50)
    {
        var store = service.Events;
        var f = store.Filter;
        var filter = store.Scope(user.GetCurrentUser()?.ClientId);

        if (DeviceEventTypes.Normalize(eventType) is { } t) filter &= f.Eq(x => x.EventType, t);
        if (!string.IsNullOrWhiteSpace(deviceId)) filter &= f.Eq(x => x.DeviceId, deviceId.Trim());
        if (!string.IsNullOrWhiteSpace(assetId)) filter &= f.Eq(x => x.AssetId, assetId.Trim());
        if (!string.IsNullOrWhiteSpace(status)) filter &= f.Eq(x => x.ProcessingStatus, status.Trim());

        page = Math.Max(1, page);
        pageSize = pageSize is < 1 or > 500 ? 50 : pageSize;

        return Results.Ok(new
        {
            items = await store.FindAsync(filter, Builders<WipDeviceEvent>.Sort.Descending(x => x.EventTime), (page - 1) * pageSize, pageSize, ct),
            totalCount = await store.CountAsync(filter, ct),
            page,
            pageSize
        });
    }

    private static (WipDeviceEvent? Event, IResult? Error) Build(DeviceEventRequest r, ICurrentUserAccessor user)
    {
        var errors = new Dictionary<string, string[]>();
        if (OperationText.Clean(r.SourceEventId) is null) errors["SourceEventId"] = ["The source event id is required (it makes ingestion idempotent)."];
        if (DeviceEventTypes.Normalize(r.EventType) is null) errors["EventType"] = [$"Event type must be one of: {string.Join(", ", DeviceEventTypes.All)}."];
        if (errors.Count > 0) return (null, Results.ValidationProblem(errors));

        var me = user.GetCurrentUser();
        var now = DateTime.UtcNow;

        return (new WipDeviceEvent
        {
            SourceSystem = OperationText.Clean(r.SourceSystem) ?? "Tracking",
            SourceEventId = r.SourceEventId!.Trim(),
            EventType = DeviceEventTypes.Normalize(r.EventType)!,
            Technology = OperationText.Clean(r.Technology),
            DeviceId = OperationText.Clean(r.DeviceId),
            AssetId = OperationText.Clean(r.AssetId),
            Identifier = OperationText.Clean(r.Identifier),
            JobOrderNo = OperationText.Clean(r.JobOrderNo),
            StationId = OperationText.Clean(r.StationId),
            ZoneId = OperationText.Clean(r.ZoneId),
            LocationId = OperationText.Clean(r.LocationId),
            Value = r.Value,
            Unit = OperationText.Clean(r.Unit),
            Result = OperationText.Clean(r.Result),
            EventTime = r.EventTime is { } t && t <= now.AddMinutes(5) ? t.ToUniversalTime() : now,
            Payload = r.Payload is null ? null : BsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(r.Payload)),
            ClientId = me?.ClientId,
            TenantId = me?.TenantId,
            CreatedBy = me?.UserName ?? "device"
        }, null);
    }

    // ------------------------------------------------------------------ work centers

    private static async Task<IResult> WorkCentersAsync(IWipStore<WorkCenter> store, ICurrentUserAccessor user, CancellationToken ct, string? search = null)
    {
        var filter = store.Scope(user.GetCurrentUser()?.ClientId);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var rx = new BsonRegularExpression(Regex.Escape(search.Trim()), "i");
            filter &= store.Filter.Or(store.Filter.Regex(x => x.WorkCenterCode, rx), store.Filter.Regex(x => x.WorkCenterName, rx),
                store.Filter.Regex(x => x.ProductionLine, rx), store.Filter.Regex(x => x.Plant, rx), store.Filter.Regex("stations.station_code", rx));
        }

        return Results.Ok(await store.FindAsync(filter, Builders<WorkCenter>.Sort.Ascending(x => x.Plant).Ascending(x => x.WorkCenterCode), cancellationToken: ct));
    }

    private static async Task<IResult> StationsAsync(IWipStore<WorkCenter> store, ICurrentUserAccessor user, CancellationToken ct)
    {
        var centers = await store.FindAsync(store.Scope(user.GetCurrentUser()?.ClientId), cancellationToken: ct);

        return Results.Ok(centers.SelectMany(c => c.Stations.Select(s => new
        {
            workCenterId = c.Id,
            c.WorkCenterCode,
            c.WorkCenterName,
            c.Plant,
            c.ProductionLine,
            s.StationCode,
            s.StationName,
            s.StationType,
            s.LocationId,
            s.ZoneId,
            s.Capacity,
            s.MaxWip,
            s.MaxDwellMinutes,
            s.IsActive
        })));
    }

    private static async Task<IResult> WorkCenterAsync(string id, IWipStore<WorkCenter> store, ICurrentUserAccessor user, CancellationToken ct)
    {
        var center = await store.GetScopedAsync(id, user.GetCurrentUser()?.ClientId, ct);
        return center is null ? Results.NotFound() : Results.Ok(center);
    }

    private static async Task<IResult> CreateWorkCenterAsync(SaveWorkCenterRequest request, IWipStore<WorkCenter> store, IWipStore<JobStageInstance> stages, ICurrentUserAccessor user, CancellationToken ct)
    {
        var me = user.GetCurrentUser();
        var center = new WorkCenter { ClientId = me?.ClientId, TenantId = me?.TenantId, CreatedBy = me?.UserName, CreatedAt = DateTime.UtcNow };
        var error = await ApplyAsync(request, center, store, stages, ct);
        if (error is not null) return error;

        center = await store.CreateAsync(center, ct);
        return Results.Created($"/api/work-centers/{center.Id}", center);
    }

    private static async Task<IResult> UpdateWorkCenterAsync(string id, SaveWorkCenterRequest request, IWipStore<WorkCenter> store, IWipStore<JobStageInstance> stages, ICurrentUserAccessor user, CancellationToken ct)
    {
        var center = await store.GetScopedAsync(id, user.GetCurrentUser()?.ClientId, ct);
        if (center is null) return Results.NotFound();

        var error = await ApplyAsync(request, center, store, stages, ct);
        if (error is not null) return error;

        center.UpdatedBy = user.GetCurrentUser()?.UserName;
        center.UpdatedAt = DateTime.UtcNow;
        await store.UpdateAsync(center.Id, center, ct);
        return Results.Ok(center);
    }

    private static async Task<IResult> DeleteWorkCenterAsync(string id, IWipStore<WorkCenter> store, IWipStore<JobStageInstance> stages, ICurrentUserAccessor user, CancellationToken ct)
    {
        var center = await store.GetScopedAsync(id, user.GetCurrentUser()?.ClientId, ct);
        if (center is null) return Results.NotFound();

        var open = await OpenStagesAsync(stages, center.ClientId, center.Id, center.Stations.Select(s => s.StationCode), ct);
        if (open > 0) return Results.Conflict(new { message = $"{center.WorkCenterCode} has {open} open job stage(s). Finish or re-route them first." });

        center.IsDeleted = true;
        center.DeletedAt = DateTime.UtcNow;
        await store.UpdateAsync(center.Id, center, ct);
        return Results.NoContent();
    }

    /// <summary>Validates and applies; refuses to deactivate a work center / station that still has open job stages.</summary>
    private static async Task<IResult?> ApplyAsync(SaveWorkCenterRequest r, WorkCenter center, IWipStore<WorkCenter> store, IWipStore<JobStageInstance> stages, CancellationToken ct)
    {
        var errors = new Dictionary<string, string[]>();
        var code = OperationText.Clean(r.WorkCenterCode);
        var stations = (r.Stations ?? []).Where(s => OperationText.Clean(s.StationCode) is not null).ToList();

        if (code is null) errors["WorkCenterCode"] = ["Work center code is required."];
        if (OperationText.Clean(r.WorkCenterName) is null) errors["WorkCenterName"] = ["Work center name is required."];
        if (stations.GroupBy(s => s.StationCode!.Trim(), StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1)) errors["Stations"] = ["Station codes must be unique."];
        if (stations.Any(s => OperationText.Clean(s.StationName) is null)) errors["Stations"] = ["Every station needs a name."];
        if (errors.Count > 0) return Results.ValidationProblem(errors);

        var others = await store.FindAsync(store.Scope(center.ClientId) & store.Filter.Ne(x => x.Id, center.Id ?? string.Empty), cancellationToken: ct);

        if (others.Any(o => string.Equals(o.WorkCenterCode, code, StringComparison.OrdinalIgnoreCase)))
            return Results.Conflict(new { message = $"Work center code '{code}' is already in use." });

        var taken = others.SelectMany(o => o.Stations.Select(s => s.StationCode)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (stations.FirstOrDefault(s => taken.Contains(s.StationCode!.Trim())) is { } clash)
            return Results.Conflict(new { message = $"Station code '{clash.StationCode}' is used by another work center." });

        var zonesTaken = others.SelectMany(o => o.Stations.Select(s => s.ZoneId)).Where(z => z is not null).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (stations.FirstOrDefault(s => s.ZoneId is not null && zonesTaken.Contains(s.ZoneId.Trim())) is { } zoneClash)
            return Results.Conflict(new { message = $"Zone '{zoneClash.ZoneId}' is already mapped to another station." });

        var deactivating = (string.Equals(r.Status, "Inactive", StringComparison.OrdinalIgnoreCase) && center.Status != "Inactive")
            ? center.Stations.Select(s => s.StationCode).ToList()
            : center.Stations.Where(s => s.IsActive && stations.Any(n => string.Equals(n.StationCode?.Trim(), s.StationCode, StringComparison.OrdinalIgnoreCase) && n.IsActive == false)
                || !stations.Any(n => string.Equals(n.StationCode?.Trim(), s.StationCode, StringComparison.OrdinalIgnoreCase))).Select(s => s.StationCode).ToList();

        if (deactivating.Count > 0 && !string.IsNullOrWhiteSpace(center.Id))
        {
            var open = await OpenStagesAsync(stages, center.ClientId, null, deactivating, ct);
            if (open > 0) return Results.Conflict(new { message = $"Cannot deactivate or remove {string.Join(", ", deactivating)}: {open} open job stage(s) still use them." });
        }

        center.WorkCenterCode = code!;
        center.WorkCenterName = r.WorkCenterName!.Trim();
        center.Plant = OperationText.Clean(r.Plant);
        center.ProductionLine = OperationText.Clean(r.ProductionLine);
        center.LocationId = OperationText.Clean(r.LocationId);
        center.SiteId = OperationText.Clean(r.SiteId);
        center.Capacity = r.Capacity;
        center.MaxWip = r.MaxWip;
        if (r.TargetCycleMinutes is { } cycle) center.TargetCycleMinutes = cycle > 0 ? cycle : null;
        if (r.CapacityHoursPerDay is { } hours) center.CapacityHoursPerDay = hours > 0 ? hours : null;
        center.EquipmentAssetIds = OperationText.CleanList(r.EquipmentAssetIds);
        center.CalendarId = OperationText.Clean(r.CalendarId);
        center.Status = string.Equals(r.Status, "Inactive", StringComparison.OrdinalIgnoreCase) ? "Inactive" : "Active";
        center.Stations = stations.Select(s => new WorkStation
        {
            StationCode = s.StationCode!.Trim(),
            StationName = s.StationName!.Trim(),
            StationType = OperationText.Clean(s.StationType) ?? "Station",
            LocationId = OperationText.Clean(s.LocationId) ?? center.LocationId,
            ZoneId = OperationText.Clean(s.ZoneId),
            Capacity = s.Capacity,
            MaxWip = s.MaxWip,
            MaxDwellMinutes = s.MaxDwellMinutes,
            EquipmentAssetIds = OperationText.CleanList(s.EquipmentAssetIds),
            IsActive = s.IsActive ?? true
        }).ToList();

        return null;
    }

    private static Task<long> OpenStagesAsync(IWipStore<JobStageInstance> stages, string? clientId, string? workCenterId, IEnumerable<string> stationCodes, CancellationToken ct)
    {
        var f = stages.Filter;
        var where = f.In(x => x.StationId, stationCodes.ToList());
        if (workCenterId is not null) where = f.Or(where, f.Eq(x => x.WorkCenterId, workCenterId));

        return stages.CountAsync(stages.Scope(clientId) & where & f.Nin(x => x.Status, StageStatuses.Done), ct);
    }

    // ------------------------------------------------------------------ live

    /// <summary>
    /// Live WIP KPIs, optionally for one work center or station (items at its stations), with the work center's target
    /// cycle time. carrierType (e.g. Trolley) limits the active-carrier count to that carrier type.
    /// </summary>
    private static async Task<IResult> SummaryAsync(
        IWipStore<WipItem> items, IWipStore<WipCarrierLink> links, IWipStore<JobStageInstance> stages, IWipStore<JobExecutionEvent> events,
        IWipStore<WorkCenter> centers, IWipStore<WipCarrierState> carrierStates, IJobOrderRepository orders, ICurrentUserAccessor user, CancellationToken ct,
        string? workCenterId = null, string? stationId = null, string? carrierType = null)
    {
        var clientId = user.GetCurrentUser()?.ClientId;
        var now = DateTime.UtcNow;
        var today = now.Date;
        var (center, stationCodes) = await ScopeStationsAsync(centers, clientId, workCenterId, stationId, ct);
        if (workCenterId is not null && center is null) return Results.NotFound(new { message = $"Work center {workCenterId} not found." });

        var itemScope = items.Scope(clientId);
        if (stationCodes is not null) itemScope &= items.Filter.In(x => x.CurrentStationId, stationCodes);
        var active = await items.FindAsync(itemScope & items.Filter.In(x => x.WipStatus, WipItemStatuses.Active), cancellationToken: ct);
        var completedFilter = items.Scope(clientId) & items.Filter.Gte(x => x.CompletedAt, today);
        if (stationCodes is not null) completedFilter &= items.Filter.Or(items.Filter.In(x => x.CurrentStationId, stationCodes), items.Filter.In(x => x.PreviousStationId, stationCodes));
        var completedToday = await items.FindAsync(completedFilter, cancellationToken: ct);
        var activeCarrierIds = (await links.FindAsync(links.Scope(clientId) & links.Filter.Eq(x => x.IsActive, true) & links.Filter.Eq(x => x.RelationshipType, WipLinkTypes.ItemOnCarrier), cancellationToken: ct))
            .Select(l => l.CarrierId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (stationCodes is not null) activeCarrierIds.IntersectWith(active.Select(i => i.CarrierId).OfType<string>());
        if (!string.IsNullOrWhiteSpace(carrierType))
        {
            var typed = (await carrierStates.FindAsync(carrierStates.Scope(clientId), cancellationToken: ct))
                .Where(c => string.Equals(c.CarrierType, carrierType.Trim(), StringComparison.OrdinalIgnoreCase)).Select(c => c.CarrierId);
            activeCarrierIds.IntersectWith(typed);
        }
        var carriers = activeCarrierIds.Count;
        var exceptionFilter = events.Scope(clientId) & events.Filter.Eq(x => x.EventType, ExecutionEventTypes.RoutingException) & events.Filter.Gte(x => x.EventTime, today);
        if (stationCodes is not null) exceptionFilter &= events.Filter.In(x => x.StationId, stationCodes);
        var exceptions = await events.CountAsync(exceptionFilter, ct);

        var overDwell = await DelayedItemIdsAsync(active, stages, clientId, now, ct);
        var openOrders = (await orders.SearchAsync(new JobOrderQuery(clientId, null, null, null, null, null, null, null, null, null), 1, int.MaxValue, ct)).Items;
        var overdueJobs = openOrders.Where(o => JobExecutionService.HealthOf(o, now) == ScheduleHealth.Overdue).Select(o => o.Id).ToHashSet();
        var delayed = active.Count(i => overDwell.Contains(i.Id) || (i.JobOrderId is not null && overdueJobs.Contains(i.JobOrderId)));

        var cycle = completedToday.Where(i => i.CreatedAt is not null && i.CompletedAt > i.CreatedAt).Select(i => (i.CompletedAt!.Value - i.CreatedAt!.Value).TotalMinutes).ToList();

        return Results.Ok(new
        {
            activeWip = active.Count,
            activeWipQuantity = active.Sum(i => i.Quantity),
            activeCarriers = carriers,
            delayedItems = delayed,
            completedToday = completedToday.Count,
            averageCycleTimeMinutes = cycle.Count == 0 ? (double?)null : Math.Round(cycle.Average(), 1),
            routingExceptionsToday = exceptions,
            missingItems = active.Count(i => i.WipStatus == WipItemStatuses.Missing),
            targetCycleTimeMinutes = center?.TargetCycleMinutes,
            workCenterCode = center?.WorkCenterCode,
            stationId = OperationText.Clean(stationId),
            asOf = now
        });
    }

    /// <summary>The station codes of a work center (or one station); null when not scoped.</summary>
    internal static async Task<(WorkCenter? Center, List<string>? Stations)> ScopeStationsAsync(IWipStore<WorkCenter> centers, string? clientId, string? workCenterId,
        string? stationId, CancellationToken ct)
    {
        WorkCenter? center = null;
        if (OperationText.Clean(workCenterId) is { } key)
        {
            var all = await centers.FindAsync(centers.Scope(clientId), cancellationToken: ct);
            center = all.FirstOrDefault(c => c.Id == key || string.Equals(c.WorkCenterCode, key, StringComparison.OrdinalIgnoreCase));
            if (center is null) return (null, []);
        }

        if (OperationText.Clean(stationId) is { } station) return (center, [station]);
        return (center, center?.Stations.Select(s => s.StationCode).ToList());
    }

    /// <summary>Station occupancy vs capacity, carriers present, queue length, average dwell.</summary>
    private static async Task<IResult> OccupancyAsync(
        IWipStore<WorkCenter> centers, IWipStore<WipItem> items, IWipStore<JobStageInstance> stages, WipTrackingService tracking, ICurrentUserAccessor user, CancellationToken ct,
        string? workCenterId = null, string? stationId = null)
    {
        var clientId = user.GetCurrentUser()?.ClientId;
        var now = DateTime.UtcNow;
        var all = (await centers.FindAsync(centers.Scope(clientId), cancellationToken: ct))
            .Where(c => OperationText.Clean(workCenterId) is not { } wc || c.Id == wc || string.Equals(c.WorkCenterCode, wc, StringComparison.OrdinalIgnoreCase))
            .Select(c => OperationText.Clean(stationId) is { } st ? new WorkCenter
            {
                Id = c.Id, WorkCenterCode = c.WorkCenterCode, WorkCenterName = c.WorkCenterName, ProductionLine = c.ProductionLine,
                Stations = c.Stations.Where(s => string.Equals(s.StationCode, st, StringComparison.OrdinalIgnoreCase)).ToList()
            } : c)
            .ToList();
        var active = await items.FindAsync(items.Scope(clientId) & items.Filter.In(x => x.WipStatus, WipItemStatuses.Active), cancellationToken: ct);
        var openStages = await stages.FindAsync(stages.Scope(clientId) & stages.Filter.In(x => x.Status, [StageStatuses.Queued, StageStatuses.InProgress, StageStatuses.Rework]), cancellationToken: ct);
        var carrierStates = await tracking.CarrierStatesAsync(clientId, ct);

        var rows = all.SelectMany(c => c.Stations.Select(s =>
        {
            var here = active.Where(i => string.Equals(i.CurrentStationId, s.StationCode, StringComparison.OrdinalIgnoreCase)).ToList();
            var dwell = here.Where(i => i.StageEntryAt is not null).Select(i => (now - i.StageEntryAt!.Value).TotalMinutes).ToList();
            var limit = s.MaxWip ?? s.Capacity;
            var queued = openStages.Count(st => string.Equals(st.StationId, s.StationCode, StringComparison.OrdinalIgnoreCase) && st.Status == StageStatuses.Queued);
            var running = openStages.Count(st => string.Equals(st.StationId, s.StationCode, StringComparison.OrdinalIgnoreCase) && st.Status != StageStatuses.Queued);

            return new
            {
                c.WorkCenterCode,
                c.ProductionLine,
                s.StationCode,
                s.StationName,
                s.StationType,
                s.ZoneId,
                s.LocationId,
                currentWip = here.Count,
                currentWipQuantity = here.Sum(i => i.Quantity),
                carriers = carrierStates.Where(cs => string.Equals(cs.StationId, s.StationCode, StringComparison.OrdinalIgnoreCase)).Select(cs => cs.CarrierId).ToList(),
                capacity = s.Capacity,
                maxWip = s.MaxWip,
                occupancyPercent = limit is > 0 ? Math.Round(100.0 * here.Count / limit.Value, 1) : (double?)null,
                overCapacity = limit is > 0 && here.Count > limit.Value,
                queueLength = queued,
                runningJobs = running,
                averageDwellMinutes = dwell.Count == 0 ? (double?)null : Math.Round(dwell.Average(), 1),
                maxDwellMinutes = s.MaxDwellMinutes,
                dwellWarning = s.MaxDwellMinutes is > 0 && dwell.Any(d => d > s.MaxDwellMinutes.Value),
                s.IsActive
            };
        })).ToList();

        return Results.Ok(rows);
    }

    private static async Task<IResult> ItemsAsync(IWipStore<WipItem> items, IWipStore<JobStageInstance> stages, IWipStore<WorkCenter> centers, ICurrentUserAccessor user,
        CancellationToken ct, string? stationId = null, int limit = 200)
    {
        var filter = items.Scope(user.GetCurrentUser()?.ClientId) & items.Filter.In(x => x.WipStatus, WipItemStatuses.Active);
        if (!string.IsNullOrWhiteSpace(stationId)) filter &= items.Filter.Eq(x => x.CurrentStationId, stationId.Trim());

        var now = DateTime.UtcNow;
        var list = await items.FindAsync(filter, Builders<WipItem>.Sort.Ascending(x => x.StageEntryAt), limit: Math.Clamp(limit, 1, 2000), cancellationToken: ct);
        var limits = await WipItemEndpoints.DwellLimitsAsync(list, stages, centers, user.GetCurrentUser()?.ClientId, ct);
        return Results.Ok(list.Select(i => WipItemEndpoints.View(i, now, limits)));
    }

    /// <summary>
    /// Find by PCB serial, barcode, EPC, WIP item no., Job Order, carrier / trolley id, tracker id, product code or batch.
    /// Returns each item with carrier, last location, stage, previous / next station and dwell.
    /// </summary>
    private static async Task<IResult> SearchAsync(
        string q, IWipStore<WipItem> items, IWipStore<WipCarrierState> carriers, IWipStore<JobStageInstance> stages, IWipStore<WorkCenter> centers, WipTrackingService tracking,
        ICurrentUserAccessor user, CancellationToken ct, string? mode = null, int limit = 50)
    {
        if (OperationText.Clean(q) is not { } text) return Results.ValidationProblem(new Dictionary<string, string[]> { ["q"] = ["Type something to search."] });

        // mode=contains: type-ahead search (from 2 characters), any part of the identifier; default is an exact match.
        var contains = string.Equals(mode, "contains", StringComparison.OrdinalIgnoreCase);
        if (contains && text.Length < 2) return Results.ValidationProblem(new Dictionary<string, string[]> { ["q"] = ["Type at least 2 characters."] });
        var clientId = user.GetCurrentUser()?.ClientId;
        var rx = new BsonRegularExpression(contains ? Regex.Escape(text) : $"^{Regex.Escape(text)}$", "i");
        var f = items.Filter;

        var carrierIds = (await carriers.FindAsync(carriers.Scope(clientId) & carriers.Filter.Or(carriers.Filter.Regex(x => x.TrackerId, rx), carriers.Filter.Regex(x => x.CarrierId, rx)), cancellationToken: ct))
            .Select(c => c.CarrierId).ToList();

        var filter = items.Scope(clientId) & f.Or(
            f.Regex(x => x.SerialNo, rx), f.Regex(x => x.Barcode, rx), f.Regex(x => x.RfidEpc, rx), f.Regex(x => x.WipItemNo, rx),
            f.Regex(x => x.JobOrderNo, rx), f.Regex(x => x.CarrierId, rx), f.Regex(x => x.ItemCode, rx), f.Regex(x => x.BatchNo, rx),
            f.Regex(x => x.ExternalRef, rx), f.In(x => x.CarrierId, carrierIds));

        var found = await items.FindAsync(filter, Builders<WipItem>.Sort.Descending(x => x.LastSeenAt), limit: contains ? Math.Clamp(limit, 1, 200) : 500, cancellationToken: ct);
        var now = DateTime.UtcNow;
        var limits = await WipItemEndpoints.DwellLimitsAsync(found, stages, centers, clientId, ct);
        var results = new List<object>();

        foreach (var item in found)
        {
            var carrier = item.CarrierId is null ? null : await tracking.CarrierLocationAsync(clientId, item.CarrierId, ct);
            results.Add(new
            {
                item = WipItemEndpoints.View(item, now, limits),
                carrier = item.CarrierId,
                lastKnownLocation = carrier?.LocationName ?? item.LastLocationName ?? item.LastZoneId ?? item.LastLocationId,
                locationSource = item.CarrierId is null ? item.LocationSource : "Carrier",
                lastSeen = carrier?.LastSeen ?? item.LastSeenAt,
                currentStage = item.CurrentStageName,
                currentStation = item.CurrentStationId,
                previousStation = item.PreviousStationId,
                nextExpectedStation = item.NextExpectedStationId,
                dwellMinutes = item.StageEntryAt is { } e ? Math.Round((now - e).TotalMinutes, 1) : (double?)null
            });
        }

        return Results.Ok(new { query = text, count = results.Count, results });
    }

    /// <summary>Per-station queue: arrived-but-not-started stages ordered by priority then arrival, with waiting time vs the stage's queue limit.</summary>
    private static async Task<IResult> QueuesAsync(IWipStore<JobStageInstance> stages, IJobOrderRepository orders, ICurrentUserAccessor user, CancellationToken ct, string? stationId = null)
    {
        var clientId = user.GetCurrentUser()?.ClientId;
        var filter = stages.Scope(clientId) & stages.Filter.Eq(x => x.Status, StageStatuses.Queued);
        if (!string.IsNullOrWhiteSpace(stationId)) filter &= stages.Filter.Eq(x => x.StationId, stationId.Trim());

        var queued = await stages.FindAsync(filter, cancellationToken: ct);
        var now = DateTime.UtcNow;
        var rank = new Dictionary<string, int> { ["Critical"] = 0, ["High"] = 1, ["Medium"] = 2, ["Low"] = 3 };
        var rows = new List<(string Station, int Rank, DateTime Arrived, object Row)>();

        foreach (var stage in queued)
        {
            var order = await orders.GetByIdAsync(stage.JobOrderId, ct);
            if (order is null || order.IsDeleted) continue;

            var arrived = stage.ArrivedAt ?? stage.CreatedAt ?? now;
            var waiting = (now - arrived).TotalMinutes;

            rows.Add((stage.StationId ?? "(unassigned)", rank.GetValueOrDefault(order.Priority, 2), arrived, new
            {
                jobOrderId = order.Id,
                order.JobOrderNo,
                order.Priority,
                stage.StageNo,
                stage.StageName,
                arrivedAt = arrived,
                waitingMinutes = Math.Round(waiting, 1),
                maxQueueMinutes = stage.Definition.MaxQueueMinutes,
                overLimit = stage.Definition.MaxQueueMinutes is { } max && waiting > max
            }));
        }

        return Results.Ok(rows.GroupBy(r => r.Station).Select(g => new
        {
            stationId = g.Key,
            queueLength = g.Count(),
            oldestWaitMinutes = Math.Round(g.Max(r => (now - r.Arrived).TotalMinutes), 1),
            items = g.OrderBy(r => r.Rank).ThenBy(r => r.Arrived).Select((r, i) => new { position = i + 1, r.Row })
        }).OrderByDescending(g => g.queueLength));
    }

    /// <summary>WIP aging: active items bucketed by time since registration and by dwell at the current station.</summary>
    private static async Task<IResult> AgingAsync(IWipStore<WipItem> items, IWipStore<JobStageInstance> stages, IWipStore<WorkCenter> centers, ICurrentUserAccessor user,
        CancellationToken ct, string? scale = null, string? workCenterId = null, string? stationId = null)
    {
        var clientId = user.GetCurrentUser()?.ClientId;
        var now = DateTime.UtcNow;
        var (_, stationCodes) = await ScopeStationsAsync(centers, clientId, workCenterId, stationId, ct);
        var scope = items.Scope(clientId);
        if (stationCodes is not null) scope &= items.Filter.In(x => x.CurrentStationId, stationCodes);

        // scale=queue: the WIP Queue & Aging buckets on waiting time of queued items.
        if (string.Equals(scale, "queue", StringComparison.OrdinalIgnoreCase))
        {
            var queued = await items.FindAsync(scope & items.Filter.In(x => x.WipStatus, QueueBoardEndpoints.QueuedStatuses), cancellationToken: ct);
            return Results.Ok(new { scale = "queue", buckets = QueueBoardEndpoints.Buckets(queued.Select(i => QueueBoardEndpoints.WaitOf(i, now)).ToList()) });
        }

        var active = await items.FindAsync(scope & items.Filter.In(x => x.WipStatus, WipItemStatuses.Active), cancellationToken: ct);
        var over = await DelayedItemIdsAsync(active, stages, clientId, now, ct);

        static string Bucket(double hours) => hours switch { < 1 => "< 1 h", < 4 => "1–4 h", < 8 => "4–8 h", < 24 => "8–24 h", < 72 => "1–3 d", _ => "> 3 d" };
        string[] order = ["< 1 h", "1–4 h", "4–8 h", "8–24 h", "1–3 d", "> 3 d"];

        return Results.Ok(new
        {
            ageSinceRegistration = order.Select(b => new { bucket = b, count = active.Count(i => Bucket((now - (i.CreatedAt ?? now)).TotalHours) == b) }),
            dwellAtCurrentStation = order.Select(b => new { bucket = b, count = active.Count(i => i.StageEntryAt is { } e && Bucket((now - e).TotalHours) == b) }),
            overDwellLimit = active.Where(i => over.Contains(i.Id)).Select(i => WipItemEndpoints.View(i, now))
        });
    }

    private static async Task<IResult> RunMonitorAsync(WipMonitorService monitor, ICurrentUserAccessor user, CancellationToken ct) =>
        Results.Ok(await monitor.RunAsync(user.GetCurrentUser()?.ClientId, ct));

    /// <summary>Find Item: ask IoT &amp; Tracking to blink the carrier's tracker LED (when the device supports it).</summary>
    private static async Task<IResult> BlinkAsync(string carrierId, IDeviceCommandGateway devices, IWipStore<WipCarrierState> carriers, IWipStore<WipDeviceCommand> commands,
        ICurrentUserAccessor user, CancellationToken ct, int seconds = 10)
    {
        var state = await carriers.FirstOrDefaultAsync(carriers.Scope(user.GetCurrentUser()?.ClientId) & carriers.Filter.Eq(x => x.CarrierId, carrierId), cancellationToken: ct);
        var result = await devices.BlinkAsync(state?.TrackerId ?? carrierId, Math.Clamp(seconds, 1, 120), ct);
        var command = await QueueBoardEndpoints.RecordCommandAsync(commands, "Blink", carrierId, state?.TrackerId, result, user, ct);
        var body = new { result.Accepted, result.Status, result.Message, commandId = command.Id, command.CommandNo, command.State };
        return result.Accepted ? Results.Accepted(value: body) : Results.Json(body, statusCode: StatusCodes.Status501NotImplemented);
    }

    private static async Task<HashSet<string>> DelayedItemIdsAsync(List<WipItem> active, IWipStore<JobStageInstance> stages, string? clientId, DateTime now, CancellationToken ct)
    {
        var jobIds = active.Select(i => i.JobOrderId).Where(j => j is not null).Distinct().ToList();
        if (jobIds.Count == 0) return [];

        var limits = (await stages.FindAsync(stages.Scope(clientId) & stages.Filter.In(x => x.JobOrderId, jobIds!), cancellationToken: ct))
            .Where(s => s.Definition.MaxDwellMinutes is > 0)
            .ToDictionary(s => (s.JobOrderId, s.StageNo), s => s.Definition.MaxDwellMinutes!.Value);

        return active
            .Where(i => i.JobOrderId is not null && i.CurrentStageNo is { } no && i.StageEntryAt is { } e
                && limits.TryGetValue((i.JobOrderId, no), out var max) && (now - e).TotalMinutes > max)
            .Select(i => i.Id)
            .ToHashSet();
    }
}
