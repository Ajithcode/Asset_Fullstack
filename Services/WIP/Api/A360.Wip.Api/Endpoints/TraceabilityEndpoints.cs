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
/// Traceability API of the WIP / Operations module: batch / lot traces, their lineage and exceptions.
/// Traces are scoped to the signed-in user's client. A batch / lot number belongs to one trace.
/// </summary>
public static class TraceabilityEndpoints
{
    private const string EntityName = "TraceRecord";
    private const int MaxDepth = 10;

    public static RouteGroupBuilder MapTraceabilityEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/trace-records")
            .WithTags("TraceRecords");

        group.MapGet("", GetTracesAsync).WithName("GetTraceRecords");
        group.MapGet("/summary", GetSummaryAsync).WithName("GetTraceRecordSummary");
        group.MapGet("/filter-options", GetFilterOptionsAsync).WithName("GetTraceRecordFilterOptions");
        group.MapGet("/next-id", GetNextIdAsync).WithName("GetNextTraceRecordId");
        group.MapGet("/export", ExportAsync).WithName("ExportTraceRecords");
        group.MapGet("/batch/{batchNo}", GetByBatchAsync).WithName("GetTraceRecordByBatch");
        group.MapGet("/{id}", GetByIdAsync).WithName("GetTraceRecordById");
        group.MapGet("/{id}/lineage", GetLineageAsync).WithName("GetTraceRecordLineage");

        group.MapPost("", CreateAsync).WithName("CreateTraceRecord");
        group.MapPut("/{id}", UpdateAsync).WithName("UpdateTraceRecord");
        group.MapPost("/{id}/events", AddEventAsync).WithName("AddTraceRecordEvent");
        group.MapPost("/{id}/exceptions", RaiseExceptionAsync).WithName("RaiseTraceRecordException");
        group.MapPost("/{id}/exceptions/{sequence:int}/resolve", ResolveExceptionAsync).WithName("ResolveTraceRecordException");
        group.MapPost("/{id}/duplicate", DuplicateAsync).WithName("DuplicateTraceRecord");
        group.MapDelete("/{id}", DeleteAsync).WithName("DeleteTraceRecord");
        group.MapPost("/bulk-delete", BulkDeleteAsync).WithName("BulkDeleteTraceRecords");
        group.MapPost("/{id}/quality-checks", AddQualityCheckAsync).WithName("AddTraceQualityCheck");
        group.MapPost("/{id}/documents", AddDocumentAsync).WithName("AddTraceDocument");
        group.MapDelete("/{id}/documents/{documentId}", DeleteDocumentAsync).WithName("DeleteTraceDocument");
        group.MapPatch("/{id}/status", SetStatusAsync).WithName("SetTraceRecordStatus");
        group.MapPost("/{id}/dispatches", AddDispatchAsync).WithName("AddTraceDispatch");

