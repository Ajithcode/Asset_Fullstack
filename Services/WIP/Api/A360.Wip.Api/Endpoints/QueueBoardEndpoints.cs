using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Security;
using A360.Wip.Api.Operations;
using A360.Wip.Domain.Entities;
using A360.Wip.Repository.Repositories.Operations;
using MongoDB.Driver;
using static A360.Wip.Api.Endpoints.WipScreenSupport;

namespace A360.Wip.Api.Endpoints;

public sealed record QueueMoveRequest(string? WipItemId, string? Direction);

public sealed record QueueExpediteRequest(string? WipItemId, string? Reason);

public sealed record SaveCarrierRequest(string? CarrierType, string? TrackerId, string? TrackerTech, double? BatteryPercent, string? StationId, string? LocationName);

public sealed record CommandAckRequest(string? State, string? Note, string? Location, string? StationId);

/// <summary>
/// WIP Queue &amp; Aging and Live WIP (carriers, Find) additions on /api/live-wip.
/// The queue board lists queued WIP items (In Queue / Waiting) per station of a work center, in queue order
/// (expedited first, then the manual position, then priority, then arrival), with waiting time against the queue SLAs
/// (start within N min, buffer max N min) and the station's dwell limit; station stats with the bottleneck and the
/// oldest queue; KPIs; aging buckets. Move up / down and Expedite reorder a station's queue.
/// </summary>
public static class QueueBoardEndpoints
{
    public static readonly string[] QueuedStatuses = [WipItemStatuses.InQueue, WipItemStatuses.Waiting];
    public const double DefaultStartSlaMinutes = 15;
    public const double DefaultBufferSlaMinutes = 120;
    public const double DefaultMaxDwellMinutes = 30;
    public static readonly string[] SlaStates = ["Within SLA", "Start SLA breached", "Dwell exceeded", "Buffer breached"];
    public static readonly string[] CarrierTypes = ["Trolley", "Tray", "Pallet", "Bin", "Tote"];
    public static readonly string[] TrackerTechs = ["BLE", "RFID", "UWB", "QR"];
    private static readonly Dictionary<string, int> PriorityRank = new(StringComparer.OrdinalIgnoreCase) { ["Critical"] = 0, ["High"] = 1, ["Medium"] = 2, ["Normal"] = 2, ["Low"] = 3 };
    private const double NoResponseSeconds = 30;

    public static IEndpointRouteBuilder MapQueueBoardEndpoints(this IEndpointRouteBuilder routes)
    {
        var g = routes.MapGroup("/api/live-wip").WithTags("LiveWip");
        g.MapGet("/queue-board", BoardAsync).WithName("GetWipQueueBoard");
        g.MapGet("/queue-slas", (double? startSlaMinutes, double? bufferSlaMinutes) => Results.Ok(Slas(startSlaMinutes, bufferSlaMinutes))).WithName("GetWipQueueSlas");
        g.MapPost("/queues/{stationId}/move", MoveAsync).WithName("MoveWipQueueItem");
        g.MapPost("/queues/{stationId}/expedite", ExpediteAsync).WithName("ExpediteWipQueueItem");

        g.MapGet("/carriers", CarriersAsync).WithName("GetLiveWipCarriers");
        g.MapPut("/carriers/{carrierId}", SaveCarrierAsync).WithName("SaveLiveWipCarrier");
        g.MapPost("/carriers/{carrierId}/read", ReadAsync).WithName("RequestCarrierRfidRead");
        g.MapGet("/commands/{id}", CommandAsync).WithName("GetDeviceCommand");
        g.MapPost("/commands/{id}/ack", AckAsync).WithName("AcknowledgeDeviceCommand");
        return routes;
    }

    // ------------------------------------------------------------------ queue

    internal static double WaitOf(WipItem i, DateTime now) => Math.Max(0, Math.Round((now - (i.StageEntryAt ?? i.LastSeenAt ?? i.CreatedAt ?? now)).TotalMinutes, 1));

    internal static List<object> Buckets(IReadOnlyCollection<double> waits)
    {
        (string Label, double Min, double Max)[] defs = [("< 15 min", 0, 15), ("15–30 min", 15, 30), ("30–60 min", 30, 60), ("1–2 h", 60, 120), ("> 2 h", 120, double.MaxValue)];
        return defs.Select(d => (object)new { bucket = d.Label, minMinutes = d.Min, maxMinutes = d.Max == double.MaxValue ? (double?)null : d.Max, count = waits.Count(w => w >= d.Min && w < d.Max) }).ToList();
    }

