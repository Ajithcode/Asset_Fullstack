using A360.Wip.Domain.Entities;
using A360.Wip.Repository.Repositories;
using A360.Wip.Repository.Repositories.Operations;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.Wip.Api.Operations;

/// <summary>
/// Turns normalized field-device events (from IoT &amp; Tracking / integrations) into WIP transactions.
/// Rules: idempotent on (source system, source event id); presence (zone enter / RFID read) is arrival, not execution,
/// unless the stage explicitly lists that event in StartOnEvents / CompleteOnEvents; a carrier entering a station that is
/// not on its items' route is a routing exception; faults and threshold breaches raise (de-duplicated) issues.
/// The raw event is kept with the records it produced.
/// </summary>
public sealed class DeviceEventService
{
    private readonly IWipStore<WipDeviceEvent> _events;
    private readonly IWipStore<WorkCenter> _workCenters;
    private readonly IWipStore<JobStageInstance> _stages;
    private readonly IJobOrderRepository _orders;
    private readonly JobExecutionService _engine;
    private readonly WipTrackingService _tracking;
    private readonly IssueService _issues;
    private readonly ProductionService _production;
    private readonly MaterialService _materials;

    public DeviceEventService(
        IWipStore<WipDeviceEvent> events,
        IWipStore<WorkCenter> workCenters,
        IWipStore<JobStageInstance> stages,
        IJobOrderRepository orders,
        JobExecutionService engine,
        WipTrackingService tracking,
        IssueService issues,
        ProductionService production,
        MaterialService materials)
    {
        _events = events;
        _workCenters = workCenters;
        _stages = stages;
        _orders = orders;
        _engine = engine;
        _tracking = tracking;
        _issues = issues;
        _production = production;
        _materials = materials;
    }

    public IWipStore<WipDeviceEvent> Events => _events;