        return group;
    }

    // ------------------------------------------------------------------ queries

    /// <summary>
    /// The grid. traceType, product, batchNo, status (Complete / Partial / Exception), jobOrderId, and a date range on
    /// Created On: period (last30Days, thisMonth, …) or from / to. sortBy: traceId (default, newest first), batchNo,
    /// product, jobOrderNo, process, quantity, status, createdAt.
    /// </summary>
    private static async Task<IResult> GetTracesAsync(
        ITraceRecordRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken,
        string? search = null,
        string? traceType = null,
        string? product = null,
        string? batchNo = null,
        string? status = null,
        string? jobOrderId = null,
        string? period = null,
        DateTime? from = null,
        DateTime? to = null,
        string? sortBy = null,
        string? sortDir = null,
        int page = 1,
        int pageSize = 10)
    {
        (page, pageSize) = Paging(page, pageSize);
        var rows = Sort(await QueryAsync(repository, currentUser, search, traceType, product, batchNo, status, jobOrderId, period, from, to, cancellationToken), sortBy, sortDir);
        return Results.Ok(new TracePageResponse(PageOf(rows, page, pageSize), rows.Count, page, pageSize));
    }

    /// <summary>The cards; every filter but status applies.</summary>
    private static async Task<IResult> GetSummaryAsync(
        ITraceRecordRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken,
        string? search = null,
        string? traceType = null,
        string? product = null,
        string? batchNo = null,
        string? jobOrderId = null,
        string? period = null,
        DateTime? from = null,
        DateTime? to = null)
    {
        var rows = await QueryAsync(repository, currentUser, search, traceType, product, batchNo, null, jobOrderId, period, from, to, cancellationToken);
        var complete = rows.LongCount(r => r.TraceabilityStatus == TraceStatuses.Complete);

        return Results.Ok(new TraceSummaryResponse(
            rows.Count,
            complete,
            rows.Count == 0 ? null : Math.Round(100.0 * complete / rows.Count, 1),
            rows.LongCount(r => r.TraceabilityStatus == TraceStatuses.Partial),
            rows.LongCount(r => r.TraceabilityStatus == TraceStatuses.Exception),
            rows.Count == 0 ? null : Math.Round(rows.Average(r => r.LineageCapture), 1)));
    }

    private static async Task<IResult> GetFilterOptionsAsync(
        ITraceRecordRepository repository,
        IJobOrderRepository jobOrders,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var clientId = ClientOf(currentUser);
        var traces = await repository.GetAllForClientAsync(clientId, null, cancellationToken);
        var (orders, _) = await jobOrders.SearchAsync(new JobOrderQuery(clientId, null, null, null, null, null, null, null, null, null), 1, 200, cancellationToken);

        return Results.Ok(new
        {
            TraceTypes = TraceDefaults.Types,
            DefaultType = TraceDefaults.DefaultType,
            Products = Merge([], traces.Select(t => t.Product)),
            Batches = traces.Select(t => t.BatchNo).Order(StringComparer.OrdinalIgnoreCase),
            Processes = Merge(ProductionDefaults.Processes, traces.Select(t => t.Process)),
            DefaultProcess = TraceDefaults.DefaultProcess,
            Statuses = TraceStatuses.All,
            QualityResults = TraceDefaults.QualityResults,
            Checkpoints = TraceDefaults.Checkpoints,
            QualityChecks = Merge(TraceDefaults.QualityCheckNames, traces.SelectMany(t => t.QualityChecks.Select(c => c.Name))),
            DocumentTypes = Merge(TraceDefaults.DocumentTypes, traces.SelectMany(t => t.Documents.Select(d => d.Type))),
            CoverageParts = new[] { "materials", "process", "quality", "output", "documents" },
            Periods = new[] { "last7Days", "last30Days", "last90Days", "thisMonth", "lastMonth" },
            JobOrders = orders.Select(o => new { o.Id, o.JobOrderNo, o.JobName, Label = $"{o.JobOrderNo} – {o.JobName}", o.Status })
        });
    }

    private static async Task<IResult> GetNextIdAsync(ITraceRecordRepository repository, ICurrentUserAccessor currentUser, CancellationToken cancellationToken) =>
        Results.Ok(new { TraceId = await NextIdAsync(repository, ClientOf(currentUser), cancellationToken) });

    private static async Task<IResult> ExportAsync(
        ITraceRecordRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken,
        string? search = null,
        string? traceType = null,
        string? product = null,
        string? batchNo = null,
        string? status = null,
        string? jobOrderId = null,
        string? period = null,
        DateTime? from = null,
        DateTime? to = null,
        string? sortBy = null,
        string? sortDir = null)
    {
        var rows = Sort(await QueryAsync(repository, currentUser, search, traceType, product, batchNo, status, jobOrderId, period, from, to, cancellationToken), sortBy, sortDir);

        return CsvFile(
            "traceability",
            "Trace ID,Trace Type,Batch / Lot No.,Product / Output,Job Order,Process,Quantity,Unit,Input Lots,Serials,Quality,Lineage Capture (%),Traceability Status,Created On",
            rows.Select(r => new[]
            {
                Csv(r.TraceId), Csv(r.TraceType), Csv(r.BatchNo), Csv(r.Product), Csv(r.JobOrderNo), Csv(r.Process), Num(r.Quantity), Csv(r.Unit),
                Csv(string.Join("; ", r.Inputs.Select(i => $"{i.MaterialName} {i.LotNo}".Trim()))), r.SerialNumbers.Count.ToString(),
                Csv(r.QualityResult), Num(r.LineageCapture, "0.#"), Csv(r.TraceabilityStatus), Date(r.CreatedAt)
            }));
    }

    private static async Task<IResult> GetByBatchAsync(string batchNo, ITraceRecordRepository repository, ICurrentUserAccessor currentUser, CancellationToken cancellationToken)
    {
        var trace = (await repository.GetAllForClientAsync(ClientOf(currentUser), null, cancellationToken)).FirstOrDefault(t => Same(t.BatchNo, batchNo));
        return trace is null ? Results.NotFound() : Results.Ok(TraceResponse.From(trace));
    }

    private static async Task<IResult> GetByIdAsync(string id, ITraceRecordRepository repository, ICurrentUserAccessor currentUser, IEventLogger eventLogger, CancellationToken cancellationToken)
    {
        var (trace, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (trace is null)
        {
            return error!;
        }

        await eventLogger.LogAsync(EntityName, trace.Id, trace.TraceId, EventAction.Viewed, cancellationToken);
        return Results.Ok(TraceResponse.From(trace));
    }

    /// <summary>
    /// The genealogy (the lineage icon): Backward = the lots this batch was made from, each followed through its own
    /// trace (by the input's source trace, else a trace whose batch no. is the input's lot no.); Forward = the batches
    /// that used this batch as an input. Up to 10 levels; a lot seen twice on a path is not followed again.
    /// </summary>
    private static async Task<IResult> GetLineageAsync(string id, ITraceRecordRepository repository, ICurrentUserAccessor currentUser, CancellationToken cancellationToken)
    {
        var (trace, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (trace is null)
        {
            return error!;
        }

        var all = await repository.GetAllForClientAsync(trace.ClientId, null, cancellationToken);
        var byId = all.ToDictionary(t => t.Id);
        var byBatch = all.GroupBy(t => t.BatchNo.Trim(), StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        TraceRecord? SourceOf(TraceInput input) =>
            input.SourceTraceId is { } sid && byId.TryGetValue(sid, out var s) ? s
            : input.LotNo is { } lot && byBatch.TryGetValue(lot.Trim(), out var b) ? b
            : null;

        LineageNode Backward(TraceRecord t, HashSet<string> path, int depth)
        {
            var children = depth >= MaxDepth ? [] : t.Inputs.Select(input =>
            {
                var source = SourceOf(input);

                return source is not null && path.Add(source.Id)
                    ? Backward(source, [.. path], depth + 1) with { Detail = InputDetail(input, source) }
                    : new LineageNode(source?.TraceId, source?.Id, input.LotNo ?? input.MaterialName, input.MaterialName, input.Quantity, source is null ? null : TraceDefaults.StatusOf(source), [],
                        InputDetail(input, source));
            }).ToList();

            return new LineageNode(t.TraceId, t.Id, t.BatchNo, t.Product, t.Quantity, TraceDefaults.StatusOf(t), children, ProducedDetail(t));
        }

        LineageNode Forward(TraceRecord t, HashSet<string> path, int depth)
        {
            var users = depth >= MaxDepth ? [] : all
                .Where(u => u.Inputs.Any(i => SourceOf(i)?.Id == t.Id))
                .Where(u => path.Add(u.Id))
                .Select(u =>
                {
                    var used = u.Inputs.Where(i => SourceOf(i)?.Id == t.Id).ToList();
                    return Forward(u, [.. path], depth + 1) with
                    {
                        Detail = $"Used {used.Sum(i => i.Quantity).ToString("#,0.##", System.Globalization.CultureInfo.InvariantCulture)} {used.FirstOrDefault()?.Uom ?? t.Unit} in {u.Product}"
                    };
                })
                .ToList();

            // Dispatches (shipments, use outside WIP) end the forward chain.
            users.AddRange(t.Dispatches.OrderBy(d => d.At).Select(d => new LineageNode(null, null, d.Ref, d.Name, d.Qty, "Dispatched", [],
                $"Dispatched {d.Qty.ToString("#,0.##", System.Globalization.CultureInfo.InvariantCulture)} {t.Unit} on {d.At:dd-MMM-yyyy}")));

            return new LineageNode(t.TraceId, t.Id, t.BatchNo, t.Product, t.Quantity, TraceDefaults.StatusOf(t), users, ProducedDetail(t));
        }

        return Results.Ok(new
        {
            Trace = TraceResponse.From(trace),
            Backward = Backward(trace, [trace.Id], 0),
            Forward = Forward(trace, [trace.Id], 0)
        });
    }

    // ------------------------------------------------------------------ commands

    /// <summary>New Trace. The job order fills in its number and name; the batch / lot no. must be new.</summary>
    private static async Task<IResult> CreateAsync(
        SaveTraceRequest request,
        ITraceRecordRepository repository,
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

        if (await repository.ValueExistsAsync(clientId, "batch_no", request.BatchNo!, null, cancellationToken))
        {
            return BatchTaken(request.BatchNo!);
        }

        var trace = new TraceRecord
        {
            TraceId = await NextIdAsync(repository, clientId, cancellationToken),
            Process = TraceDefaults.DefaultProcess,
            ClientId = clientId,
            TenantId = user?.TenantId,
            CreatedBy = user?.UserName ?? request.UserName,
            CreatedAt = DateTime.UtcNow,
            IsDeleted = false
        };

        LinkJob(trace, job);
        request.ApplyTo(trace, user?.UserName ?? request.UserName);
        trace.Location ??= job.LocationName;

        trace = await repository.CreateAsync(trace, cancellationToken);

        await eventLogger.LogAsync(EntityName, trace.Id, trace.TraceId, EventAction.Created, cancellationToken);
        return Results.Created($"/api/trace-records/{trace.Id}", TraceResponse.From(trace));
    }

    /// <summary>Edit. A field left null keeps its value; lists sent replace the current ones.</summary>
    private static async Task<IResult> UpdateAsync(
        string id,
        SaveTraceRequest request,
        ITraceRecordRepository repository,
        IJobOrderRepository jobOrders,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var (trace, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (trace is null)
        {
            return error!;
        }

        var errors = request.Validate(isCreate: false);

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        if (Clean(request.BatchNo) is { } batch && !Same(batch, trace.BatchNo)
            && await repository.ValueExistsAsync(trace.ClientId, "batch_no", batch, trace.Id, cancellationToken))
        {
            return BatchTaken(batch);
        }

        if (request.RequestedJob is { } jobRef && jobRef != trace.JobId && !Same(jobRef, trace.JobOrderNo))
        {
            var job = await ProgressLogEndpoints.FindJobOrderAsync(jobRef, jobOrders, trace.ClientId, cancellationToken);

            if (job is null)
            {
                return Invalid("JobOrderId", $"Job Order '{jobRef}' not found.");
            }

            LinkJob(trace, job);
        }

        if (request.Inputs?.Any(i => i.SourceTraceId == trace.Id) == true)
        {
            return Invalid("Inputs", "A batch cannot be an input of itself.");
        }

        request.ApplyTo(trace, UserOf(currentUser, request.UserName));
        return await SaveAsync(trace, currentUser, request.UserName, repository, eventLogger, cancellationToken);
    }

    /// <summary>Adds a process event (e.g. Inspection, Packed, Dispatched) to the lineage.</summary>
    private static async Task<IResult> AddEventAsync(string id, TraceEventRequest request, ITraceRecordRepository repository, ICurrentUserAccessor currentUser, IEventLogger eventLogger, CancellationToken cancellationToken)
    {
        if (Clean(request.Step) is null)
        {
            return Invalid("Step", "Step is required.");
        }

        var (trace, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (trace is null)
        {
            return error!;
        }

        trace.Events.Add(request.ToEvent(UserOf(currentUser)));
        trace.Events = trace.Events.OrderBy(e => e.At).ToList();
        SaveTraceRequest.Renumber(trace.Events);

        return await SaveAsync(trace, currentUser, null, repository, eventLogger, cancellationToken);
    }

    /// <summary>Raises an exception (e.g. unknown input lot, label mismatch); the trace shows Exception until it is resolved.</summary>
    private static async Task<IResult> RaiseExceptionAsync(string id, RaiseTraceExceptionRequest request, ITraceRecordRepository repository, ICurrentUserAccessor currentUser, IEventLogger eventLogger, CancellationToken cancellationToken)
    {
        if (Clean(request.Description) is not { } description)
        {
            return Invalid("Description", "Describe the exception.");
        }

        var (trace, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (trace is null)
        {
            return error!;
        }

        trace.Exceptions.Add(new TraceException
        {
            Sequence = trace.Exceptions.Count == 0 ? 1 : trace.Exceptions.Max(e => e.Sequence) + 1,
            Description = description,
            RaisedBy = UserOf(currentUser, request.UserName),
            RaisedAt = DateTime.UtcNow
        });

        return await SaveAsync(trace, currentUser, request.UserName, repository, eventLogger, cancellationToken);
    }

    private static async Task<IResult> ResolveExceptionAsync(string id, int sequence, ResolveTraceExceptionRequest request, ITraceRecordRepository repository, ICurrentUserAccessor currentUser, IEventLogger eventLogger, CancellationToken cancellationToken)
    {
        if (Clean(request.Resolution) is not { } resolution)
        {
            return Invalid("Resolution", "Say how it was resolved.");
        }

        var (trace, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (trace is null)
        {
            return error!;
        }

        var exception = trace.Exceptions.FirstOrDefault(e => e.Sequence == sequence);

        if (exception is null)
        {
            return Results.NotFound();
        }

        if (exception.ResolvedAt is not null)
        {
            return Results.Conflict(new { message = "That exception is already resolved." });
        }

        exception.Resolution = resolution;
        exception.ResolvedAt = DateTime.UtcNow;
        exception.ResolvedBy = UserOf(currentUser, request.UserName);

        // An Exception set from the status menu ends with the last open exception.
        if (trace.StatusOverride == TraceStatuses.Exception && trace.Exceptions.All(e => e.ResolvedAt is not null))
        {
            trace.StatusOverride = null;
            trace.StatusOverrideReason = null;
        }

        return await SaveAsync(trace, currentUser, request.UserName, repository, eventLogger, cancellationToken);
    }

    /// <summary>
    /// Copy: a new trace for another batch / lot no. with the same product, job, process, equipment and input materials
    /// (lot numbers cleared). Without a batch no. the source's gets the next free suffix (BATCH-0148 → BATCH-0148-01).
    /// </summary>
    private static async Task<IResult> DuplicateAsync(string id, ITraceRecordRepository repository, ICurrentUserAccessor currentUser, IEventLogger eventLogger, CancellationToken cancellationToken,
        DuplicateTraceRequest? request = null)
    {
        request ??= new DuplicateTraceRequest();
        var (source, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (source is null)
        {
            return error!;
        }

        string batch;
        if (Clean(request.BatchNo) is { } given)
        {
            batch = given;
            if (await repository.ValueExistsAsync(source.ClientId, "batch_no", batch, null, cancellationToken))
            {
                return BatchTaken(batch);
            }
        }
        else
        {
            string? free = null;
            for (var n = 1; n <= 999 && free is null; n++)
            {
                var candidate = $"{source.BatchNo.Trim()}-{n:00}";
                if (!await repository.ValueExistsAsync(source.ClientId, "batch_no", candidate, null, cancellationToken)) free = candidate;
            }

            if (free is null) return Results.Conflict(new { message = $"No free batch suffix left for {source.BatchNo}; give the new batch / lot no." });
            batch = free;
        }

        var copy = new TraceRecord
        {
            TraceId = await NextIdAsync(repository, source.ClientId, cancellationToken),
            TraceType = source.TraceType,
            BatchNo = batch,
            Product = source.Product,
            JobId = source.JobId,
            JobOrderNo = source.JobOrderNo,
            JobName = source.JobName,
            Process = source.Process,
            Quantity = source.Quantity,
            Unit = source.Unit,
            Equipment = source.Equipment,
            Operator = source.Operator,
            Location = source.Location,
            Inputs = source.Inputs.Select(i => new TraceInput { Sequence = i.Sequence, MaterialCode = i.MaterialCode, MaterialName = i.MaterialName, Uom = i.Uom, Supplier = i.Supplier }).ToList(),
            ClientId = source.ClientId,
            TenantId = source.TenantId,
            CreatedBy = UserOf(currentUser, request.UserName),
            CreatedAt = DateTime.UtcNow,
            IsDeleted = false
        };

        copy = await repository.CreateAsync(copy, cancellationToken);

        await eventLogger.LogAsync(EntityName, copy.Id, copy.TraceId, EventAction.Created, cancellationToken);
        return Results.Created($"/api/trace-records/{copy.Id}", TraceResponse.From(copy));
    }

    /// <summary>Delete. Refused (409) while another trace uses this batch as an input.</summary>
    private static async Task<IResult> DeleteAsync(string id, ITraceRecordRepository repository, ICurrentUserAccessor currentUser, IEventLogger eventLogger, CancellationToken cancellationToken)
    {
        var (trace, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (trace is null)
        {
            return error!;
        }

        var all = await repository.GetAllForClientAsync(trace.ClientId, null, cancellationToken);

        if (UsedBy(all, trace, new HashSet<string>()) is { } user)
        {
            return Results.Conflict(new { message = $"{trace.BatchNo} is an input of {user.BatchNo} ({user.TraceId})." });
        }

        if (!await repository.SoftDeleteAsync(trace.Id, UserOf(currentUser), cancellationToken))
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(EntityName, trace.Id, trace.TraceId, EventAction.Deleted, cancellationToken);
        return Results.NoContent();
    }

    /// <summary>Deletes the selected traces no remaining trace uses as an input; returns the count and the trace ids kept.</summary>
    private static async Task<IResult> BulkDeleteAsync(BulkDeleteTracesRequest request, ITraceRecordRepository repository, ICurrentUserAccessor currentUser, CancellationToken cancellationToken)
    {
        if (request.Ids is null || request.Ids.Count == 0)
        {
            return Invalid("Ids", "Select at least one trace.");
        }

        var all = await repository.GetAllForClientAsync(ClientOf(currentUser), null, cancellationToken);
        var selected = all.Where(t => request.Ids.Contains(t.Id)).ToList();
        var deleting = selected.Select(t => t.Id).ToHashSet();

        bool changed;
        do
        {
            changed = false;

            foreach (var trace in selected.Where(t => deleting.Contains(t.Id)))
            {
                if (UsedBy(all, trace, deleting) is not null)
                {
                    deleting.Remove(trace.Id);
                    changed = true;
                }
            }
        }
        while (changed);

        var deleted = await repository.SoftDeleteManyAsync(deleting, ClientOf(currentUser), UserOf(currentUser, request.UserName), cancellationToken);
        return Results.Ok(new { deleted, kept = selected.Where(t => !deleting.Contains(t.Id)).Select(t => t.TraceId) });
    }

    // ------------------------------------------------------------------ quality checks, documents, status menu, dispatches

    /// <summary>Record a quality check; the trace's quality result becomes Fail if any check failed, Pass if all passed, else Pending.</summary>
    private static async Task<IResult> AddQualityCheckAsync(string id, TraceQualityCheckRequest request, ITraceRecordRepository repository, ICurrentUserAccessor currentUser,
        IEventLogger eventLogger, CancellationToken cancellationToken)
    {
        if (Clean(request.Name) is not { } name) return Invalid("Name", "Name the check.");
        var result = TraceDefaults.NormalizeQuality(request.Result ?? "Pending");
        if (result is null) return Invalid("Result", "Result must be Pass, Fail or Pending.");

        var (trace, error) = await LoadAsync(id, repository, currentUser, cancellationToken);
        if (trace is null) return error!;

        var by = Clean(request.By) ?? UserOf(currentUser, request.UserName);
        // Re-checking the same check replaces its result.
        var existing = trace.QualityChecks.FirstOrDefault(c => Same(c.Name, name));
        if (existing is null)
        {
            existing = new TraceQualityCheck { Sequence = trace.QualityChecks.Count == 0 ? 1 : trace.QualityChecks.Max(c => c.Sequence) + 1, Name = name };
            trace.QualityChecks.Add(existing);
        }

        existing.Result = result;
        existing.At = request.At ?? DateTime.UtcNow;
        existing.By = by;
        existing.Remarks = Clean(request.Remarks);
        trace.QualityResult = TraceDefaults.QualityOf(trace.QualityChecks);

        return await SaveAsync(trace, currentUser, request.UserName, repository, eventLogger, cancellationToken);
    }

    private static async Task<IResult> AddDocumentAsync(string id, TraceDocumentRequest request, ITraceRecordRepository repository, ICurrentUserAccessor currentUser,
        IEventLogger eventLogger, CancellationToken cancellationToken)
    {
        if ((Clean(request.Name) ?? Clean(request.FileName)) is not { } name) return Invalid("Name", "Document name is required.");

        var (trace, error) = await LoadAsync(id, repository, currentUser, cancellationToken);
        if (trace is null) return error!;

        trace.Documents.Add(new TraceDocument
        {
            Id = MongoDB.Bson.ObjectId.GenerateNewId().ToString(), Name = name, Url = Clean(request.Url),
            Type = TraceDefaults.DocumentTypes.FirstOrDefault(t => Same(t, request.Type)) ?? Clean(request.Type) ?? "Other", Size = request.Size,
            UploadedBy = UserOf(currentUser), UploadedAt = DateTime.UtcNow
        });

        return await SaveAsync(trace, currentUser, null, repository, eventLogger, cancellationToken);
    }

    private static async Task<IResult> DeleteDocumentAsync(string id, string documentId, ITraceRecordRepository repository, ICurrentUserAccessor currentUser,
        IEventLogger eventLogger, CancellationToken cancellationToken)
    {
        var (trace, error) = await LoadAsync(id, repository, currentUser, cancellationToken);
        if (trace is null) return error!;

        var doc = trace.Documents.FirstOrDefault(d => d.Id == documentId || Same(d.Name, documentId));
        if (doc is null) return Results.NotFound(new { message = "Document not found." });

        trace.Documents.Remove(doc);
        return await SaveAsync(trace, currentUser, null, repository, eventLogger, cancellationToken);
    }

    /// <summary>
    /// Status menu: Complete / Partial / Exception kept as an override of the worked-out status (Auto or empty clears it).
    /// Exception also raises an exception with the reason; resolving the last open exception clears that override.
    /// </summary>
    private static async Task<IResult> SetStatusAsync(string id, TraceStatusRequest request, ITraceRecordRepository repository, ICurrentUserAccessor currentUser,
        IEventLogger eventLogger, CancellationToken cancellationToken)
    {
        var clear = Clean(request.Status) is null || Same(request.Status, "Auto");
        var status = clear ? null : TraceStatuses.All.FirstOrDefault(s => Same(s, request.Status));
        if (!clear && status is null) return Invalid("Status", $"Status must be one of: {string.Join(", ", TraceStatuses.All)} (or Auto to clear).");
        if (status == TraceStatuses.Exception && Clean(request.Reason) is null) return Invalid("Reason", "Give the reason for the exception.");

        var (trace, error) = await LoadAsync(id, repository, currentUser, cancellationToken);
        if (trace is null) return error!;

        var by = UserOf(currentUser, request.UserName);
        trace.StatusOverride = status;
        trace.StatusOverrideReason = status is null ? null : Clean(request.Reason);
        trace.StatusOverrideBy = status is null ? null : by;
        trace.StatusOverrideAt = status is null ? null : DateTime.UtcNow;

        if (status == TraceStatuses.Exception)
        {
            trace.Exceptions.Add(new TraceException
            {
                Sequence = trace.Exceptions.Count == 0 ? 1 : trace.Exceptions.Max(e => e.Sequence) + 1,
                Description = Clean(request.Reason)!,
                RaisedBy = by,
                RaisedAt = DateTime.UtcNow
            });
        }

        return await SaveAsync(trace, currentUser, request.UserName, repository, eventLogger, cancellationToken);
    }

    /// <summary>Record where (part of) the batch went; it shows at the end of the forward lineage.</summary>
    private static async Task<IResult> AddDispatchAsync(string id, TraceDispatchRequest request, ITraceRecordRepository repository, ICurrentUserAccessor currentUser,
        IEventLogger eventLogger, CancellationToken cancellationToken)
    {
        if (Clean(request.Ref) is not { } reference) return Invalid("Ref", "Give the dispatch / shipment reference.");
        if (request.Qty is < 0) return Invalid("Qty", "Quantity cannot be negative.");

        var (trace, error) = await LoadAsync(id, repository, currentUser, cancellationToken);
        if (trace is null) return error!;

        var qty = request.Qty ?? trace.Quantity;
        var already = trace.Dispatches.Sum(d => d.Qty);
        if (already + qty > trace.Quantity + 1e-9)
        {
            return Results.Conflict(new { message = $"Only {trace.Quantity - already} {trace.Unit} of {trace.BatchNo} is left to dispatch." });
        }

        trace.Dispatches.Add(new TraceDispatch
        {
            Sequence = trace.Dispatches.Count == 0 ? 1 : trace.Dispatches.Max(d => d.Sequence) + 1,
            Ref = reference, Name = Clean(request.Name), Qty = qty, At = request.At ?? DateTime.UtcNow, By = UserOf(currentUser, request.UserName)
        });

        return await SaveAsync(trace, currentUser, request.UserName, repository, eventLogger, cancellationToken);
    }

    private static string? InputDetail(TraceInput input, TraceRecord? source)
    {
        var parts = new List<string>();
        if (Clean(input.Supplier) is { } supplier) parts.Add($"Supplier {supplier}");
        if (source?.ProducedAt is { } made) parts.Add($"Made {made:dd-MMM-yyyy} ({source.TraceId})");
        else if (source?.CreatedAt is { } received) parts.Add($"Received {received:dd-MMM-yyyy}");
        parts.Add($"Qty used {input.Quantity.ToString("#,0.##", System.Globalization.CultureInfo.InvariantCulture)} {input.Uom}".TrimEnd());
        return string.Join(" · ", parts);
    }

    private static string ProducedDetail(TraceRecord t) =>
        $"{t.Quantity.ToString("#,0.##", System.Globalization.CultureInfo.InvariantCulture)} {t.Unit}{(t.JobOrderNo is null ? string.Empty : $" · {t.JobOrderNo}")}{(t.ProducedAt is { } p ? $" · produced {p:dd-MMM-yyyy}" : string.Empty)}";

    // ------------------------------------------------------------------ helpers

    private static IResult BatchTaken(string batch) =>
        Results.Conflict(new { message = $"Batch / lot '{batch}' already has a trace." });

    /// <summary>A trace (not itself being deleted) that uses this batch as an input.</summary>
    private static TraceRecord? UsedBy(IEnumerable<TraceRecord> all, TraceRecord trace, IReadOnlySet<string> alsoDeleting) =>
        all.FirstOrDefault(u => u.Id != trace.Id && !alsoDeleting.Contains(u.Id)
            && u.Inputs.Any(i => i.SourceTraceId == trace.Id || (i.SourceTraceId is null && Same(i.LotNo, trace.BatchNo))));

    private static void LinkJob(TraceRecord trace, JobOrder job)
    {
        trace.JobId = job.Id;
        trace.JobOrderNo = job.JobOrderNo;
        trace.JobName = job.JobName;
    }

    private static Task<string> NextIdAsync(ITraceRecordRepository repository, string? clientId, CancellationToken cancellationToken) =>
        repository.NextNumberAsync(clientId, "trace_id", $"{TraceDefaults.Prefix}{DateTime.UtcNow.Year}-", 4, cancellationToken);

    private static bool Visible(TraceRecord t, ICurrentUserAccessor currentUser)
    {
        var clientId = ClientOf(currentUser);
        return !t.IsDeleted && (string.IsNullOrWhiteSpace(clientId) || t.ClientId == clientId);
    }

    private static async Task<(TraceRecord? Trace, IResult? Error)> LoadAsync(string id, ITraceRecordRepository repository, ICurrentUserAccessor currentUser, CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return (null, Results.BadRequest(new { message = "Invalid trace id." }));
        }

        var trace = await repository.GetByIdAsync(id, cancellationToken);
        return trace is null || !Visible(trace, currentUser) ? (null, Results.NotFound()) : (trace, null);
    }

    private static async Task<IResult> SaveAsync(TraceRecord trace, ICurrentUserAccessor currentUser, string? userName, ITraceRecordRepository repository, IEventLogger eventLogger, CancellationToken cancellationToken)
    {
        trace.UpdatedBy = UserOf(currentUser, userName);
        trace.UpdatedAt = DateTime.UtcNow;

        if (!await repository.UpdateAsync(trace.Id, trace, cancellationToken))
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(EntityName, trace.Id, trace.TraceId, EventAction.Updated, cancellationToken);
        return Results.Ok(TraceResponse.From(trace));
    }

    private static async Task<List<TraceResponse>> QueryAsync(
        ITraceRecordRepository repository,
        ICurrentUserAccessor currentUser,
        string? search,
        string? traceType,
        string? product,
        string? batchNo,
        string? status,
        string? jobOrderId,
        string? period,
        DateTime? from,
        DateTime? to,
        CancellationToken cancellationToken)
    {
        var window = Window(period, from, to, DateTime.UtcNow);

        IEnumerable<TraceRecord> traces = (await repository.GetAllForClientAsync(ClientOf(currentUser), null, cancellationToken))
            .Where(t => InWindow(t.CreatedAt, window));

        if (!string.IsNullOrWhiteSpace(traceType))
        {
            traces = traces.Where(t => Same(t.TraceType, traceType));
        }

        if (!string.IsNullOrWhiteSpace(product))
        {
            traces = traces.Where(t => Same(t.Product, product));
        }

        if (!string.IsNullOrWhiteSpace(batchNo))
        {
            traces = traces.Where(t => Same(t.BatchNo, batchNo));
        }

        if (!string.IsNullOrWhiteSpace(jobOrderId))
        {
            traces = traces.Where(t => t.JobId == jobOrderId.Trim() || Same(t.JobOrderNo, jobOrderId));
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var text = search.Trim();
            traces = traces.Where(t => Has(t.TraceId, text) || Has(t.BatchNo, text) || Has(t.Product, text) || Has(t.JobOrderNo, text)
                || t.SerialNumbers.Any(s => Has(s, text)) || t.Inputs.Any(i => Has(i.LotNo, text) || Has(i.MaterialName, text)));
        }

        var rows = traces.Select(TraceResponse.From);

        if (!string.IsNullOrWhiteSpace(status))
        {
            rows = rows.Where(r => Same(r.TraceabilityStatus, status));
        }

        return rows.ToList();
    }

    private static List<TraceResponse> Sort(List<TraceResponse> rows, string? sortBy, string? sortDir)
    {
        var text = StringComparer.OrdinalIgnoreCase;
        var key = sortBy?.Trim().ToLowerInvariant();
        var desc = string.IsNullOrWhiteSpace(sortDir) ? key is null or "traceid" or "createdat" : IsDescending(sortDir);

        var ordered = key switch
        {
            "batchno" or "batch" => Order(rows, r => r.BatchNo, text, desc),
            "product" => Order(rows, r => r.Product, text, desc),
            "joborderno" or "joborder" => Order(rows, r => r.JobOrderNo, text, desc),
            "process" => Order(rows, r => r.Process, text, desc),
            "quantity" => Order(rows, r => r.Quantity, Comparer<double>.Default, desc),
            "status" => Order(rows, r => r.TraceabilityStatus, text, desc),
            "createdat" => Order(rows, r => r.CreatedAt, Comparer<DateTime?>.Default, desc),
            _ => Order(rows, r => r.TraceId, text, desc)
        };

        return ordered.ThenByDescending(r => r.TraceId, text).ToList();
    }
}
