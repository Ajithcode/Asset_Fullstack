using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Repository.Repositories;
using A360.Security;
using A360.Wip.Api.Contracts;
using A360.Wip.Api.Operations;
using A360.Wip.Domain.Entities;
using A360.Wip.Repository.Repositories;
using A360.Wip.Repository.Repositories.Operations;
using static A360.Wip.Api.Endpoints.WipEndpointHelpers;

namespace A360.Wip.Api.Endpoints;

/// <summary>
/// Production / Output API of the WIP / Operations module: production runs against job orders and their output.
/// Runs are scoped to the signed-in user's client. They do not change the job order.
/// </summary>
public static class ProductionEndpoints
{
    private const string EntityName = "ProductionRecord";

    public static RouteGroupBuilder MapProductionEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/production-records")
            .WithTags("ProductionRecords");

        group.MapGet("", GetRecordsAsync).WithName("GetProductionRecords");
        group.MapGet("/summary", GetSummaryAsync).WithName("GetProductionRecordSummary");
        group.MapGet("/filter-options", GetFilterOptionsAsync).WithName("GetProductionRecordFilterOptions");
        group.MapGet("/next-no", GetNextNoAsync).WithName("GetNextProductionRecordNo");
        group.MapGet("/export", ExportAsync).WithName("ExportProductionRecords");
        group.MapGet("/job/{jobId}", GetByJobAsync).WithName("GetProductionRecordsByJobId");
        group.MapGet("/{id}", GetByIdAsync).WithName("GetProductionRecordById");

        group.MapPost("", CreateAsync).WithName("CreateProductionRecord");
        group.MapPut("/{id}", UpdateAsync).WithName("UpdateProductionRecord");
        group.MapPatch("/{id}/output", RecordOutputAsync).WithName("RecordProductionOutput");
        group.MapPatch("/{id}/status", UpdateStatusAsync).WithName("UpdateProductionRecordStatus");
        group.MapDelete("/{id}", DeleteAsync).WithName("DeleteProductionRecord");
        group.MapPost("/bulk-delete", BulkDeleteAsync).WithName("BulkDeleteProductionRecords");
        group.MapPost("/{id}/rejects", LogRejectsAsync).WithName("LogProductionRejects");
        group.MapGet("/{id}/detail", GetDetailAsync).WithName("GetProductionRecordDetail");
        group.MapPost("/{id}/attachments", AddAttachmentAsync).WithName("AddProductionAttachment");
        group.MapDelete("/{id}/attachments/{attachmentId}", DeleteAttachmentAsync).WithName("DeleteProductionAttachment");

