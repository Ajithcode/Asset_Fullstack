using System.Text.RegularExpressions;
using A360.Security;
using A360.Wip.Api.Operations;
using A360.Wip.Domain.Entities;
using A360.Wip.Repository.Repositories;
using A360.Wip.Repository.Repositories.Operations;
using MongoDB.Bson;
using MongoDB.Driver;

namespace A360.Wip.Api.Endpoints;

public sealed record SaveWipItemRequest(
    string? WipItemNo,
    string? ItemCode,
    string? ItemDescription,
    string? SerialNo,
    string? BatchNo,
    double? Quantity,
    string? Uom,
    string? Barcode,
    string? RfidEpc,
    string? JobOrderId,
    string? Priority,
    DateTime? ExpectedCompletion,
    string? ExternalRef,
    string? ExternalSystem,
    string? CarrierId,
    string? LinkMethod);

public sealed record ImportWipItemsRequest(string? JobOrderId, string? ExternalSystem, List<SaveWipItemRequest>? Items);

public sealed record WipItemStatusRequest(string? WipStatus, string? QualityStatus, string? Reason);

public sealed record LinkItemRequest(string? Item, string? CarrierId, string? JobOrderId, string? LinkMethod, string? LocationId, string? Remarks);

public sealed record UnlinkItemRequest(string? Item, string? LocationId, string? Remarks);

public sealed record TransferItemRequest(string? Item, string? ToCarrierId, string? LinkMethod, string? Remarks);

public sealed record JobLinkRequest(string? JobOrderId, string? RelationshipType, string? ChildRef, double? Quantity, string? LinkMethod, string? Remarks);

/// <summary>
/// WIP Item Register (/api/wip-items) and Job Asset &amp; WIP Linking (/api/wip-links).
/// Items are identified by id, WIP item no., serial, barcode, RFID EPC or external ref.
/// </summary>
public static class WipItemEndpoints
{
    public static IEndpointRouteBuilder MapWipItemEndpoints(this IEndpointRouteBuilder routes)
    {
        var items = routes.MapGroup("/api/wip-items").WithTags("WipItems");

        items.MapGet("", ListAsync).WithName("GetWipItems");
        items.MapGet("/summary", SummaryAsync).WithName("GetWipItemSummary");
        items.MapGet("/options", () => Results.Ok(new { statuses = WipItemStatuses.All, qualityStatuses = WipQualityStatuses.All, linkMethods = LinkMethods.All }))
            .WithName("GetWipItemOptions");
        items.MapGet("/resolve", ResolveAsync).WithName("ResolveWipItem");
        items.MapGet("/{id}", GetAsync).WithName("GetWipItemById");
        items.MapGet("/{id}/history", HistoryAsync).WithName("GetWipItemHistory");
        items.MapPost("", CreateAsync).WithName("CreateWipItem");
        items.MapPost("/import", ImportAsync).WithName("ImportWipItems");
        items.MapPut("/{id}", UpdateAsync).WithName("UpdateWipItem");
        items.MapPatch("/{id}/status", StatusAsync).WithName("UpdateWipItemStatus");
        items.MapDelete("/{id}", DeleteAsync).WithName("DeleteWipItem");

        var links = routes.MapGroup("/api/wip-links").WithTags("JobAssetWipLinking");

        links.MapGet("", LinksAsync).WithName("GetWipLinks");
        links.MapGet("/types", () => Results.Ok(new { relationshipTypes = WipLinkTypes.All, linkMethods = LinkMethods.All })).WithName("GetWipLinkTypes");
        links.MapGet("/carriers/{carrierId}", CarrierAsync).WithName("GetCarrierContents");
        links.MapPost("/link", LinkAsync).WithName("LinkWipItemToCarrier");
        links.MapPost("/unlink", UnlinkAsync).WithName("UnlinkWipItemFromCarrier");
        links.MapPost("/transfer", TransferAsync).WithName("TransferWipItemCarrier");
        links.MapPost("/job", JobLinkAsync).WithName("LinkToJobOrder");
        links.MapPost("/{id}/close", CloseAsync).WithName("CloseWipLink");

        return routes;
    }

    // ------------------------------------------------------------------ items