    /// <summary>Stores and processes one event. A repeat of an already received event returns the original, unprocessed again.</summary>
    public async Task<(WipDeviceEvent Event, bool Duplicate)> IngestAsync(WipDeviceEvent ev, CancellationToken ct)
    {
        ev.EventType = DeviceEventTypes.Normalize(ev.EventType) ?? ev.EventType;
        ev.ReceivedTime = DateTime.UtcNow;
        ev.CreatedAt = ev.ReceivedTime;
        ev.ProcessingStatus = "Received";

        try
        {
            ev = await _events.CreateAsync(ev, ct);
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            var original = await _events.FirstOrDefaultAsync(_events.Scope(ev.ClientId)
                & _events.Filter.Eq(x => x.SourceSystem, ev.SourceSystem) & _events.Filter.Eq(x => x.SourceEventId, ev.SourceEventId), cancellationToken: ct);
            return (original ?? ev, true);
        }

        try
        {
            await ProcessAsync(ev, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            ev.ProcessingStatus = "Failed";
            ev.ProcessingNotes.Add($"Processing failed: {ex.Message}");
        }

        ev.UpdatedAt = DateTime.UtcNow;
        await _events.UpdateAsync(ev.Id, ev, ct);
        return (ev, false);
    }

    private async Task ProcessAsync(WipDeviceEvent ev, CancellationToken ct)
    {
        if (DeviceEventTypes.Normalize(ev.EventType) is null)
        {
            Ignore(ev, $"Unknown event type '{ev.EventType}'.");
            return;
        }

        // Resolve the station from the zone (floor-plan geofence) when the device only knows the zone.
        if (ev.StationId is null && ev.ZoneId is not null)
        {
            ev.StationId = (await StationByZoneAsync(ev.ClientId, ev.ZoneId, ct))?.StationCode;
        }

        var ctx = new OpContext($"device:{ev.DeviceId ?? ev.SourceSystem}", EventSources.FieldDevice, ev.DeviceId, ev.Id, ev.EventTime, ev.StationId);

        switch (ev.EventType)
        {
            case DeviceEventTypes.ZoneEnter:
                await CarrierEnteredAsync(ev, ctx, ct);
                break;

            case DeviceEventTypes.ZoneExit:
                await CarrierExitedAsync(ev, ctx, ct);
                break;

            case DeviceEventTypes.BarcodeScan or DeviceEventTypes.RfidRead:
                await ItemReadAsync(ev, ctx, ct);
                break;

            case DeviceEventTypes.MachineCycleComplete or DeviceEventTypes.TestPass or DeviceEventTypes.TestFail or DeviceEventTypes.OperatorConfirm:
                await StageSignalAsync(ev, ctx, ct);
                break;

            case DeviceEventTypes.MachineCount:
                await MachineCountAsync(ev, ctx, ct);
                break;

            case DeviceEventTypes.WeightReading:
                await WeightAsync(ev, ctx, ct);
                break;

            case DeviceEventTypes.MachineFault or DeviceEventTypes.SensorThreshold:
                await FaultAsync(ev, ctx, ct);
                break;

            case DeviceEventTypes.ItemMissing:
                await MissingAsync(ev, ctx, ct);
                break;
        }

        if (ev.ProcessingStatus == "Received") ev.ProcessingStatus = "Processed";
    }

    // ------------------------------------------------------------------ handlers

    /// <summary>Carrier (trolley) entered a zone: move it and its items; register arrival at the matching stage; detect wrong-station moves.</summary>
    private async Task CarrierEnteredAsync(WipDeviceEvent ev, OpContext ctx, CancellationToken ct)
    {
        if (ev.AssetId is null)
        {
            Ignore(ev, "Zone event without a carrier asset id (the tracker is not mapped to an asset in IoT & Tracking).");
            return;
        }

        await _tracking.UpdateCarrierPositionAsync(ev.ClientId, ev.TenantId, ev.AssetId, ev.DeviceId, ev.StationId, ev.ZoneId, ev.LocationId, null, ctx, ct);
        ev.ProducedRefs.Add($"carrier:{ev.AssetId}");

        if (ev.StationId is null)
        {
            ev.ProcessingNotes.Add("Zone is not mapped to a work station; position updated only.");
            return;
        }

        var contents = await _tracking.CarrierContentsAsync(ev.ClientId, ev.AssetId, ct);
        var jobIds = contents.Select(l => l.JobOrderId).Where(j => j is not null).Distinct().ToList();

        foreach (var jobId in jobIds)
        {
            var order = await _orders.GetByIdAsync(jobId!, ct);
            if (order is null || order.IsDeleted) continue;

            await ArriveOrFlagAsync(order, ev, ctx, contents.Where(l => l.JobOrderId == jobId).ToList(), ct);
        }

        if (jobIds.Count == 0) ev.ProcessingNotes.Add($"Carrier {ev.AssetId} carries no linked job items.");
    }

    private async Task ArriveOrFlagAsync(JobOrder order, WipDeviceEvent ev, OpContext ctx, List<WipCarrierLink> links, CancellationToken ct)
    {
        var stages = await _engine.StagesOfAsync(order.Id, ct);
        var target = stages
            .Where(s => !StageStatuses.Done.Contains(s.Status))
            .Where(s => Same(s.StationId, ev.StationId) || Same(s.Definition.ExpectedEntryZoneId, ev.ZoneId))
            .OrderBy(s => s.Sequence)
            .FirstOrDefault();

        if (target is null)
        {
            var expected = stages.FirstOrDefault(s => s.StageNo == order.CurrentStageNo);
            var message = $"Carrier {ev.AssetId} with {order.JobOrderNo} entered {ev.StationId}; route expects {expected?.StationId ?? "no further station"} ({expected?.StageName}).";
            ev.ProcessingNotes.Add(message);
            await _engine.RecordAsync(order, ExecutionEventTypes.RoutingException, ctx, ct, stage: expected, remarks: message);

            var (issue, created) = await _issues.RaiseAsync(order, order.ClientId, order.TenantId, new RaiseIssueCommand(
                "Incorrect station movement", "Routing", message, "High", "High", "IoT", ev.Id, expected?.StageNo, ev.StationId, ev.LocationId, ev.AssetId,
                null, false, null, null, links.Count, null, $"routing:{order.Id}:{ev.AssetId}:{ev.StationId}", 60), ctx, ct);

            ev.ProducedRefs.Add($"issue:{issue.IssueId}{(created ? "" : " (existing)")}");
            return;
        }

        var arrived = await _engine.ArriveAtStageAsync(order, target.StageNo, ctx, ct);
        ev.ProducedRefs.Add($"stage:{order.JobOrderNo}/{target.StageNo}");

        var next = stages.Where(s => s.Sequence > target.Sequence).OrderBy(s => s.Sequence).FirstOrDefault();

        foreach (var link in links.Where(l => l.WipItemId is not null))
        {
            if (await _tracking.Items.GetByIdAsync(link.WipItemId!, ct) is { } item)
            {
                await _tracking.MoveItemToStageAsync(item, order, arrived.Value ?? target, next?.StationId, ctx, ct);
            }
        }

        if (target.Definition.StartOnEvents.Contains(DeviceEventTypes.ZoneEnter, StringComparer.OrdinalIgnoreCase))
        {
            var started = await _engine.StartStageAsync(order, target.StageNo, ctx, ct);
            ev.ProcessingNotes.Add(started.Ok ? $"Stage {target.StageName} started by zone entry." : $"Stage not started: {started.Message}");
        }
        else
        {
            ev.ProcessingNotes.Add($"Arrival registered at {target.StageName}; presence does not start the operation.");
        }
    }

    private async Task CarrierExitedAsync(WipDeviceEvent ev, OpContext ctx, CancellationToken ct)
    {
        if (ev.AssetId is null) { Ignore(ev, "Zone exit without a carrier asset id."); return; }

        var contents = await _tracking.CarrierContentsAsync(ev.ClientId, ev.AssetId, ct);

        foreach (var jobId in contents.Select(l => l.JobOrderId).Where(j => j is not null).Distinct())
        {
            var order = await _orders.GetByIdAsync(jobId!, ct);
            if (order is null) continue;

            var stage = (await _engine.StagesOfAsync(order.Id, ct)).FirstOrDefault(s =>
                s.Status == StageStatuses.InProgress && (Same(s.StationId, ev.StationId) || Same(s.Definition.ExpectedExitZoneId, ev.ZoneId)));

            if (stage is not null && stage.Definition.CompleteOnEvents.Contains(DeviceEventTypes.ZoneExit, StringComparer.OrdinalIgnoreCase))
            {
                var done = await _engine.CompleteStageAsync(order, stage.StageNo, true, ctx, ct);
                ev.ProcessingNotes.Add(done.Ok ? $"{order.JobOrderNo} stage {stage.StageName} completed by zone exit." : $"Not completed: {done.Message}");
            }
        }

        await _tracking.UpdateCarrierPositionAsync(ev.ClientId, ev.TenantId, ev.AssetId, ev.DeviceId, null, null, ev.LocationId, "In transit", ctx, ct);
    }

    /// <summary>Barcode / RFID read of a WIP item: optional carrier link (when a carrier is in the payload) and arrival at the station's stage.</summary>
    private async Task ItemReadAsync(WipDeviceEvent ev, OpContext ctx, CancellationToken ct)
    {
        var item = await _tracking.ResolveAsync(ev.ClientId, ev.Identifier, ct);

        if (item is null)
        {
            Ignore(ev, $"'{ev.Identifier}' is not a registered WIP item.");
            return;
        }

        ev.ProducedRefs.Add($"item:{item.WipItemNo}");
        item.LastSeenAt = ev.EventTime;
        item.LocationSource = ev.Technology ?? ev.EventType;
        if (ev.LocationId is not null) item.LastLocationId = ev.LocationId;
        if (ev.ZoneId is not null) item.LastZoneId = ev.ZoneId;

        if (ev.AssetId is not null && !Same(ev.AssetId, item.CarrierId))
        {
            var linked = item.CarrierId is null
                ? await _tracking.LinkAsync(item, ev.AssetId, item.JobOrderId, item.JobOrderNo, ev.Technology ?? "Barcode", ev.LocationId, ctx, ct)
                : await _tracking.TransferAsync(item, ev.AssetId, ev.Technology ?? "Barcode", ctx, ct);
            ev.ProcessingNotes.Add(linked.Ok ? $"Linked to carrier {ev.AssetId}." : $"Not linked: {linked.Message}");
        }

        if (item.JobOrderId is null || ev.StationId is null)
        {
            await _tracking.SaveItemAsync(item, ctx, ct);
            await _tracking.TraceAsync(item, TraceDimensions.Location, $"Read by {ev.Technology ?? ev.EventType}", ctx, ct, zoneId: ev.ZoneId, locationId: ev.LocationId);
            return;
        }

        var order = await _orders.GetByIdAsync(item.JobOrderId, ct);
        if (order is null) return;

        var stages = await _engine.StagesOfAsync(order.Id, ct);
        var stage = stages.Where(s => !StageStatuses.Done.Contains(s.Status) && Same(s.StationId, ev.StationId)).OrderBy(s => s.Sequence).FirstOrDefault();

        if (stage is null)
        {
            await _engine.RecordAsync(order, ExecutionEventTypes.RoutingException, ctx, ct, wipItemId: item.Id,
                remarks: $"{WipTrackingService.Label(item)} read at {ev.StationId}, which is not on its remaining route.");
            ev.ProcessingNotes.Add("Routing exception recorded.");
            await _tracking.SaveItemAsync(item, ctx, ct);
            return;
        }

        var arrived = await _engine.ArriveAtStageAsync(order, stage.StageNo, ctx, ct);
        var next = stages.Where(s => s.Sequence > stage.Sequence).OrderBy(s => s.Sequence).FirstOrDefault();
        await _tracking.MoveItemToStageAsync(item, order, arrived.Value ?? stage, next?.StationId, ctx, ct);

        if (stage.Definition.StartOnEvents.Contains(ev.EventType, StringComparer.OrdinalIgnoreCase))
        {
            var started = await _engine.StartStageAsync(order, stage.StageNo, ctx, ct);
            ev.ProcessingNotes.Add(started.Ok ? $"Stage {stage.StageName} started by {ev.EventType}." : $"Stage not started: {started.Message}");
        }
    }

    /// <summary>Machine cycle complete / test pass / test fail / operator confirmation: completes the running stage only when the stage allows that event.</summary>
    private async Task StageSignalAsync(WipDeviceEvent ev, OpContext ctx, CancellationToken ct)
    {
        var (order, stage) = await RunningStageAsync(ev, ct);

        if (order is null || stage is null)
        {
            Ignore(ev, "No running stage found for this signal (give job_order_no, an item identifier or a station with one running stage).");
            return;
        }

        if (!stage.Definition.CompleteOnEvents.Contains(ev.EventType, StringComparer.OrdinalIgnoreCase))
        {
            await _engine.RecordAsync(order, ev.EventType, ctx, ct, stage: stage, remarks: $"{ev.EventType} received; stage {stage.StageName} is not configured to complete on it.");
            ev.ProcessingNotes.Add("Recorded only: the stage does not complete on this event.");
            return;
        }

        var passed = ev.EventType != DeviceEventTypes.TestFail && !string.Equals(ev.Result, "Fail", StringComparison.OrdinalIgnoreCase);
        var result = await _engine.CompleteStageAsync(order, stage.StageNo, passed, ctx, ct, result: ev.Result ?? (passed ? "Pass" : "Fail"),
            remarks: $"{ev.EventType} from {ev.DeviceId}", rejectQuantity: passed ? null : 1);

        ev.ProcessingNotes.Add(result.Ok ? $"{order.JobOrderNo} stage {stage.StageName} {(passed ? "passed" : "failed")}." : $"Not completed: {result.Message}");
        ev.ProducedRefs.Add($"stage:{order.JobOrderNo}/{stage.StageNo}");

        if (ev.Identifier is not null && await _tracking.ResolveAsync(ev.ClientId, ev.Identifier, ct) is { } item)
        {
            item.QualityStatus = passed ? WipQualityStatuses.Passed : WipQualityStatuses.Failed;
            if (!passed) item.ReworkCount++;
            await _tracking.SaveItemAsync(item, ctx, ct);
            await _tracking.TraceAsync(item, TraceDimensions.Quality, $"{ev.EventType} at {stage.StageName}", ctx, ct, order: order, stageNo: stage.StageNo,
                machineId: ev.AssetId, result: passed ? "Pass" : "Fail");
        }
    }

    private async Task MachineCountAsync(WipDeviceEvent ev, OpContext ctx, CancellationToken ct)
    {
        var (order, stage) = await RunningStageAsync(ev, ct);

        if (order is null || ev.Value is not > 0)
        {
            Ignore(ev, "Machine count needs a running job and a positive value.");
            return;
        }

        var good = ev.Value.Value;
        var result = await _production.RecordAsync(order, new RecordOutputCommand(stage?.StageNo, good, good, 0, 0, 0, null, null, ev.AssetId, null,
            null, null, null, null, null, ev.EventTime, null, null, $"PLC count from {ev.DeviceId}"), ctx, ct);

        ev.ProcessingNotes.Add(result.Ok ? $"Output {good} posted to {order.JobOrderNo}." : $"Output not posted: {result.Message}");
        if (result.Ok) ev.ProducedRefs.Add($"output:{result.Value!.ProductionNo}");
    }

    private async Task WeightAsync(WipDeviceEvent ev, OpContext ctx, CancellationToken ct)
    {
        var (order, stage) = await RunningStageAsync(ev, ct);

        if (order is null || ev.Value is not > 0 || ev.Identifier is null)
        {
            Ignore(ev, "Weight reading needs a running job, a material code (identifier) and a positive value.");
            return;
        }

        var result = await _materials.ConsumeAsync(order, new ConsumeMaterialCommand(ev.Identifier, null, null, ev.Value.Value, ev.Unit, stage?.StageNo,
            null, null, ev.Result, null, null, null, null, false, null, null, null, $"Scale {ev.DeviceId}"), ctx, ct);

        ev.ProcessingNotes.Add(result.Ok ? $"Consumed {ev.Value} {ev.Unit} of {ev.Identifier}." : $"Not consumed: {result.Message}");
        if (result.Ok) ev.ProducedRefs.Add($"consumption:{result.Value!.ConsumptionRef}");
    }

    /// <summary>Machine fault / sensor threshold: one open issue per device + type, linked to the jobs running at the station.</summary>
    private async Task FaultAsync(WipDeviceEvent ev, OpContext ctx, CancellationToken ct)
    {
        var affected = ev.StationId is null
            ? []
            : await _stages.FindAsync(_stages.Scope(ev.ClientId) & _stages.Filter.Eq(x => x.StationId, ev.StationId) & _stages.Filter.Eq(x => x.Status, StageStatuses.InProgress), cancellationToken: ct);

        var critical = string.Equals(ev.Result, "Critical", StringComparison.OrdinalIgnoreCase);
        var title = ev.EventType == DeviceEventTypes.MachineFault ? $"Machine fault on {ev.AssetId ?? ev.DeviceId}" : $"Threshold violation on {ev.DeviceId}";
        var details = $"{title}{(ev.Value is null ? "" : $": {ev.Value} {ev.Unit}")}{(ev.Result is null ? "" : $" ({ev.Result})")}";

        if (affected.Count == 0)
        {
            var (issue, created) = await _issues.RaiseAsync(null, ev.ClientId, ev.TenantId, new RaiseIssueCommand(title, ev.EventType == DeviceEventTypes.MachineFault ? "Equipment" : "Condition",
                details, critical ? "Critical" : "High", null, ev.EventType == DeviceEventTypes.MachineFault ? "Plc" : "IoT", ev.Id, null, ev.StationId, ev.LocationId, ev.AssetId,
                null, true, null, null, null, null, $"fault:{ev.DeviceId}:{ev.EventType}", 60), ctx, ct);
            ev.ProducedRefs.Add($"issue:{issue.IssueId}{(created ? "" : " (existing)")}");
            return;
        }

        foreach (var stage in affected)
        {
            var order = await _orders.GetByIdAsync(stage.JobOrderId, ct);
            if (order is null) continue;

            var (issue, created) = await _issues.RaiseAsync(order, order.ClientId, order.TenantId, new RaiseIssueCommand(title,
                ev.EventType == DeviceEventTypes.MachineFault ? "Equipment" : "Condition", details, critical ? "Critical" : "High", null,
                ev.EventType == DeviceEventTypes.MachineFault ? "Plc" : "IoT", ev.Id, stage.StageNo, ev.StationId, ev.LocationId, ev.AssetId,
                null, true, null, null, null, null, $"fault:{ev.DeviceId}:{ev.EventType}:{order.Id}", 60), ctx, ct);

            ev.ProducedRefs.Add($"issue:{issue.IssueId}{(created ? "" : " (existing)")}");

            if (critical && created && JobLifecycle.CanMove(JobExecutionService.LifecycleOf(order), JobLifecycle.OnHold))
            {
                await _engine.TransitionAsync(order, JobLifecycle.OnHold, $"{issue.IssueId}: {details}", ctx with { Source = EventSources.Backend }, ct);
                ev.ProcessingNotes.Add($"{order.JobOrderNo} put On Hold (critical).");
            }
        }
    }

    private async Task MissingAsync(WipDeviceEvent ev, OpContext ctx, CancellationToken ct)
    {
        var item = await _tracking.ResolveAsync(ev.ClientId, ev.Identifier, ct);
        if (item is null) { Ignore(ev, $"'{ev.Identifier}' is not a registered WIP item."); return; }

        item.WipStatus = WipItemStatuses.Missing;
        await _tracking.SaveItemAsync(item, ctx, ct);

        var order = item.JobOrderId is null ? null : await _orders.GetByIdAsync(item.JobOrderId, ct);
        var (issue, _) = await _issues.RaiseAsync(order, ev.ClientId, ev.TenantId, new RaiseIssueCommand($"Missing WIP item {WipTrackingService.Label(item)}", "Tracking",
            $"Last seen {item.LastSeenAt:dd-MMM HH:mm} at {item.LastLocationName ?? item.LastZoneId ?? item.CurrentStationId}.", "High", null, "IoT", ev.Id, item.CurrentStageNo,
            item.CurrentStationId, item.LastLocationId, item.CarrierId, null, false, null, null, item.Quantity, null, $"missing:{item.Id}", 120), ctx, ct);
        ev.ProducedRefs.Add($"issue:{issue.IssueId}");
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>The job and running stage an event refers to: by job no., else by item identifier, else the single running stage at the station.</summary>
    private async Task<(JobOrder? Order, JobStageInstance? Stage)> RunningStageAsync(WipDeviceEvent ev, CancellationToken ct)
    {
        JobOrder? order = null;

        if (ev.JobOrderNo is not null)
        {
            order = (await _orders.SearchAsync(new JobOrderQuery(ev.ClientId, ev.JobOrderNo, null, null, null, null, null, null, null, null), 1, 20, ct))
                .Items.FirstOrDefault(o => Same(o.JobOrderNo, ev.JobOrderNo) || Same(o.ExternalOrderNo, ev.JobOrderNo));
        }

        if (order is null && ev.Identifier is not null && await _tracking.ResolveAsync(ev.ClientId, ev.Identifier, ct) is { JobOrderId: { } jobId })
        {
            order = await _orders.GetByIdAsync(jobId, ct);
        }

        if (order is not null)
        {
            var stages = await _engine.StagesOfAsync(order.Id, ct);
            var stage = stages.FirstOrDefault(s => s.Status == StageStatuses.InProgress && (ev.StationId is null || Same(s.StationId, ev.StationId)))
                ?? stages.FirstOrDefault(s => s.Status == StageStatuses.InProgress);
            return (order, stage);
        }

        if (ev.StationId is null) return (null, null);

        var running = await _stages.FindAsync(_stages.Scope(ev.ClientId) & _stages.Filter.Eq(x => x.StationId, ev.StationId)
            & _stages.Filter.Eq(x => x.Status, StageStatuses.InProgress), limit: 2, cancellationToken: ct);

        if (running.Count != 1)
        {
            return (null, null);
        }

        return (await _orders.GetByIdAsync(running[0].JobOrderId, ct), running[0]);
    }

    public async Task<WorkStation?> StationByZoneAsync(string? clientId, string zoneId, CancellationToken ct)
    {
        var center = await _workCenters.FirstOrDefaultAsync(_workCenters.Scope(clientId) & _workCenters.Filter.Eq("stations.zone_id", zoneId), cancellationToken: ct);
        return center?.Stations.FirstOrDefault(s => Same(s.ZoneId, zoneId));
    }

    private static void Ignore(WipDeviceEvent ev, string reason)
    {
        ev.ProcessingStatus = "Ignored";
        ev.ProcessingNotes.Add(reason);
    }

    private static bool Same(string? a, string? b) =>
        !string.IsNullOrWhiteSpace(a) && !string.IsNullOrWhiteSpace(b) && string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
}