        return group;
    }

    // ------------------------------------------------------------------ queries

    /// <summary>
    /// The grid. period: today, thisWeek, thisMonth, last7Days, last30Days, … (or from / to) on the run's start (else
    /// planned start, else creation). process, product, line, status (At Risk included), jobOrderId.
    /// sortBy: productionNo (default, newest first), jobOrderNo, product, process, line, plannedQty, actualQty, yield,
    /// rejectQty, status, startedAt.
    /// </summary>
    private static async Task<IResult> GetRecordsAsync(
        IProductionRecordRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken,
        string? search = null,
        string? period = null,
        DateTime? from = null,
        DateTime? to = null,
        string? process = null,
        string? product = null,
        string? line = null,
        string? status = null,
        string? jobOrderId = null,
        string? sortBy = null,
        string? sortDir = null,
        int page = 1,
        int pageSize = 10,
        string? owner = null)
    {
        (page, pageSize) = Paging(page, pageSize);
        var rows = Sort(await QueryAsync(repository, currentUser, search, period, from, to, process, product, line, status, jobOrderId, cancellationToken), sortBy, sortDir);
        if (!string.IsNullOrWhiteSpace(owner)) rows = rows.Where(r => Same(r.Owner, owner)).ToList();
        return Results.Ok(new ProductionPageResponse(PageOf(rows, page, pageSize), rows.Count, page, pageSize));
    }

    /// <summary>The cards: Planned Output, Actual Output, Yield, Reject Rate, OEE (average of runs with OEE). Every filter but status applies.</summary>
    private static async Task<IResult> GetSummaryAsync(
        IProductionRecordRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken,
        string? search = null,
        string? period = null,
        DateTime? from = null,
        DateTime? to = null,
        string? process = null,
        string? product = null,
        string? line = null,
        string? jobOrderId = null)
    {
        var rows = (await QueryAsync(repository, currentUser, search, period, from, to, process, product, line, null, jobOrderId, cancellationToken))
            .Where(r => r.StoredStatus != ProductionStatuses.Cancelled)
            .ToList();

        var planned = rows.Sum(r => r.PlannedQty);
        var actual = rows.Sum(r => r.ActualQty);
        var good = rows.Sum(r => r.GoodQty);
        var reject = rows.Sum(r => r.RejectQty);
        var oee = rows.Where(r => r.Oee is not null).Select(r => r.Oee!.Value).ToList();

        double? Pct(double part, double whole) => whole > 0 ? Math.Round(100 * part / whole, 1) : null;

        return Results.Ok(new ProductionSummaryResponse(
            rows.Count,
            planned,
            actual,
            good,
            reject,
            Pct(good, actual),
            Pct(reject, actual),
            Pct(actual, planned),
            oee.Count == 0 ? null : Math.Round(oee.Average(), 1),
            rows.LongCount(r => r.StoredStatus == ProductionStatuses.InProgress),
            rows.LongCount(r => r.StoredStatus == ProductionStatuses.Completed),
            rows.LongCount(r => r.Status == ProductionStatuses.AtRisk)));
    }

    private static async Task<IResult> GetFilterOptionsAsync(
        IProductionRecordRepository repository,
        IJobOrderRepository jobOrders,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var clientId = ClientOf(currentUser);
        var records = await repository.GetAllForClientAsync(clientId, null, cancellationToken);
        var (orders, _) = await jobOrders.SearchAsync(new JobOrderQuery(clientId, null, null, null, null, null, null, null, null, null), 1, 200, cancellationToken);

        return Results.Ok(new
        {
            Periods = new[] { "today", "yesterday", "thisWeek", "lastWeek", "thisMonth", "lastMonth", "last7Days", "last30Days", "last90Days" },
            Processes = Merge(ProductionDefaults.Processes, records.Select(r => r.Process)),
            Products = Merge([], records.Select(r => r.Product)),
            Lines = Merge(ProductionDefaults.Lines, records.Select(r => r.Line)),
            Statuses = ProductionStatuses.All,
            Owners = Merge([], records.Select(r => r.Owner).Concat(orders.Select(o => o.AssignedTo))),
            RejectReasons = Merge(OperatorConsoleEndpoints.RejectReasons, records.SelectMany(r => r.RejectLog.Select(x => x.Reason))),
            DefaultProcess = ProductionDefaults.DefaultProcess,
            DefaultLine = ProductionDefaults.DefaultLine,
            JobOrders = orders
                .Where(o => !JobOrderStatuses.Closed.Contains(o.Status))
                .Select(o => new { o.Id, o.JobOrderNo, o.JobName, Label = $"{o.JobOrderNo} – {o.JobName}", o.Status })
        });
    }

    private static async Task<IResult> GetNextNoAsync(IProductionRecordRepository repository, ICurrentUserAccessor currentUser, CancellationToken cancellationToken) =>
        Results.Ok(new { ProductionNo = await NextNoAsync(repository, ClientOf(currentUser), cancellationToken) });

    private static async Task<IResult> ExportAsync(
        IProductionRecordRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken,
        string? search = null,
        string? period = null,
        DateTime? from = null,
        DateTime? to = null,
        string? process = null,
        string? product = null,
        string? line = null,
        string? status = null,
        string? jobOrderId = null,
        string? sortBy = null,
        string? sortDir = null)
    {
        var rows = Sort(await QueryAsync(repository, currentUser, search, period, from, to, process, product, line, status, jobOrderId, cancellationToken), sortBy, sortDir);

        return CsvFile(
            "production-output",
            "Production No.,Job Order,Product / Output,Batch No.,Process,Line / Work Center,Planned Qty,Actual Qty,Good Qty,Reject Qty,Yield (%),Reject Rate (%),OEE (%),Status,Start,End",
            rows.Select(r => new[]
            {
                Csv(r.ProductionNo), Csv(r.JobOrderNo), Csv(r.Product), Csv(r.BatchNo), Csv(r.Process), Csv(r.Line),
                Num(r.PlannedQty), Num(r.ActualQty), Num(r.GoodQty), Num(r.RejectQty), Num(r.Yield, "0.#"), Num(r.RejectRate, "0.#"), Num(r.Oee, "0.#"),
                Csv(r.Status), Date(r.StartedAt), Date(r.EndedAt)
            }));
    }

    private static async Task<IResult> GetByJobAsync(string jobId, IProductionRecordRepository repository, ICurrentUserAccessor currentUser, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        return Results.Ok((await repository.GetByJobIdAsync(jobId, cancellationToken)).Where(r => Visible(r, currentUser)).Select(r => ProductionResponse.From(r, now)));
    }

    private static async Task<IResult> GetByIdAsync(string id, IProductionRecordRepository repository, ICurrentUserAccessor currentUser, IEventLogger eventLogger, CancellationToken cancellationToken)
    {
        var (record, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (record is null)
        {
            return error!;
        }

        await eventLogger.LogAsync(EntityName, record.Id, record.ProductionNo, EventAction.Viewed, cancellationToken);
        return Results.Ok(ProductionResponse.From(record, DateTime.UtcNow));
    }

    // ------------------------------------------------------------------ commands

    /// <summary>Add Production. Starts Planned (In Progress when a start time is sent); defaults Fabrication on Line A.</summary>
    private static async Task<IResult> CreateAsync(
        SaveProductionRequest request,
        IProductionRecordRepository repository,
        IJobOrderRepository jobOrders,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var errors = request.Validate(isCreate: true);

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var user = currentUser.GetCurrentUser();
        var clientId = user?.ClientId;
        var job = await ProgressLogEndpoints.FindJobOrderAsync(request.RequestedJob!, jobOrders, clientId, cancellationToken);

        if (job is null)
        {
            return Invalid("JobOrderId", $"Job Order '{request.RequestedJob}' not found.");
        }

        if (job.Status == JobOrderStatuses.Cancelled)
        {
            return Results.Conflict(new { message = $"{job.JobOrderNo} is cancelled." });
        }

        var record = new ProductionRecord
        {
            ProductionNo = await NextNoAsync(repository, clientId, cancellationToken),
            JobId = job.Id,
            JobOrderNo = job.JobOrderNo,
            JobName = job.JobName,
            AssetId = job.AssetId,
            Process = ProductionDefaults.DefaultProcess,
            Line = ProductionDefaults.DefaultLine,
            PlannedStart = job.PlannedStartDate,
            PlannedEnd = job.PlannedEndDate,
            Owner = job.AssignedTo,
            Status = ProductionStatuses.Planned,
            ClientId = clientId,
            TenantId = user?.TenantId,
            CreatedBy = user?.UserName ?? request.UserName,
            CreatedAt = DateTime.UtcNow,
            IsDeleted = false
        };

        request.ApplyTo(record);

        if (record.StartedAt is not null)
        {
            record.Status = record.EndedAt is null ? ProductionStatuses.InProgress : ProductionStatuses.Completed;
        }

        if (Check(record) is { } invalid)
        {
            return invalid;
        }

        Note(record, record.CreatedBy, $"Run created for {job.JobOrderNo} ({record.PlannedQty} {record.Unit} planned).");
        record = await repository.CreateAsync(record, cancellationToken);

        await eventLogger.LogAsync(EntityName, record.Id, record.ProductionNo, EventAction.Created, cancellationToken);

        return Results.Created($"/api/production-records/{record.Id}", ProductionResponse.From(record, DateTime.UtcNow));
    }

    /// <summary>Edit. A field left null keeps its value. Cancelled runs cannot be edited; the job cannot change.</summary>
    private static async Task<IResult> UpdateAsync(
        string id,
        SaveProductionRequest request,
        IProductionRecordRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var (record, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (record is null)
        {
            return error!;
        }

        if (ProductionMath.StoredStatus(record) == ProductionStatuses.Cancelled)
        {
            return Results.Conflict(new { message = $"{record.ProductionNo} is cancelled and can no longer be changed." });
        }

        var errors = request.Validate(isCreate: false);

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        if (request.RequestedJob is { } job && job != record.JobId && !Same(job, record.JobOrderNo))
        {
            return Invalid("JobOrderId", "A run's job order cannot be changed.");
        }

        request.ApplyTo(record);
        Note(record, UserOf(currentUser, request.UserName), "Details edited.");
        return await SaveAsync(record, currentUser, request.UserName, repository, eventLogger, cancellationToken);
    }

    /// <summary>Record output (actual / reject quantity, downtime). Starts a Planned run. Not for cancelled runs.</summary>
    private static async Task<IResult> RecordOutputAsync(
        string id,
        RecordOutputRequest request,
        IProductionRecordRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var (record, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (record is null)
        {
            return error!;
        }

        var status = ProductionMath.StoredStatus(record);

        if (status is ProductionStatuses.Cancelled or ProductionStatuses.Completed)
        {
            return Results.Conflict(new { message = $"{record.ProductionNo} is {status}; reopen it to record output." });
        }

        if (new[] { request.ActualQty, request.RejectQty, request.AddActualQty, request.AddRejectQty, request.DowntimeMinutes }.Any(v => v < 0))
        {
            return Invalid("Output", "Quantities and downtime cannot be negative.");
        }

        record.ActualQty = request.ActualQty ?? record.ActualQty + (request.AddActualQty ?? 0);
        record.RejectQty = request.RejectQty ?? record.RejectQty + (request.AddRejectQty ?? 0);
        record.DowntimeMinutes = request.DowntimeMinutes ?? record.DowntimeMinutes;
        record.Remarks = Clean(request.Remarks) ?? record.Remarks;

        if (status == ProductionStatuses.Planned && record.ActualQty > 0)
        {
            record.Status = ProductionStatuses.InProgress;
            record.StartedAt ??= DateTime.UtcNow;
        }

        Note(record, UserOf(currentUser, request.UserName), $"Output recorded: actual {record.ActualQty}, reject {record.RejectQty}, downtime {record.DowntimeMinutes} min.");

        return await SaveAsync(record, currentUser, request.UserName, repository, eventLogger, cancellationToken);
    }

    /// <summary>
    /// Start (In Progress; sets the start time), On Hold, Completed (needs output; sets the end time, can carry the
    /// final quantities; also straight from Planned once there is output), Cancelled, back to Planned (from In Progress /
    /// On Hold while nothing is recorded), or reopen a completed run (In Progress). At Risk sets the run's at-risk flag
    /// (the stored status is kept); any other status clears it. 409 for any other move.
    /// </summary>
    private static async Task<IResult> UpdateStatusAsync(
        string id,
        UpdateProductionStatusRequest request,
        IProductionRecordRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var target = ProductionStatuses.Normalize(request.Status);
        if (target is null)
        {
            return Invalid("Status", $"Status must be one of: {string.Join(", ", ProductionStatuses.All)}.");
        }

        var (record, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (record is null)
        {
            return error!;
        }

        var current = ProductionMath.StoredStatus(record);
        var by = UserOf(currentUser, request.UserName);

        if (target == ProductionStatuses.AtRisk)
        {
            if (current == ProductionStatuses.Cancelled)
            {
                return Results.Conflict(new { message = $"{record.ProductionNo} is cancelled and cannot be flagged At Risk." });
            }

            record.AtRiskFlag = true;
            record.Remarks = Clean(request.Remarks) ?? record.Remarks;
            Note(record, by, $"Flagged At Risk{(Clean(request.Remarks) is { } why ? $": {why}" : string.Empty)}.");
            return await SaveAsync(record, currentUser, request.UserName, repository, eventLogger, cancellationToken);
        }

        var hadFlag = record.AtRiskFlag;
        record.AtRiskFlag = false;

        if (current == target)
        {
            if (!hadFlag) return Results.Ok(ProductionResponse.From(record, DateTime.UtcNow));
            Note(record, by, "At Risk flag cleared.");
            return await SaveAsync(record, currentUser, request.UserName, repository, eventLogger, cancellationToken);
        }

        var moves = ProductionStatuses.CanMove(current, target)
            || (current == ProductionStatuses.Planned && target == ProductionStatuses.Completed && (request.ActualQty ?? record.ActualQty) > 0)
            || (current is ProductionStatuses.InProgress or ProductionStatuses.OnHold && target == ProductionStatuses.Planned
                && record.ActualQty <= 0 && (request.ActualQty ?? 0) <= 0);

        if (!moves)
        {
            return Results.Conflict(new { message = $"A run cannot move from {current} to {target}." });
        }

        var at = request.At ?? DateTime.UtcNow;

        if (request.ActualQty is { } actual)
        {
            record.ActualQty = actual;
        }

        if (request.RejectQty is { } reject)
        {
            record.RejectQty = reject;
        }

        switch (target)
        {
            case ProductionStatuses.Planned:
                record.StartedAt = null;
                record.EndedAt = null;
                break;

            case ProductionStatuses.InProgress:
                record.StartedAt ??= at;
                record.EndedAt = null;
                break;
            case ProductionStatuses.Completed:
                if (record.ActualQty <= 0)
                {
                    return Invalid("ActualQty", "Record the output before completing the run.");
                }

                record.StartedAt ??= at;
                record.EndedAt = at;
                break;
        }

        record.Status = target;
        record.Remarks = Clean(request.Remarks) ?? record.Remarks;
        Note(record, by, $"Status {current} → {target}{(Clean(request.Remarks) is { } note ? $": {note}" : string.Empty)}.");

        return await SaveAsync(record, currentUser, request.UserName, repository, eventLogger, cancellationToken);
    }

    /// <summary>Delete. Only Planned or Cancelled runs can be deleted (409 otherwise).</summary>
    private static async Task<IResult> DeleteAsync(string id, IProductionRecordRepository repository, ICurrentUserAccessor currentUser, IEventLogger eventLogger, CancellationToken cancellationToken)
    {
        var (record, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (record is null)
        {
            return error!;
        }

        if (!Deletable(record))
        {
            return Results.Conflict(new { message = $"{record.ProductionNo} is {ProductionMath.StoredStatus(record)}; only Planned or Cancelled runs can be deleted." });
        }

        if (!await repository.SoftDeleteAsync(record.Id, UserOf(currentUser), cancellationToken))
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(EntityName, record.Id, record.ProductionNo, EventAction.Deleted, cancellationToken);
        return Results.NoContent();
    }

    private static async Task<IResult> BulkDeleteAsync(BulkDeleteProductionRequest request, IProductionRecordRepository repository, ICurrentUserAccessor currentUser, CancellationToken cancellationToken)
    {
        if (request.Ids is null || request.Ids.Count == 0)
        {
            return Invalid("Ids", "Select at least one run.");
        }

        var selected = (await repository.GetAllForClientAsync(ClientOf(currentUser), null, cancellationToken)).Where(r => request.Ids.Contains(r.Id)).ToList();
        var deletable = selected.Where(Deletable).Select(r => r.Id).ToList();
        var deleted = await repository.SoftDeleteManyAsync(deletable, ClientOf(currentUser), UserOf(currentUser, request.UserName), cancellationToken);

        return Results.Ok(new { deleted, kept = selected.Where(r => !Deletable(r)).Select(r => r.ProductionNo) });
    }

    // ------------------------------------------------------------------ rejects, detail, attachments

    /// <summary>Log rejects with a reason: from good (actual unchanged, reject up) or newly produced rejects (actual and reject up).</summary>
    private static async Task<IResult> LogRejectsAsync(
        string id, ProductionRejectRequest request, IProductionRecordRepository repository, ICurrentUserAccessor currentUser, IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        if (request.Qty is not > 0) errors["Qty"] = ["Reject quantity must be more than 0."];
        if (Clean(request.Reason) is null) errors["Reason"] = ["A reject reason is required."];
        if (errors.Count > 0) return Results.ValidationProblem(errors);

        var (record, error) = await LoadAsync(id, repository, currentUser, cancellationToken);
        if (record is null) return error!;

        var status = ProductionMath.StoredStatus(record);
        if (status is ProductionStatuses.Cancelled)
        {
            return Results.Conflict(new { message = $"{record.ProductionNo} is cancelled." });
        }

        var qty = request.Qty!.Value;
        var fromGood = request.FromGood == true;
        var good = record.ActualQty - record.RejectQty;
        if (fromGood && qty > good + 1e-9)
        {
            return Results.Conflict(new { message = $"Only {good} good {record.Unit} on {record.ProductionNo}; {qty} cannot be moved to rejects." });
        }

        if (!fromGood) record.ActualQty += qty;
        record.RejectQty += qty;
        var by = UserOf(currentUser, request.UserName);
        record.RejectLog.Add(new ProductionRejectEntry { At = DateTime.UtcNow, Reason = Clean(request.Reason)!, Qty = qty, By = by, FromGood = fromGood });
        if (status == ProductionStatuses.Planned && record.ActualQty > 0)
        {
            record.Status = ProductionStatuses.InProgress;
            record.StartedAt ??= DateTime.UtcNow;
        }

        Note(record, by, $"{qty} {record.Unit} rejected ({Clean(request.Reason)}){(fromGood ? " from good output" : string.Empty)}.");
        return await SaveAsync(record, currentUser, request.UserName, repository, eventLogger, cancellationToken);
    }

    /// <summary>
    /// The run's detail tabs: daily trend (planned vs actual, cumulative), materials (planned vs used), resources (planned
    /// vs actual hours), cost, attachments and history.
    /// </summary>
    private static async Task<IResult> GetDetailAsync(
        string id, IProductionRecordRepository repository, IJobOrderRepository jobOrders, IWipStore<ProductionOutput> outputs,
        IWipStore<MaterialConsumption> consumptions, IWipStore<ResourceAllocation> allocations, IWipStore<JobCostSheet> sheets, ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var (record, error) = await LoadAsync(id, repository, currentUser, cancellationToken);
        if (record is null) return error!;

        var now = DateTime.UtcNow;
        var job = record.JobId is not null ? await ProgressLogEndpoints.FindJobOrderAsync(record.JobId, jobOrders, ClientOf(currentUser), cancellationToken) : null;
        var clientId = record.ClientId;

        // Trend: engine outputs for the job by day, cumulative, against a straight-line plan over the planned window.
        var runs = job is null ? [] : await outputs.FindAsync(outputs.Scope(clientId) & outputs.Filter.Eq(x => x.JobOrderId, job.Id), cancellationToken: cancellationToken);
        var byDay = runs.GroupBy(o => (o.EndTime ?? o.CreatedAt ?? now).Date).ToDictionary(g => g.Key, g => g.Sum(o => o.GoodQuantity + o.RejectQuantity));
        var firstDay = new[] { record.PlannedStart, record.StartedAt, byDay.Keys.Cast<DateTime?>().DefaultIfEmpty().Min() }.Where(d => d is not null).Select(d => d!.Value.Date).DefaultIfEmpty(now.Date).Min();
        var lastDay = new[] { record.PlannedEnd, record.EndedAt, byDay.Keys.Cast<DateTime?>().DefaultIfEmpty().Max(), ProductionMath.StoredStatus(record) == ProductionStatuses.InProgress ? now : null }
            .Where(d => d is not null).Select(d => d!.Value.Date).DefaultIfEmpty(firstDay).Max();
        if ((lastDay - firstDay).TotalDays > 90) firstDay = lastDay.AddDays(-90);
        var planStart = (record.PlannedStart ?? record.StartedAt ?? firstDay).Date;
        var planEnd = (record.PlannedEnd ?? lastDay).Date;
        var planDays = Math.Max(1, (planEnd - planStart).TotalDays + 1);
        var trend = new List<object>();
        double cumulative = 0;
        for (var day = firstDay; day <= lastDay; day = day.AddDays(1))
        {
            cumulative += byDay.GetValueOrDefault(day);
            var plannedSoFar = day < planStart ? 0 : Math.Min(record.PlannedQty, record.PlannedQty * ((day - planStart).TotalDays + 1) / planDays);
            // Output recorded on this screen without engine outputs: show it on the last day.
            // Days still ahead have no actual yet.
            var lastActualDay = runs.Count == 0 ? (record.EndedAt ?? record.UpdatedAt ?? now).Date : now.Date;
            double? actual = day > now.Date ? null : runs.Count == 0 ? (day >= lastActualDay ? record.ActualQty : 0) : cumulative;
            trend.Add(new { day = day.ToString("yyyy-MM-dd"), planned = Math.Round(plannedSoFar, 2), actual = actual is { } a ? Math.Round(a, 2) : (double?)null });
        }

        // Materials: job BOM x planned qty vs posted consumption on the job.
        var posted = job is null ? [] : await consumptions.FindAsync(consumptions.Scope(clientId) & consumptions.Filter.Eq(x => x.JobId, job.Id)
            & consumptions.Filter.Eq(x => x.Status, MaterialConsumptionStatuses.Posted), cancellationToken: cancellationToken);
        var usedLines = posted.SelectMany(p => p.Lines).ToList();
        static string Key(string? code, string? name) => (code ?? name ?? "?").Trim().ToUpperInvariant();
        var materialKeys = (job?.Materials.Select(m => Key(m.MaterialCode, m.MaterialName)) ?? []).Concat(usedLines.Select(l => Key(l.MaterialCode, l.MaterialName))).Distinct().ToList();
        var materials = materialKeys.Select(k =>
        {
            var plan = job?.Materials.FirstOrDefault(m => Key(m.MaterialCode, m.MaterialName) == k);
            var used = usedLines.Where(l => Key(l.MaterialCode, l.MaterialName) == k).ToList();
            return new
            {
                material = plan?.MaterialName ?? used.FirstOrDefault()?.MaterialName ?? k,
                code = plan?.MaterialCode ?? used.FirstOrDefault()?.MaterialCode,
                planned = Math.Round((plan?.Quantity ?? 0) * record.PlannedQty, 3),
                used = Math.Round(used.Sum(l => l.Quantity), 3),
                uom = plan?.Unit ?? used.FirstOrDefault()?.Uom
            };
        }).ToList();

        // Resources: allocations on the job, hours planned vs actual.
        var allocs = job is null ? [] : await allocations.FindAsync(allocations.Scope(clientId) & allocations.Filter.Eq(x => x.JobOrderId, job.Id)
            & allocations.Filter.Ne(x => x.Status, AllocationStatuses.Cancelled), cancellationToken: cancellationToken);
        static double? Hours(ResourceAllocation a) => a.ProductiveHours ?? (a.ActualStart is { } s && a.ActualEnd is { } e && e > s ? (e - s).TotalHours : null);
        var resources = allocs.GroupBy(a => a.ResourceName ?? a.ResourceMasterId).Select(g => new
        {
            resource = g.Key,
            kind = g.First().ResourceKind,
            planned = Math.Round(g.Sum(a => Math.Max(0, (a.PlannedEnd - a.PlannedStart).TotalHours) * a.AllocationPercent / 100), 2),
            actual = Math.Round(g.Sum(a => Hours(a) ?? 0), 2)
        }).ToList();

        // Cost: the job cost sheet when there is one, else posted material + allocated labour.
        var good = Math.Max(0, record.ActualQty - record.RejectQty);
        object cost;
        var sheet = job is null ? null : await sheets.FirstOrDefaultAsync(sheets.Scope(clientId) & sheets.Filter.Eq(x => x.JobOrderId, job.Id), cancellationToken: cancellationToken);
        if (sheet is not null && job is not null)
        {
            var calc = JobCostingEndpoints.Compute(sheet, job);
            double Part(string el) => calc.ElementCalcs.TryGetValue(el, out var c) ? Math.Round(c.Actual, 2) : 0;
            var total = Math.Round(calc.Total.Actual, 2);
            cost = new
            {
                source = "Job cost sheet", material = Part("Material"), labour = Part("Labour"), machine = Part("Machine"), overhead = Part("Overhead"),
                reworkScrap = Part("Rework & Scrap"), total, costPerUnit = good > 0 ? Math.Round(total / good, 2) : (double?)null, currency = sheet.Currency
            };
        }
        else
        {
            var material = Math.Round(posted.Sum(p => p.TotalCost), 2);
            var labour = Math.Round(allocs.Sum(a => (Hours(a) ?? 0) * (a.HourlyCost ?? 0)), 2);
            var total = Math.Round(material + labour, 2);
            cost = new
            {
                source = "Consumption & allocations", material, labour, machine = 0d, overhead = 0d, reworkScrap = 0d, total,
                costPerUnit = good > 0 ? Math.Round(total / good, 2) : (double?)null, currency = posted.FirstOrDefault()?.Currency ?? MaterialConsumptionDefaults.Currency
            };
        }

        return Results.Ok(new
        {
            record = ProductionResponse.From(record, now),
            trend,
            materials,
            resources,
            cost,
            rejects = record.RejectLog.OrderByDescending(r => r.At).Select(r => new { at = r.At, reason = r.Reason, qty = r.Qty, by = r.By, fromGood = r.FromGood }),
            attachments = record.Attachments.OrderByDescending(a => a.UploadedAt),
            history = HistoryOf(record)
        });
    }

    private static async Task<IResult> AddAttachmentAsync(
        string id, ProductionAttachmentRequest request, IProductionRecordRepository repository, ICurrentUserAccessor currentUser, IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var name = Clean(request.FileName) ?? Clean(request.Name);
        if (name is null) return Invalid("FileName", "File name is required.");

        var (record, error) = await LoadAsync(id, repository, currentUser, cancellationToken);
        if (record is null) return error!;

        var by = UserOf(currentUser);
        var file = new ProductionAttachment
        {
            Id = MongoDB.Bson.ObjectId.GenerateNewId().ToString(), FileName = name, Url = Clean(request.Url), Size = request.Size, Kind = Clean(request.Kind),
            UploadedBy = by, UploadedAt = DateTime.UtcNow
        };
        record.Attachments.Add(file);
        Note(record, by, $"Attachment {name} added.");
        var saved = await SaveAsync(record, currentUser, null, repository, eventLogger, cancellationToken);
        return saved is IStatusCodeHttpResult { StatusCode: 200 } ? Results.Created($"/api/production-records/{record.Id}/attachments/{file.Id}", file) : saved;
    }

    private static async Task<IResult> DeleteAttachmentAsync(
        string id, string attachmentId, IProductionRecordRepository repository, ICurrentUserAccessor currentUser, IEventLogger eventLogger, CancellationToken cancellationToken)
    {
        var (record, error) = await LoadAsync(id, repository, currentUser, cancellationToken);
        if (record is null) return error!;

        var file = record.Attachments.FirstOrDefault(a => a.Id == attachmentId || Same(a.FileName, attachmentId));
        if (file is null) return Results.NotFound(new { message = "Attachment not found." });

        record.Attachments.Remove(file);
        Note(record, UserOf(currentUser), $"Attachment {file.FileName} removed.");
        var saved = await SaveAsync(record, currentUser, null, repository, eventLogger, cancellationToken);
        return saved is IStatusCodeHttpResult { StatusCode: 200 } ? Results.NoContent() : saved;
    }

    private static void Note(ProductionRecord record, string? by, string text) =>
        record.History.Add(new ProductionHistoryEntry { At = DateTime.UtcNow, By = by, Text = text });

    /// <summary>The history, newest first; runs saved before the history existed get their created / updated stamps.</summary>
    private static IEnumerable<object> HistoryOf(ProductionRecord r)
    {
        var rows = r.History.Select(h => new { at = h.At, by = h.By, text = h.Text }).ToList();
        if (rows.Count == 0)
        {
            if (r.CreatedAt is { } c) rows.Add(new { at = c, by = r.CreatedBy, text = "Run created." });
            if (r.UpdatedAt is { } u) rows.Add(new { at = u, by = r.UpdatedBy, text = $"Last updated ({ProductionMath.StoredStatus(r)})." });
        }

        return rows.OrderByDescending(h => h.at);
    }

    // ------------------------------------------------------------------ helpers

    private static bool Deletable(ProductionRecord r) => ProductionMath.StoredStatus(r) is ProductionStatuses.Planned or ProductionStatuses.Cancelled;

    private static bool Visible(ProductionRecord r, ICurrentUserAccessor currentUser)
    {
        var clientId = ClientOf(currentUser);
        return !r.IsDeleted && (string.IsNullOrWhiteSpace(clientId) || r.ClientId == clientId);
    }

    private static Task<string> NextNoAsync(IProductionRecordRepository repository, string? clientId, CancellationToken cancellationToken) =>
        repository.NextNumberAsync(clientId, "production_no", $"{ProductionDefaults.Prefix}{DateTime.UtcNow.Year}-", 4, cancellationToken);

    private static IResult? Check(ProductionRecord r)
    {
        if (r.RejectQty > r.ActualQty)
        {
            return Invalid("RejectQty", "Reject Qty cannot be more than Actual Qty.");
        }

        if (r.StartedAt is { } s && r.EndedAt is { } e && e < s)
        {
            return Invalid("EndedAt", "The end cannot be before the start.");
        }

        if (r.PlannedStart is { } ps && r.PlannedEnd is { } pe && pe < ps)
        {
            return Invalid("PlannedEnd", "The planned end cannot be before the planned start.");
        }

        return null;
    }

    private static async Task<IResult> SaveAsync(
        ProductionRecord record, ICurrentUserAccessor currentUser, string? userName, IProductionRecordRepository repository, IEventLogger eventLogger, CancellationToken cancellationToken)
    {
        if (Check(record) is { } invalid)
        {
            return invalid;
        }

        record.UpdatedBy = UserOf(currentUser, userName);
        record.UpdatedAt = DateTime.UtcNow;

        if (!await repository.UpdateAsync(record.Id, record, cancellationToken))
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(EntityName, record.Id, record.ProductionNo, EventAction.Updated, cancellationToken);
        return Results.Ok(ProductionResponse.From(record, DateTime.UtcNow));
    }

    private static async Task<(ProductionRecord? Record, IResult? Error)> LoadAsync(string id, IProductionRecordRepository repository, ICurrentUserAccessor currentUser, CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return (null, Results.BadRequest(new { message = "Invalid production run id." }));
        }

        var record = await repository.GetByIdAsync(id, cancellationToken);
        return record is null || !Visible(record, currentUser) ? (null, Results.NotFound()) : (record, null);
    }

    private static async Task<List<ProductionResponse>> QueryAsync(
        IProductionRecordRepository repository,
        ICurrentUserAccessor currentUser,
        string? search,
        string? period,
        DateTime? from,
        DateTime? to,
        string? process,
        string? product,
        string? line,
        string? status,
        string? jobOrderId,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var window = Window(period, from, to, now);
        var statusFilter = ProductionStatuses.Normalize(status);

        IEnumerable<ProductionRecord> records = (await repository.GetAllForClientAsync(ClientOf(currentUser), null, cancellationToken))
            .Where(r => InWindow(r.StartedAt ?? r.PlannedStart ?? r.CreatedAt, window));

        if (!string.IsNullOrWhiteSpace(process))
        {
            records = records.Where(r => Same(r.Process, process));
        }

        if (!string.IsNullOrWhiteSpace(product))
        {
            records = records.Where(r => Same(r.Product, product));
        }

        if (!string.IsNullOrWhiteSpace(line))
        {
            records = records.Where(r => Same(r.Line, line));
        }

        if (!string.IsNullOrWhiteSpace(jobOrderId))
        {
            records = records.Where(r => r.JobId == jobOrderId.Trim() || Same(r.JobOrderNo, jobOrderId));
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var text = search.Trim();
            records = records.Where(r => Has(r.ProductionNo, text) || Has(r.JobOrderNo, text) || Has(r.JobName, text)
                || Has(r.Product, text) || Has(r.BatchNo, text) || Has(r.Line, text) || Has(r.Process, text));
        }

        var rows = records.Select(r => ProductionResponse.From(r, now));

        if (statusFilter is not null)
        {
            // At Risk is shown in place of In Progress / Completed, so those filters leave at-risk runs out.
            rows = rows.Where(r => r.Status == statusFilter);
        }

        return rows.ToList();
    }

    private static List<ProductionResponse> Sort(List<ProductionResponse> rows, string? sortBy, string? sortDir)
    {
        var text = StringComparer.OrdinalIgnoreCase;
        var key = sortBy?.Trim().ToLowerInvariant();
        var desc = string.IsNullOrWhiteSpace(sortDir) ? key is null or "productionno" : IsDescending(sortDir);

        var ordered = key switch
        {
            "joborderno" or "joborder" => Order(rows, r => r.JobOrderNo, text, desc),
            "product" => Order(rows, r => r.Product, text, desc),
            "process" => Order(rows, r => r.Process, text, desc),
            "line" => Order(rows, r => r.Line, text, desc),
            "plannedqty" => Order(rows, r => r.PlannedQty, Comparer<double>.Default, desc),
            "actualqty" => Order(rows, r => r.ActualQty, Comparer<double>.Default, desc),
            "yield" => Order(rows, r => r.Yield ?? -1, Comparer<double>.Default, desc),
            "rejectqty" => Order(rows, r => r.RejectQty, Comparer<double>.Default, desc),
            "oee" => Order(rows, r => r.Oee ?? -1, Comparer<double>.Default, desc),
            "status" => Order(rows, r => r.Status, text, desc),
            "startedat" or "start" => Order(rows, r => r.StartedAt ?? r.PlannedStart, Comparer<DateTime?>.Default, desc),
            _ => Order(rows, r => r.ProductionNo, text, desc)
        };

        return ordered.ThenByDescending(r => r.ProductionNo, text).ToList();
    }
}