    private static async Task<IResult> ListAsync(
        WipTrackingService tracking, IWipStore<JobStageInstance> stages, IWipStore<WorkCenter> centers, IWipStore<WipCarrierState> carrierStates,
        ICurrentUserAccessor user, CancellationToken ct,
        string? search = null, string? status = null, string? quality = null, string? jobOrderId = null, string? carrierId = null,
        string? stationId = null, string? batchNo = null, bool activeOnly = false, int page = 1, int pageSize = 20, string? priority = null,
        bool dwellExceededOnly = false)
    {
        page = Math.Max(1, page);
        pageSize = pageSize is < 1 or > 500 ? 20 : pageSize;

        var store = tracking.Items;
        var f = store.Filter;
        var filter = store.Scope(Client(user));

        if (!string.IsNullOrWhiteSpace(search))
        {
            var rx = new BsonRegularExpression(Regex.Escape(search.Trim()), "i");
            // A tracker id finds the items on that carrier.
            var trackedCarriers = (await carrierStates.FindAsync(carrierStates.Scope(Client(user)) & carrierStates.Filter.Regex(x => x.TrackerId, rx), cancellationToken: ct))
                .Select(c => c.CarrierId).ToList();
            filter &= f.Or(f.Regex(x => x.WipItemNo, rx), f.Regex(x => x.SerialNo, rx), f.Regex(x => x.Barcode, rx), f.Regex(x => x.RfidEpc, rx),
                f.Regex(x => x.ItemCode, rx), f.Regex(x => x.ItemDescription, rx), f.Regex(x => x.BatchNo, rx), f.Regex(x => x.JobOrderNo, rx),
                f.Regex(x => x.CarrierId, rx), f.Regex(x => x.ExternalRef, rx), f.In(x => x.CarrierId, trackedCarriers));
        }

        if (WipItemStatuses.Normalize(status) is { } s) filter &= f.Eq(x => x.WipStatus, s);
        if (activeOnly) filter &= f.In(x => x.WipStatus, WipItemStatuses.Active);
        if (WipQualityStatuses.Normalize(quality) is { } q) filter &= f.Eq(x => x.QualityStatus, q);
        if (!string.IsNullOrWhiteSpace(jobOrderId)) filter &= f.Eq(x => x.JobOrderId, jobOrderId.Trim());
        if (!string.IsNullOrWhiteSpace(carrierId)) filter &= f.Eq(x => x.CarrierId, carrierId.Trim());
        if (!string.IsNullOrWhiteSpace(stationId)) filter &= f.Eq(x => x.CurrentStationId, stationId.Trim());
        if (!string.IsNullOrWhiteSpace(batchNo)) filter &= f.Eq(x => x.BatchNo, batchNo.Trim());
        if (!string.IsNullOrWhiteSpace(priority) && !string.Equals(priority.Trim(), "All", StringComparison.OrdinalIgnoreCase))
            filter &= f.Regex(x => x.Priority, new BsonRegularExpression($"^{Regex.Escape(priority.Trim())}$", "i"));

        var now = DateTime.UtcNow;
        var sort = Builders<WipItem>.Sort.Descending(x => x.LastSeenAt).Descending(x => x.CreatedAt);
        if (dwellExceededOnly)
        {
            var candidates = await store.FindAsync(filter & f.In(x => x.WipStatus, WipItemStatuses.Active), sort, cancellationToken: ct);
            var candidateLimits = await DwellLimitsAsync(candidates, stages, centers, Client(user), ct);
            var over = candidates.Where(i => candidateLimits.TryGetValue(i.Id, out var m) && DwellOf(i, now) > m).ToList();
            return Results.Ok(new { items = over.Skip((page - 1) * pageSize).Take(pageSize).Select(i => View(i, now, candidateLimits)), totalCount = (long)over.Count, page, pageSize });
        }

        var total = await store.CountAsync(filter, ct);
        var list = await store.FindAsync(filter, sort, (page - 1) * pageSize, pageSize, ct);
        var limits = await DwellLimitsAsync(list, stages, centers, Client(user), ct);

        return Results.Ok(new { items = list.Select(i => View(i, now, limits)), totalCount = total, page, pageSize });
    }