    private static object[] Slas(double? start, double? buffer)
    {
        var s = start is > 0 ? start.Value : DefaultStartSlaMinutes;
        var b = buffer is > 0 ? buffer.Value : DefaultBufferSlaMinutes;
        return
        [
            new { code = "SLA-Q-START", name = $"Start within {s:0} min", rule = "Queued item must start processing within the limit", limitMinutes = s },
            new { code = "SLA-Q-BUFFER", name = $"Buffer max {(b >= 60 && b % 60 == 0 ? $"{b / 60:0} h" : $"{b:0} min")}", rule = "Item may wait in the buffer at most the limit", limitMinutes = b }
        ];
    }

    /// <summary>Queued items of one station in queue order.</summary>
    private static List<WipItem> Ordered(IEnumerable<WipItem> items) =>
        items.OrderByDescending(i => i.Expedited).ThenBy(i => i.QueuePosition ?? int.MaxValue).ThenBy(i => PriorityRank.GetValueOrDefault(i.Priority ?? "Medium", 2))
            .ThenBy(i => i.StageEntryAt ?? i.LastSeenAt ?? i.CreatedAt).ToList();

    private static async Task<IResult> BoardAsync(IWipStore<WipItem> items, IWipStore<WorkCenter> centers, IWipStore<JobStageInstance> stages, IWipStore<WipCarrierState> carrierStates,
        ICurrentUserAccessor user, CancellationToken ct, string? workCenterId = null, string? stationId = null, string? priority = null, string? search = null,
        bool overSlaOnly = false, double? startSlaMinutes = null, double? bufferSlaMinutes = null)
    {
        var clientId = Client(user);
        var now = DateTime.UtcNow;
        var startSla = startSlaMinutes is > 0 ? startSlaMinutes.Value : DefaultStartSlaMinutes;
        var bufferSla = bufferSlaMinutes is > 0 ? bufferSlaMinutes.Value : DefaultBufferSlaMinutes;
        var (center, stationCodes) = await LiveWipEndpoints.ScopeStationsAsync(centers, clientId, workCenterId, null, ct);
        if (Clean(workCenterId) is not null && center is null) return NotFound("Work center");

        var filter = items.Scope(clientId) & items.Filter.In(x => x.WipStatus, QueuedStatuses);
        if (stationCodes is not null) filter &= items.Filter.In(x => x.CurrentStationId, stationCodes);
        var queued = await items.FindAsync(filter, cancellationToken: ct);
        var limits = await WipItemEndpoints.DwellLimitsAsync(queued, stages, centers, clientId, ct);
        var types = (await carrierStates.FindAsync(carrierStates.Scope(clientId), cancellationToken: ct))
            .GroupBy(c => c.CarrierId, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().CarrierType, StringComparer.OrdinalIgnoreCase);
        var centerOf = (await centers.FindAsync(centers.Scope(clientId), cancellationToken: ct))
            .SelectMany(c => c.Stations.Select(s => (s.StationCode, c.WorkCenterCode, s.MaxDwellMinutes)))
            .GroupBy(x => x.StationCode, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var rows = queued.GroupBy(i => i.CurrentStationId ?? "(unassigned)", StringComparer.OrdinalIgnoreCase).SelectMany(g =>
        {
            var ordered = Ordered(g);
            return ordered.Select((i, n) =>
            {
                var wait = WaitOf(i, now);
                var maxDwell = limits.TryGetValue(i.Id, out var l) ? l : DefaultMaxDwellMinutes;
                var sla = wait > bufferSla ? "Buffer breached" : wait > maxDwell ? "Dwell exceeded" : wait > startSla ? "Start SLA breached" : "Within SLA";
                return new QueueRow(i, g.Key, n + 1, ordered.Count, wait, maxDwell, sla,
                    i.CarrierId is not null ? types.GetValueOrDefault(i.CarrierId) : null, centerOf.GetValueOrDefault(g.Key).WorkCenterCode);
            });
        }).ToList();

        var stationList = center?.Stations.Select(s => s.StationCode).ToList() ?? rows.Select(r => r.Station).Distinct().OrderBy(s => s).ToList();
        var stats = stationList.Select(s =>
        {
            var at = rows.Where(r => Same(r.Station, s)).ToList();
            var stationLimit = centerOf.TryGetValue(s, out var c) && c.MaxDwellMinutes is > 0 ? c.MaxDwellMinutes.Value : DefaultMaxDwellMinutes;
            return new StationStat(s, at.Count, at.Count > 0 ? Math.Round(at.Average(r => r.Wait)) : 0, at.Count > 0 ? at.Max(r => r.Wait) : 0, at.Count(r => r.Wait > startSla), stationLimit);
        }).ToList();
        var busy = stats.Where(s => s.Count > 0).ToList();
        var bottleneck = busy.OrderByDescending(s => s.Count).ThenByDescending(s => s.Oldest).FirstOrDefault()?.Station;
        var oldestStation = busy.OrderByDescending(s => s.Oldest).FirstOrDefault()?.Station;
        var oldest = rows.OrderByDescending(r => r.Wait).FirstOrDefault();

        var visible = rows
            .Where(r => Clean(stationId) is null || Same(r.Station, stationId))
            .Where(r => Clean(priority) is null || Same(priority, "All") || Same(r.Item.Priority, priority))
            .Where(r => !overSlaOnly || r.Wait > startSla)
            .Where(r => Matches(search, r.Item.WipItemNo, r.Item.JobOrderNo, r.Item.CarrierId, r.Item.ItemCode))
            .OrderBy(r => stationList.FindIndex(s => Same(s, r.Station)) is var ix && ix < 0 ? int.MaxValue : ix).ThenBy(r => r.Position)
            .Select(r => new
            {
                wipItemId = r.Item.Id, wipItemNo = r.Item.WipItemNo, productCode = r.Item.ItemCode, r.Item.ItemDescription, jobOrderId = r.Item.JobOrderId,
                jobOrderNo = r.Item.JobOrderNo, carrierId = r.Item.CarrierId, carrierType = r.CarrierType, workCenterCode = r.WorkCenter, stationId = r.Station,
                arrivedAt = r.Item.StageEntryAt ?? r.Item.LastSeenAt ?? r.Item.CreatedAt, locationSource = r.Item.CarrierId is null ? r.Item.LocationSource : "Carrier",
                priority = r.Item.Priority ?? "Medium", position = r.Position, queueLength = r.Of, expedited = r.Item.Expedited, waitMinutes = r.Wait,
                maxDwellMinutes = r.MaxDwell, slaState = r.Sla, bufferPercent = Math.Min(100, Math.Round(r.Wait / bufferSla * 100)), status = r.Item.WipStatus,
                issueId = r.Item.IssueId
            }).ToList();

        return Results.Ok(new
        {
            workCenter = center is null ? null : new { center.Id, center.WorkCenterCode, center.WorkCenterName },
            asOf = now,
            slas = Slas(startSla, bufferSla),
            kpis = new
            {
                inQueue = rows.Count,
                averageWaitMinutes = rows.Count > 0 ? Math.Round(rows.Average(r => r.Wait)) : 0,
                oldestWaitMinutes = oldest?.Wait ?? 0,
                oldestItemNo = oldest?.Item.WipItemNo,
                overSla = rows.Count(r => r.Wait > startSla),
                bufferBreached = rows.Count(r => r.Wait > bufferSla),
                dwellExceeded = rows.Count(r => r.Wait > r.MaxDwell)
            },
            stations = stats.Select(s => new
            {
                stationId = s.Station, count = s.Count, averageWaitMinutes = s.Avg, oldestWaitMinutes = s.Oldest, overSla = s.OverSla, maxDwellMinutes = s.MaxDwell,
                bottleneck = s.Station == bottleneck, oldestFlag = s.Station == oldestStation
            }),
            bottleneck,
            buckets = Buckets((Clean(stationId) is null ? rows : rows.Where(r => Same(r.Station, stationId))).Select(r => r.Wait).ToList()),
            slaStates = SlaStates,
            items = visible,
            total = visible.Count
        });
    }

    private sealed record QueueRow(WipItem Item, string Station, int Position, int Of, double Wait, double MaxDwell, string Sla, string? CarrierType, string? WorkCenter);

    private sealed record StationStat(string Station, int Count, double Avg, double Oldest, int OverSla, double MaxDwell);

    private static async Task<(WipItem? Item, List<WipItem> Queue, IResult? Error)> QueueOfAsync(IWipStore<WipItem> items, string stationId, string? wipItemId,
        ICurrentUserAccessor user, CancellationToken ct)
    {
        if (Clean(wipItemId) is not { } key) return (null, [], Invalid("WipItemId", "WIP item is required."));
        var queue = Ordered(await items.FindAsync(items.Scope(Client(user)) & items.Filter.In(x => x.WipStatus, QueuedStatuses)
            & items.Filter.Eq(x => x.CurrentStationId, stationId), cancellationToken: ct));
        var item = queue.FirstOrDefault(i => i.Id == key || Same(i.WipItemNo, key));
        return item is null ? (null, queue, Conflict($"{key} is not in the {stationId} queue.")) : (item, queue, null);
    }

    /// <summary>Saves the queue order as positions 1..n.</summary>
    private static async Task RenumberAsync(IWipStore<WipItem> items, List<WipItem> queue, CancellationToken ct)
    {
        for (var n = 0; n < queue.Count; n++)
        {
            if (queue[n].QueuePosition == n + 1) continue;
            queue[n].QueuePosition = n + 1;
            await items.UpdateManyAsync(items.Filter.Eq(x => x.Id, queue[n].Id), Builders<WipItem>.Update.Set(x => x.QueuePosition, n + 1), ct);
        }
    }

    private static async Task<IResult> MoveAsync(string stationId, QueueMoveRequest request, IWipStore<WipItem> items, IEventLogger log, ICurrentUserAccessor user, CancellationToken ct)
    {
        var (item, queue, error) = await QueueOfAsync(items, stationId, request.WipItemId, user, ct);
        if (error is not null) return error;
        var step = Clean(request.Direction)?.ToLowerInvariant() switch { "up" or "-1" => -1, "down" or "1" or "+1" => 1, _ => 0 };
        if (step == 0) return Invalid("Direction", "Direction must be up or down.");
        var index = queue.IndexOf(item!);
        var target = index + step;
        if (target < 0 || target >= queue.Count) return Conflict($"{item!.WipItemNo} is already {(step < 0 ? "first" : "last")} in the {stationId} queue.");
        if (step < 0 && queue[target].Expedited && !item!.Expedited) return Conflict($"{queue[target].WipItemNo} is expedited; expedite {item.WipItemNo} to move it ahead.");

        (queue[index], queue[target]) = (queue[target], queue[index]);
        if (item!.Expedited != queue[index].Expedited) item.Expedited = queue[index].Expedited;
        await RenumberAsync(items, queue, ct);
        await log.LogDetailedAsync("WipItem", item.Id, item.WipItemNo, EventAction.Updated, $"Queue {stationId}: moved {(step < 0 ? "up" : "down")} to position {target + 1}", ct);
        return Results.Ok(new { wipItemId = item.Id, item.WipItemNo, stationId, position = target + 1, queueLength = queue.Count,
            message = $"{item.WipItemNo} moved {(step < 0 ? "up" : "down")} to position {target + 1} at {stationId}." });
    }

    private static async Task<IResult> ExpediteAsync(string stationId, QueueExpediteRequest request, IWipStore<WipItem> items, IEventLogger log, ICurrentUserAccessor user,
        CancellationToken ct)
    {
        var (item, queue, error) = await QueueOfAsync(items, stationId, request.WipItemId, user, ct);
        if (error is not null) return error;
        queue.Remove(item!);
        queue.Insert(0, item!);
        await items.UpdateManyAsync(items.Filter.Eq(x => x.Id, item!.Id), Builders<WipItem>.Update.Set(x => x.Expedited, true).Set(x => x.Priority, "High")
            .Set(x => x.ExpediteReason, Clean(request.Reason)).Set(x => x.UpdatedAt, DateTime.UtcNow).Set(x => x.UpdatedBy, UserName(user)), ct);
        item.QueuePosition = null;
        await RenumberAsync(items, queue, ct);
        await log.LogDetailedAsync("WipItem", item.Id, item.WipItemNo, EventAction.Updated, $"Expedited at {stationId}{(Clean(request.Reason) is { } r ? $": {r}" : "")}", ct);
        return Results.Ok(new { wipItemId = item.Id, item.WipItemNo, stationId, position = 1, priority = "High", expedited = true, queueLength = queue.Count,
            message = $"{item.WipItemNo} expedited – now first in the {stationId} queue." });
    }

    // ------------------------------------------------------------------ carriers

    private static async Task<IResult> CarriersAsync(IWipStore<WipCarrierState> carrierStates, IWipStore<WipItem> items, IWipStore<WorkCenter> centers, ICurrentUserAccessor user,
        CancellationToken ct, string? workCenterId = null, string? stationId = null, string? carrierType = null, string? search = null)
    {
        var clientId = Client(user);
        var (center, stationCodes) = await LiveWipEndpoints.ScopeStationsAsync(centers, clientId, workCenterId, stationId, ct);
        if (Clean(workCenterId) is not null && center is null) return NotFound("Work center");
        var active = await items.FindAsync(items.Scope(clientId) & items.Filter.In(x => x.WipStatus, WipItemStatuses.Active) & items.Filter.Ne(x => x.CarrierId, null), cancellationToken: ct);
        var counts = active.GroupBy(i => i.CarrierId!, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
        var now = DateTime.UtcNow;
        var rows = (await carrierStates.FindAsync(carrierStates.Scope(clientId), cancellationToken: ct))
            .Where(c => stationCodes is null || stationCodes.Contains(c.StationId ?? "", StringComparer.OrdinalIgnoreCase))
            .Where(c => Clean(carrierType) is null || Same(carrierType, "All") || Same(c.CarrierType, carrierType))
            .Where(c => Matches(search, c.CarrierId, c.TrackerId, c.LocationName))
            .OrderBy(c => c.StationId).ThenBy(c => c.CarrierId)
            .Select(c => new
            {
                c.CarrierId, c.CarrierType, c.TrackerId, c.TrackerTech, c.StationId, c.ZoneId, c.LocationName, itemCount = counts.GetValueOrDefault(c.CarrierId),
                lastSeenAt = c.LastSeenAt, minutesSinceSeen = Math.Round((now - c.LastSeenAt).TotalMinutes, 1), c.BatteryPercent,
                lowBattery = c.BatteryPercent is < 20, c.Source
            }).ToList();
        return Results.Ok(new { items = rows, total = rows.Count, carrierTypes = WipEndpointHelpers.Merge(CarrierTypes, rows.Select(r => r.CarrierType)), trackerTechs = TrackerTechs });
    }

    /// <summary>Registers or updates a carrier's type / tracker (device events keep its location).</summary>
    private static async Task<IResult> SaveCarrierAsync(string carrierId, SaveCarrierRequest request, IWipStore<WipCarrierState> carrierStates, ICurrentUserAccessor user,
        CancellationToken ct)
    {
        if (request.BatteryPercent is < 0 or > 100) return Invalid("BatteryPercent", "Battery must be 0–100 %.");
        var state = await carrierStates.FirstOrDefaultAsync(carrierStates.Scope(Client(user)) & carrierStates.Filter.Eq(x => x.CarrierId, carrierId), cancellationToken: ct);
        var isNew = state is null;
        state ??= Stamp(new WipCarrierState { CarrierId = carrierId.Trim(), LastSeenAt = DateTime.UtcNow, Source = "Manual" }, user);
        state.CarrierType = Clean(request.CarrierType) is { } type ? OneOf(CarrierTypes, type) ?? type : state.CarrierType;
        state.TrackerId = Clean(request.TrackerId) ?? state.TrackerId;
        state.TrackerTech = Clean(request.TrackerTech) is { } tech ? OneOf(TrackerTechs, tech) ?? tech : state.TrackerTech;
        state.BatteryPercent = request.BatteryPercent ?? state.BatteryPercent;
        state.StationId = Clean(request.StationId) ?? state.StationId;
        state.LocationName = Clean(request.LocationName) ?? state.LocationName;
        if (isNew) await carrierStates.CreateAsync(state, ct);
        else await carrierStates.UpdateAsync(state.Id, Touch(state, user), ct);
        return isNew ? Results.Created($"/api/live-wip/carriers/{state.CarrierId}", state) : Results.Ok(state);
    }

    // ------------------------------------------------------------------ find: device commands

    internal static async Task<WipDeviceCommand> RecordCommandAsync(IWipStore<WipDeviceCommand> commands, string command, string carrierId, string? trackerId, DeviceCommandResult result,
        ICurrentUserAccessor user, CancellationToken ct)
    {
        var row = Stamp(new WipDeviceCommand
        {
            CommandNo = await commands.NextNumberAsync(Client(user), "command_no", "CMD-", 6, ct), Command = command, CarrierId = carrierId, TrackerId = trackerId,
            State = result.Accepted ? "Sent" : "Not Supported", SentAt = DateTime.UtcNow, Note = result.Message
        }, user);
        await commands.CreateAsync(row, ct);
        return row;
    }

    private static async Task<IResult> ReadAsync(string carrierId, IDeviceCommandGateway devices, IWipStore<WipCarrierState> carrierStates, IWipStore<WipDeviceCommand> commands,
        ICurrentUserAccessor user, CancellationToken ct)
    {
        var state = await carrierStates.FirstOrDefaultAsync(carrierStates.Scope(Client(user)) & carrierStates.Filter.Eq(x => x.CarrierId, carrierId), cancellationToken: ct);
        var result = await devices.RequestReadAsync(state?.TrackerId ?? carrierId, ct);
        var command = await RecordCommandAsync(commands, "Read", carrierId, state?.TrackerId, result, user, ct);
        var body = new { result.Accepted, result.Status, result.Message, commandId = command.Id, command.CommandNo, command.State, lastKnownLocation = state?.LocationName ?? state?.StationId };
        return result.Accepted ? Results.Accepted(value: body) : Results.Json(body, statusCode: StatusCodes.Status501NotImplemented);
    }

    private static async Task<IResult> CommandAsync(string id, IWipStore<WipDeviceCommand> commands, ICurrentUserAccessor user, CancellationToken ct)
    {
        var command = await ScopedAsync(commands, id, user, ct);
        if (command is null) return NotFound("Command");
        if (command.State == "Sent" && (DateTime.UtcNow - command.SentAt).TotalSeconds > NoResponseSeconds)
        {
            command.State = "No Response";
            command.Note ??= $"No acknowledgement within {NoResponseSeconds:0} s.";
            await commands.UpdateAsync(command.Id, command, ct);
        }

        return Results.Ok(new { id = command.Id, command.CommandNo, command.Command, command.CarrierId, command.TrackerId, state = command.State, at = command.AcknowledgedAt ?? command.SentAt,
            command.SentAt, command.AcknowledgedAt, command.Note, command.ReportedLocation });
    }

    /// <summary>Called by IoT &amp; Tracking (or a gateway) when the device acknowledges; a read reports where it is.</summary>
    private static async Task<IResult> AckAsync(string id, CommandAckRequest request, IWipStore<WipDeviceCommand> commands, IWipStore<WipCarrierState> carrierStates,
        ICurrentUserAccessor user, CancellationToken ct)
    {
        var command = await ScopedAsync(commands, id, user, ct);
        if (command is null) return NotFound("Command");
        var state = OneOf(["Acknowledged", "No Response"], request.State ?? "Acknowledged");
        if (state is null) return Invalid("State", "State must be Acknowledged or No Response.");
        command.State = state;
        command.AcknowledgedAt = state == "Acknowledged" ? DateTime.UtcNow : null;
        command.Note = Clean(request.Note) ?? command.Note;
        command.ReportedLocation = Clean(request.Location) ?? Clean(request.StationId);
        await commands.UpdateAsync(command.Id, Touch(command, user), ct);

        if (state == "Acknowledged" && command.ReportedLocation is not null)
        {
            var carrier = await carrierStates.FirstOrDefaultAsync(carrierStates.Scope(Client(user)) & carrierStates.Filter.Eq(x => x.CarrierId, command.CarrierId), cancellationToken: ct);
            if (carrier is not null)
            {
                carrier.LocationName = Clean(request.Location) ?? carrier.LocationName;
                carrier.StationId = Clean(request.StationId) ?? carrier.StationId;
                carrier.LastSeenAt = DateTime.UtcNow;
                await carrierStates.UpdateAsync(carrier.Id, carrier, ct);
            }
        }

        return Results.Ok(new { id = command.Id, command.CommandNo, state = command.State, command.AcknowledgedAt, command.ReportedLocation });
    }
}
