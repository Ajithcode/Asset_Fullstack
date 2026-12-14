using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Repository.Repositories;
using A360.Security;
using A360.Wip.Api.Contracts;
using A360.Wip.Domain.Entities;
using A360.Wip.Repository.Repositories;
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
        int pageSize = 10)
    {
        (page, pageSize) = Paging(page, pageSize);
        var rows = Sort(await QueryAsync(repository, currentUser, search, period, from, to, process, product, line, status, jobOrderId, cancellationToken), sortBy, sortDir);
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
            rows.LongCount(r => r.QualityRisk)));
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

        return await SaveAsync(record, currentUser, request.UserName, repository, eventLogger, cancellationToken);
    }

    /// <summary>
    /// Start (In Progress; sets the start time), On Hold, Completed (needs output; sets the end time, can carry the
    /// final quantities), Cancelled, or reopen a completed run (In Progress). 409 for any other move.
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

        if (target is null || !ProductionStatuses.Stored.Contains(target))
        {
            return Invalid("Status", $"Status must be one of: {string.Join(", ", ProductionStatuses.Stored)}.");
        }

        var (record, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (record is null)
        {
            return error!;
        }

        var current = ProductionMath.StoredStatus(record);

        if (current == target)
        {
            return Results.Ok(ProductionResponse.From(record, DateTime.UtcNow));
        }

        if (!ProductionStatuses.CanMove(current, target))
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