    private static async Task<IResult> SummaryAsync(WipTrackingService tracking, IWipStore<JobStageInstance> stages, IWipStore<WorkCenter> centers, ICurrentUserAccessor user,
        CancellationToken ct)
    {
        var all = await tracking.Items.FindAsync(tracking.Items.Scope(Client(user)), cancellationToken: ct);
        var activeItems = all.Where(i => WipItemStatuses.Active.Contains(i.WipStatus)).ToList();
        var limits = await DwellLimitsAsync(activeItems, stages, centers, Client(user), ct);
        var now = DateTime.UtcNow;

        return Results.Ok(new
        {
            total = all.Count,
            active = all.Count(i => WipItemStatuses.Active.Contains(i.WipStatus)),
            byStatus = WipItemStatuses.All.ToDictionary(s => s, s => all.Count(i => i.WipStatus == s)),
            byQuality = WipQualityStatuses.All.ToDictionary(s => s, s => all.Count(i => i.QualityStatus == s)),
            onCarriers = all.Count(i => i.CarrierId is not null && WipItemStatuses.Active.Contains(i.WipStatus)),
            activeCarriers = all.Where(i => i.CarrierId is not null && WipItemStatuses.Active.Contains(i.WipStatus)).Select(i => i.CarrierId).Distinct().Count(),
            dwellExceeded = activeItems.Count(i => limits.TryGetValue(i.Id, out var m) && DwellOf(i, now) > m),
            qualityHold = all.Count(i => i.QualityStatus is WipQualityStatuses.Failed or WipQualityStatuses.Quarantine or WipQualityStatuses.Rework
                && WipItemStatuses.Active.Contains(i.WipStatus))
        });
    }

    private static async Task<IResult> ResolveAsync(string identifier, WipTrackingService tracking, ICurrentUserAccessor user, CancellationToken ct)
    {
        var item = await tracking.ResolveAsync(Client(user), identifier, ct);
        return item is null ? Results.NotFound(new { message = $"No WIP item matches '{identifier}'." }) : Results.Ok(await DetailAsync(item, tracking, ct));
    }

    private static async Task<IResult> GetAsync(string id, WipTrackingService tracking, ICurrentUserAccessor user, CancellationToken ct)
    {
        var item = await tracking.Items.GetScopedAsync(id, Client(user), ct);
        return item is null ? Results.NotFound() : Results.Ok(await DetailAsync(item, tracking, ct));
    }

    private static async Task<IResult> HistoryAsync(string id, IWipStore<TraceabilityEvent> trace, ICurrentUserAccessor user, CancellationToken ct)
    {
        var events = await trace.FindAsync(trace.Scope(Client(user)) & trace.Filter.Eq(x => x.WipItemId, id),
            Builders<TraceabilityEvent>.Sort.Ascending(x => x.EventTime), cancellationToken: ct);
        return Results.Ok(events);
    }

    private static async Task<IResult> CreateAsync(
        SaveWipItemRequest request, WipTrackingService tracking, IJobOrderRepository orders, ICurrentUserAccessor user, CancellationToken ct)
    {
        var (item, error) = await BuildAsync(request, null, tracking, orders, user, ct);
        if (item is null) return error!;

        var ctx = JobExecutionEndpoints.Ctx(user);
        item = await tracking.RegisterAsync(item, ctx, ct);

        if (OperationText.Clean(request.CarrierId) is { } carrier)
        {
            var linked = await tracking.LinkAsync(item, carrier, item.JobOrderId, item.JobOrderNo, request.LinkMethod, null, ctx, ct);
            if (!linked.Ok) return Results.Conflict(new { message = $"Item registered as {item.WipItemNo}, but not linked: {linked.Message}", item });
        }

        return Results.Created($"/api/wip-items/{item.Id}", View(item, DateTime.UtcNow));
    }

    /// <summary>Bulk registration, e.g. PCB identifiers received with a production order from MES. Rows that fail are reported, the rest are created.</summary>
    private static async Task<IResult> ImportAsync(
        ImportWipItemsRequest request, WipTrackingService tracking, IJobOrderRepository orders, ICurrentUserAccessor user, CancellationToken ct)
    {
        if (request.Items is not { Count: > 0 }) return Results.ValidationProblem(new Dictionary<string, string[]> { ["Items"] = ["Send at least one item."] });
        if (request.Items.Count > 5000) return Results.ValidationProblem(new Dictionary<string, string[]> { ["Items"] = ["At most 5000 items per import."] });

        var ctx = JobExecutionEndpoints.Ctx(user) with { Source = EventSources.External };
        var created = new List<object>();
        var failed = new List<object>();
        var row = 0;

        foreach (var line in request.Items)
        {
            row++;
            var effective = line with
            {
                JobOrderId = line.JobOrderId ?? request.JobOrderId,
                ExternalSystem = line.ExternalSystem ?? request.ExternalSystem
            };

            var (item, error) = await BuildAsync(effective, null, tracking, orders, user, ct);

            if (item is null)
            {
                failed.Add(new { row, serialNo = line.SerialNo, barcode = line.Barcode, error = DescribeError(error) });
                continue;
            }

            item = await tracking.RegisterAsync(item, ctx, ct);
            created.Add(new { row, item.Id, item.WipItemNo, item.SerialNo });
        }

        return Results.Ok(new { created = created.Count, failed = failed.Count, items = created, errors = failed });
    }

    private static async Task<IResult> UpdateAsync(
        string id, SaveWipItemRequest request, WipTrackingService tracking, IJobOrderRepository orders, ICurrentUserAccessor user, CancellationToken ct)
    {
        var existing = await tracking.Items.GetScopedAsync(id, Client(user), ct);
        if (existing is null) return Results.NotFound();

        var (item, error) = await BuildAsync(request, existing, tracking, orders, user, ct);
        if (item is null) return error!;

        await tracking.SaveItemAsync(item, JobExecutionEndpoints.Ctx(user), ct);
        return Results.Ok(View(item, DateTime.UtcNow));
    }

    private static async Task<IResult> StatusAsync(string id, WipItemStatusRequest request, WipTrackingService tracking, ICurrentUserAccessor user, CancellationToken ct)
    {
        var item = await tracking.Items.GetScopedAsync(id, Client(user), ct);
        if (item is null) return Results.NotFound();

        var status = WipItemStatuses.Normalize(request.WipStatus);
        var quality = WipQualityStatuses.Normalize(request.QualityStatus);

        if (status is null && quality is null)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["WipStatus"] = ["Send a WIP status and / or a quality status."] });
        }

        if ((status is WipItemStatuses.OnHold or WipItemStatuses.Scrapped || quality is WipQualityStatuses.Quarantine or WipQualityStatuses.Failed)
            && OperationText.Clean(request.Reason) is null)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["Reason"] = ["Give a reason."] });
        }

        var ctx = JobExecutionEndpoints.Ctx(user);
        var before = $"{item.WipStatus}/{item.QualityStatus}";
        item.WipStatus = status ?? item.WipStatus;
        item.QualityStatus = quality ?? item.QualityStatus;
        if (item.WipStatus == WipItemStatuses.Completed) item.CompletedAt ??= DateTime.UtcNow;

        await tracking.SaveItemAsync(item, ctx, ct);
        await tracking.TraceAsync(item, quality is null ? TraceDimensions.Process : TraceDimensions.Quality,
            $"Status {before} → {item.WipStatus}/{item.QualityStatus}", ctx, ct, result: item.QualityStatus, remarks: request.Reason);

        return Results.Ok(View(item, DateTime.UtcNow));
    }

    private static async Task<IResult> DeleteAsync(string id, WipTrackingService tracking, ICurrentUserAccessor user, CancellationToken ct)
    {
        var item = await tracking.Items.GetScopedAsync(id, Client(user), ct);
        if (item is null) return Results.NotFound();

        if (await tracking.ActiveCarrierLinkAsync(item.Id, ct) is { } link)
        {
            return Results.Conflict(new { message = $"{WipTrackingService.Label(item)} is on carrier {link.CarrierId}. Unlink it first." });
        }

        item.IsDeleted = true;
        await tracking.SaveItemAsync(item, JobExecutionEndpoints.Ctx(user), ct);
        return Results.NoContent();
    }

    // ------------------------------------------------------------------ links

    private static async Task<IResult> LinksAsync(
        WipTrackingService tracking, ICurrentUserAccessor user, CancellationToken ct,
        string? carrierId = null, string? itemId = null, string? jobOrderId = null, string? relationshipType = null, bool? active = null,
        int page = 1, int pageSize = 50)
    {
        page = Math.Max(1, page);
        pageSize = pageSize is < 1 or > 500 ? 50 : pageSize;

        var store = tracking.Links;
        var f = store.Filter;
        var filter = store.Scope(Client(user));

        if (!string.IsNullOrWhiteSpace(carrierId)) filter &= f.Eq(x => x.CarrierId, carrierId.Trim());
        if (!string.IsNullOrWhiteSpace(itemId)) filter &= f.Eq(x => x.WipItemId, itemId.Trim());
        if (!string.IsNullOrWhiteSpace(jobOrderId)) filter &= f.Eq(x => x.JobOrderId, jobOrderId.Trim());
        if (WipLinkTypes.Normalize(relationshipType) is { } type) filter &= f.Eq(x => x.RelationshipType, type);
        if (active is { } a) filter &= f.Eq(x => x.IsActive, a);

        var total = await store.CountAsync(filter, ct);
        var list = await store.FindAsync(filter, Builders<WipCarrierLink>.Sort.Descending(x => x.LinkedFrom), (page - 1) * pageSize, pageSize, ct);

        return Results.Ok(new { items = list, totalCount = total, page, pageSize });
    }

    /// <summary>What is on a carrier now, and where the carrier is.</summary>
    private static async Task<IResult> CarrierAsync(string carrierId, WipTrackingService tracking, ICurrentUserAccessor user, CancellationToken ct)
    {
        var clientId = Client(user);
        var contents = await tracking.CarrierContentsAsync(clientId, carrierId, ct);
        var location = await tracking.CarrierLocationAsync(clientId, carrierId, ct);

        return Results.Ok(new
        {
            carrierId,
            location,
            itemCount = contents.Count,
            items = contents.Select(l => new { l.Id, l.LinkNo, l.WipItemId, l.ChildRef, l.SerialNo, l.BatchNo, l.Quantity, l.JobOrderNo, l.LinkedFrom, l.LinkedBy, l.LinkMethod })
        });
    }

    private static async Task<IResult> LinkAsync(LinkItemRequest request, WipTrackingService tracking, IJobOrderRepository orders, ICurrentUserAccessor user, CancellationToken ct)
    {
        if (OperationText.Clean(request.CarrierId) is not { } carrier) return Results.ValidationProblem(new Dictionary<string, string[]> { ["CarrierId"] = ["Carrier is required."] });

        var item = await tracking.ResolveAsync(Client(user), request.Item, ct);
        if (item is null) return Results.NotFound(new { message = $"No WIP item matches '{request.Item}'." });

        JobOrder? order = null;
        if (OperationText.Clean(request.JobOrderId) is { } jobId)
        {
            (order, var error) = await JobExecutionEndpoints.LoadAsync(jobId, orders, user, ct);
            if (order is null) return error!;
            if (item.JobOrderId is not null && item.JobOrderId != order.Id)
                return Results.Conflict(new { message = $"{WipTrackingService.Label(item)} belongs to {item.JobOrderNo}, not {order.JobOrderNo}." });
            item.JobOrderId = order.Id;
            item.JobOrderNo = order.JobOrderNo;
        }

        return (await tracking.LinkAsync(item, carrier, order?.Id, order?.JobOrderNo, request.LinkMethod, request.LocationId, JobExecutionEndpoints.Ctx(user), ct, request.Remarks)).ToResult();
    }

    private static async Task<IResult> UnlinkAsync(UnlinkItemRequest request, WipTrackingService tracking, ICurrentUserAccessor user, CancellationToken ct)
    {
        var item = await tracking.ResolveAsync(Client(user), request.Item, ct);
        if (item is null) return Results.NotFound(new { message = $"No WIP item matches '{request.Item}'." });

        return (await tracking.UnlinkAsync(item, request.LocationId, JobExecutionEndpoints.Ctx(user), ct, request.Remarks)).ToResult();
    }

    private static async Task<IResult> TransferAsync(TransferItemRequest request, WipTrackingService tracking, ICurrentUserAccessor user, CancellationToken ct)
    {
        if (OperationText.Clean(request.ToCarrierId) is not { } to) return Results.ValidationProblem(new Dictionary<string, string[]> { ["ToCarrierId"] = ["Target carrier is required."] });

        var item = await tracking.ResolveAsync(Client(user), request.Item, ct);
        if (item is null) return Results.NotFound(new { message = $"No WIP item matches '{request.Item}'." });

        return (await tracking.TransferAsync(item, to, request.LinkMethod, JobExecutionEndpoints.Ctx(user), ct, request.Remarks)).ToResult();
    }

    private static async Task<IResult> JobLinkAsync(JobLinkRequest request, WipTrackingService tracking, IJobOrderRepository orders, ICurrentUserAccessor user, CancellationToken ct)
    {
        if (OperationText.Clean(request.ChildRef) is not { } child) return Results.ValidationProblem(new Dictionary<string, string[]> { ["ChildRef"] = ["What to link is required."] });

        var (order, error) = await JobExecutionEndpoints.LoadAsync(request.JobOrderId ?? string.Empty, orders, user, ct);
        if (order is null) return error!;

        return (await tracking.LinkToJobAsync(order, request.RelationshipType ?? string.Empty, child, request.Quantity ?? 1, request.LinkMethod, JobExecutionEndpoints.Ctx(user), ct, request.Remarks)).ToResult();
    }

    private static async Task<IResult> CloseAsync(string id, WipTrackingService tracking, ICurrentUserAccessor user, CancellationToken ct)
    {
        var link = await tracking.Links.GetScopedAsync(id, Client(user), ct);
        if (link is null) return Results.NotFound();

        if (link.RelationshipType == WipLinkTypes.ItemOnCarrier && link.WipItemId is not null && await tracking.Items.GetByIdAsync(link.WipItemId, ct) is { } item)
        {
            return (await tracking.UnlinkAsync(item, null, JobExecutionEndpoints.Ctx(user), ct)).ToResult();
        }

        return (await tracking.CloseJobLinkAsync(link, JobExecutionEndpoints.Ctx(user), ct)).ToResult();
    }

    // ------------------------------------------------------------------ helpers

    private static async Task<(WipItem? Item, IResult? Error)> BuildAsync(
        SaveWipItemRequest request, WipItem? existing, WipTrackingService tracking, IJobOrderRepository orders, ICurrentUserAccessor user, CancellationToken ct)
    {
        var me = user.GetCurrentUser();
        var errors = new Dictionary<string, string[]>();

        if (OperationText.Clean(request.SerialNo) is null && OperationText.Clean(request.Barcode) is null
            && OperationText.Clean(request.RfidEpc) is null && OperationText.Clean(request.ItemCode) is null)
        {
            errors["SerialNo"] = ["Give at least a serial no., barcode, RFID EPC or item code."];
        }

        if (request.Quantity is <= 0) errors["Quantity"] = ["Quantity must be greater than 0."];
        if (errors.Count > 0) return (null, Results.ValidationProblem(errors));

        var item = existing ?? new WipItem { ClientId = me?.ClientId, TenantId = me?.TenantId };
        item.WipItemNo = existing?.WipItemNo ?? OperationText.Clean(request.WipItemNo)!;
        item.ItemCode = OperationText.Clean(request.ItemCode);
        item.ItemDescription = OperationText.Clean(request.ItemDescription);
        item.SerialNo = OperationText.Clean(request.SerialNo);
        item.BatchNo = OperationText.Clean(request.BatchNo);
        item.Quantity = request.Quantity ?? item.Quantity;
        item.Uom = OperationText.Clean(request.Uom);
        item.Barcode = OperationText.Clean(request.Barcode);
        item.RfidEpc = OperationText.Clean(request.RfidEpc);
        item.Priority = OperationText.Clean(request.Priority);
        item.ExpectedCompletion = request.ExpectedCompletion;
        item.ExternalRef = OperationText.Clean(request.ExternalRef);
        item.ExternalSystem = OperationText.Clean(request.ExternalSystem);

        if (OperationText.Clean(request.JobOrderId) is { } jobId && jobId != existing?.JobOrderId)
        {
            var (order, error) = await JobExecutionEndpoints.LoadAsync(jobId, orders, user, ct);
            if (order is null) return (null, error);
            item.JobOrderId = order.Id;
            item.JobOrderNo = order.JobOrderNo;
            item.CurrentProcessCode = order.ProcessCode;
            item.BatchNo ??= order.BatchNo;
            item.ItemCode ??= order.ProductCode;
            item.Priority ??= order.Priority;
        }

        if (await tracking.DuplicateIdentifierAsync(item.ClientId, item, ct) is { } duplicate)
        {
            return (null, Results.Conflict(new { message = duplicate }));
        }

        return (item, null);
    }

    private static async Task<object> DetailAsync(WipItem item, WipTrackingService tracking, CancellationToken ct)
    {
        var link = await tracking.ActiveCarrierLinkAsync(item.Id, ct);
        var carrier = link?.CarrierId is { } c ? await tracking.CarrierLocationAsync(item.ClientId, c, ct) : null;
        return new { item = View(item, DateTime.UtcNow), activeLink = link, carrierLocation = carrier };
    }

    /// <summary>
    /// Dwell limit per item: the current stage's MaxDwellMinutes, else the current station's (work-center station
    /// settings). Items without either have no limit.
    /// </summary>
    internal static async Task<Dictionary<string, double>> DwellLimitsAsync(IReadOnlyCollection<WipItem> list, IWipStore<JobStageInstance> stages, IWipStore<WorkCenter> centers,
        string? clientId, CancellationToken ct)
    {
        var limits = new Dictionary<string, double>();
        if (list.Count == 0) return limits;
        var jobIds = list.Select(i => i.JobOrderId).OfType<string>().Distinct().ToList();
        var stageLimits = jobIds.Count == 0 ? new Dictionary<(string, int), double>()
            : (await stages.FindAsync(stages.Scope(clientId) & stages.Filter.In(x => x.JobOrderId, jobIds), cancellationToken: ct))
                .Where(s => s.Definition.MaxDwellMinutes is > 0)
                .GroupBy(s => (s.JobOrderId, s.StageNo)).ToDictionary(g => g.Key, g => (double)g.First().Definition.MaxDwellMinutes!.Value);
        var stationLimits = (await centers.FindAsync(centers.Scope(clientId), cancellationToken: ct)).SelectMany(c => c.Stations)
            .Where(s => s.MaxDwellMinutes is > 0).GroupBy(s => s.StationCode, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => (double)g.First().MaxDwellMinutes!.Value, StringComparer.OrdinalIgnoreCase);
        foreach (var i in list)
        {
            if (i.JobOrderId is not null && i.CurrentStageNo is { } no && stageLimits.TryGetValue((i.JobOrderId, no), out var s)) limits[i.Id] = s;
            else if (i.CurrentStationId is not null && stationLimits.TryGetValue(i.CurrentStationId, out var st)) limits[i.Id] = st;
        }

        return limits;
    }

    internal static double? DwellOf(WipItem i, DateTime now) =>
        i.StageEntryAt is { } entry && WipItemStatuses.Active.Contains(i.WipStatus) ? Math.Round((now - entry).TotalMinutes, 1) : null;

    internal static object View(WipItem i, DateTime now, IReadOnlyDictionary<string, double>? limits = null) => new
    {
        i.Id,
        i.WipItemNo,
        i.ItemCode,
        i.ItemDescription,
        i.SerialNo,
        i.BatchNo,
        i.Quantity,
        i.Uom,
        i.Barcode,
        i.RfidEpc,
        i.JobOrderId,
        i.JobOrderNo,
        i.CarrierId,
        i.CurrentProcessCode,
        i.CurrentStageNo,
        i.CurrentStageName,
        i.CurrentStationId,
        i.PreviousStationId,
        i.NextExpectedStationId,
        i.LastLocationId,
        i.LastZoneId,
        i.LastLocationName,
        i.LocationSource,
        i.LastSeenAt,
        i.StageEntryAt,
        dwellMinutes = i.StageEntryAt is { } entry && WipItemStatuses.Active.Contains(i.WipStatus) ? Math.Round((now - entry).TotalMinutes, 1) : (double?)null,
        i.QualityStatus,
        i.WipStatus,
        i.Priority,
        i.ExpectedCompletion,
        i.ExternalRef,
        i.ExternalSystem,
        i.ReworkCount,
        i.CompletedAt,
        i.CreatedAt,
        maxDwellMinutes = limits is not null && limits.TryGetValue(i.Id, out var limit) ? limit : (double?)null,
        dwellExceeded = limits is not null && limits.TryGetValue(i.Id, out var max) && DwellOf(i, now) > max,
        i.QueuePosition,
        i.Expedited,
        i.IssueId
    };

    private static string DescribeError(IResult? error) => error switch
    {
        Microsoft.AspNetCore.Http.HttpResults.ValidationProblem v => string.Join("; ", v.ProblemDetails.Errors.SelectMany(e => e.Value)),
        Microsoft.AspNetCore.Http.HttpResults.Conflict<object> c => c.Value?.ToString() ?? "Conflict",
        _ => error?.GetType().Name ?? "Invalid"
    };

    private static string? Client(ICurrentUserAccessor user) => user.GetCurrentUser()?.ClientId;
}
