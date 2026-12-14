using System.Globalization;
using System.Text;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Repository.Repositories;
using A360.Security;
using A360.Wip.Api.Contracts;
using A360.Wip.Api.Validation;
using A360.Wip.Domain.Entities;
using A360.Wip.Repository.Repositories;
using MongoDB.Driver;
using MaterialConsumptionEntity = A360.Wip.Domain.Entities.MaterialConsumption;

namespace A360.Wip.Api.Endpoints;

/// <summary>
/// Material Consumption API of the WIP / Operations module. A record is created Pending, then Posted (booked to the
/// job's material cost, which Report Analytics reads) or Rejected. Only Pending and Rejected records can be edited or deleted.
/// </summary>
public static class MaterialConsumptionEndpoints
{
    private const string EntityName = "MaterialConsumption";
    private const int DefaultPageSize = 10;
    private const int MaxPageSize = 200;

    public static RouteGroupBuilder MapMaterialConsumptionEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/material-consumptions")
            .WithTags("MaterialConsumptions");

        group.MapGet("", GetConsumptionsAsync).WithName("GetMaterialConsumptions");
        group.MapGet("/summary", GetSummaryAsync).WithName("GetMaterialConsumptionSummary");
        group.MapGet("/filter-options", GetFilterOptionsAsync).WithName("GetMaterialConsumptionFilterOptions");
        group.MapGet("/next-ref", GetNextRefAsync).WithName("GetNextMaterialConsumptionRef");
        group.MapGet("/export", ExportAsync).WithName("ExportMaterialConsumptions");
        group.MapGet("/asset/{assetId}", GetByAssetIdAsync).WithName("GetMaterialConsumptionsByAssetId");
        group.MapGet("/job/{jobId}", GetByJobIdAsync).WithName("GetMaterialConsumptionsByJobId");
        group.MapGet("/{id}", GetConsumptionByIdAsync).WithName("GetMaterialConsumptionById");

        group.MapPost("", CreateConsumptionAsync).WithName("CreateMaterialConsumption");
        group.MapPut("/{id}", UpdateConsumptionAsync).WithName("UpdateMaterialConsumption");
        group.MapPost("/{id}/post", PostConsumptionAsync).WithName("PostMaterialConsumption");
        group.MapPost("/{id}/reject", RejectConsumptionAsync).WithName("RejectMaterialConsumption");
        group.MapPost("/{id}/duplicate", DuplicateConsumptionAsync).WithName("DuplicateMaterialConsumption");
        group.MapDelete("/{id}", DeleteConsumptionAsync).WithName("DeleteMaterialConsumption");
        group.MapPost("/bulk-delete", BulkDeleteAsync).WithName("BulkDeleteMaterialConsumptions");

        return group;
    }

    // ------------------------------------------------------------------ queries

    /// <summary>
    /// The grid. from / to are dates (to is inclusive). sortBy: consumptionRef (default, newest first), jobOrder,
    /// process, materialCount, totalCost, consumedBy, consumedOn, status, createdAt.
    /// </summary>
    private static async Task<IResult> GetConsumptionsAsync(
        IMaterialConsumptionRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken,
        string? search = null,
        string? jobOrderId = null,
        string? process = null,
        string? location = null,
        DateTime? from = null,
        DateTime? to = null,
        string? status = null,
        string? sortBy = null,
        string? sortDir = null,
        int page = 1,
        int pageSize = DefaultPageSize)
    {
        page = page < 1 ? 1 : page;
        pageSize = pageSize is < 1 or > MaxPageSize ? DefaultPageSize : pageSize;

        var query = Query(currentUser, search, jobOrderId, process, location, from, to, status);
        var (items, total) = await repository.SearchAsync(query, sortBy, IsDescending(sortDir), page, pageSize, cancellationToken);

        return Results.Ok(new MaterialConsumptionPageResponse(items.Select(MaterialConsumptionResponse.FromEntity).ToList(), total, page, pageSize));
    }

    /// <summary>The cards: Consumptions / Posted / Pending / Rejected (and the posted cost).</summary>
    private static async Task<IResult> GetSummaryAsync(
        IMaterialConsumptionRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken,
        string? search = null,
        string? jobOrderId = null,
        string? process = null,
        string? location = null,
        DateTime? from = null,
        DateTime? to = null)
    {
        var query = Query(currentUser, search, jobOrderId, process, location, from, to, null);
        return Results.Ok(await repository.GetSummaryAsync(query, cancellationToken));
    }

    /// <summary>Dropdown values, including the job orders for the Job Order filter and dialog.</summary>
    private static async Task<IResult> GetFilterOptionsAsync(
        IMaterialConsumptionRepository repository,
        IJobOrderRepository jobOrders,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var clientId = ClientOf(currentUser);
        var options = await repository.GetFilterOptionsAsync(clientId, cancellationToken);
        var (orders, _) = await jobOrders.SearchAsync(
            new JobOrderQuery(clientId, null, null, null, null, null, null, null, null, null), 1, MaxPageSize, cancellationToken);

        return Results.Ok(new
        {
            JobOrders = orders.Select(o => new { o.Id, o.JobOrderNo, o.JobName, Label = $"{o.JobOrderNo} – {o.JobName}", o.LocationId, o.LocationName, o.Status }),
            options.Processes,
            options.Locations,
            options.Materials,
            IssueTypes = MaterialConsumptionDefaults.IssueTypes,
            Statuses = MaterialConsumptionStatuses.All,
            Currency = MaterialConsumptionDefaults.Currency
        });
    }

    private static async Task<IResult> GetNextRefAsync(
        IMaterialConsumptionRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken) =>
        Results.Ok(new { consumptionRef = await repository.GetNextRefAsync(ClientOf(currentUser), cancellationToken) });

    private static async Task<IResult> ExportAsync(
        IMaterialConsumptionRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken,
        string? search = null,
        string? jobOrderId = null,
        string? process = null,
        string? location = null,
        DateTime? from = null,
        DateTime? to = null,
        string? status = null,
        string? sortBy = null,
        string? sortDir = null)
    {
        var query = Query(currentUser, search, jobOrderId, process, location, from, to, status);
        var (items, _) = await repository.SearchAsync(query, sortBy, IsDescending(sortDir), 1, int.MaxValue, cancellationToken);
        var csv = JobMasterEndpoints.Csv;

        string Number(double value) => value.ToString("0.00", CultureInfo.InvariantCulture);

        var text = new StringBuilder();
        text.AppendLine("Consumption Ref.,Job Order,Process / Stage,Location,Issue Type,Material Count,Materials,Total Cost (AED),Consumed By,Consumed On,Status");

        foreach (var m in items)
        {
            var r = MaterialConsumptionResponse.FromEntity(m);

            text.AppendLine(string.Join(',',
                csv(r.ConsumptionRef),
                csv(r.JobOrderLabel),
                csv(r.ProcessStageLabel),
                csv(r.LocationName),
                csv(r.IssueType),
                r.MaterialCount,
                csv(string.Join("; ", m.Lines.Select(l => $"{l.MaterialName} x {l.Quantity.ToString(CultureInfo.InvariantCulture)} {l.Uom}".Trim()))),
                Number(r.TotalCost),
                csv(r.ConsumedByName),
                r.ConsumedOn?.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) ?? string.Empty,
                csv(r.Status)));
        }

        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(text.ToString())).ToArray();
        return Results.File(bytes, "text/csv", $"material-consumption-{DateTime.UtcNow:yyyyMMdd}.csv");
    }

    private static async Task<IResult> GetByAssetIdAsync(string assetId, IMaterialConsumptionRepository repository, ICurrentUserAccessor currentUser, CancellationToken cancellationToken) =>
        Results.Ok((await repository.GetByAssetIdAsync(assetId, cancellationToken)).Where(m => Visible(m, currentUser)).Select(MaterialConsumptionResponse.FromEntity));

    private static async Task<IResult> GetByJobIdAsync(string jobId, IMaterialConsumptionRepository repository, ICurrentUserAccessor currentUser, CancellationToken cancellationToken) =>
        Results.Ok((await repository.GetByJobIdAsync(jobId, cancellationToken)).Where(m => Visible(m, currentUser)).Select(MaterialConsumptionResponse.FromEntity));

    private static async Task<IResult> GetConsumptionByIdAsync(
        string id,
        IMaterialConsumptionRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var (record, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (record is null)
        {
            return error!;
        }

        await eventLogger.LogAsync(EntityName, record.Id, record.ConsumptionRef ?? record.Id, EventAction.Viewed, cancellationToken);

        return Results.Ok(MaterialConsumptionResponse.FromEntity(record));
    }

    // ------------------------------------------------------------------ commands

    /// <summary>Record Consumption. The job order fills in job no., name, asset and (when not sent) location.</summary>
    private static async Task<IResult> CreateConsumptionAsync(
        SaveMaterialConsumptionRequest request,
        IMaterialConsumptionRepository repository,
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
        var clientId = user?.ClientId ?? request.ClientId;

        var order = MongoObjectId.IsValid(request.JobOrderId!.Trim()) ? await jobOrders.GetByIdAsync(request.JobOrderId.Trim(), cancellationToken) : null;

        if (order is null || order.IsDeleted || (!string.IsNullOrWhiteSpace(clientId) && order.ClientId != clientId))
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["JobOrderId"] = ["Job Order not found."] });
        }

        var record = new MaterialConsumptionEntity
        {
            JobId = order.Id,
            JobOrderNo = order.JobOrderNo,
            JobOrderName = order.JobName,
            AssetId = order.AssetId,
            LocationId = order.LocationId,
            LocationName = order.LocationName,
            ConsumedOn = DateTime.UtcNow,
            Status = MaterialConsumptionStatuses.Pending,
            ClientId = clientId ?? order.ClientId,
            TenantId = user?.TenantId ?? request.TenantId ?? order.TenantId,
            CreatedBy = user?.UserName ?? request.UserName,
            CreatedAt = DateTime.UtcNow,
            IsDeleted = false
        };

        request.ApplyTo(record);
        MaterialConsumptionDefaults.Recalculate(record);

        // Two people recording at once can pick the same reference; the unique index refuses the second, so retry.
        for (var attempt = 1; ; attempt++)
        {
            record.ConsumptionRef = await repository.GetNextRefAsync(record.ClientId, cancellationToken);

            try
            {
                record = await repository.CreateAsync(record, cancellationToken);
                break;
            }
            catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey && attempt < 3)
            {
                record.Id = null!;
            }
        }

        await eventLogger.LogAsync(EntityName, record.Id, record.ConsumptionRef!, EventAction.Created, cancellationToken);

        return Results.Created($"/api/material-consumptions/{record.Id}", MaterialConsumptionResponse.FromEntity(record));
    }

    /// <summary>Edit. Posted records are locked; the job order cannot change.</summary>
    private static async Task<IResult> UpdateConsumptionAsync(
        string id,
        SaveMaterialConsumptionRequest request,
        IMaterialConsumptionRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var (record, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (record is null)
        {
            return error!;
        }

        if (record.Status == MaterialConsumptionStatuses.Posted)
        {
            return Results.Conflict(new { message = $"{record.ConsumptionRef} is posted and cannot be edited." });
        }

        var errors = request.Validate(isCreate: false);

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        request.ApplyTo(record);
        MaterialConsumptionDefaults.Recalculate(record);
        record.UpdatedBy = currentUser.GetCurrentUser()?.UserName ?? request.UserName;
        record.UpdatedAt = DateTime.UtcNow;

        if (!await repository.UpdateAsync(record.Id, record, cancellationToken))
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(EntityName, record.Id, record.ConsumptionRef ?? record.Id, EventAction.Updated, cancellationToken);

        return Results.Ok(MaterialConsumptionResponse.FromEntity(record));
    }

    /// <summary>Post: books the cost to the job. Allowed from Pending.</summary>
    private static async Task<IResult> PostConsumptionAsync(
        string id,
        IMaterialConsumptionRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken,
        PostMaterialConsumptionRequest? request = null)
    {
        var (record, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (record is null)
        {
            return error!;
        }

        if (record.Status != MaterialConsumptionStatuses.Pending)
        {
            return Results.Conflict(new { message = $"Only Pending records can be posted; {record.ConsumptionRef} is {record.Status}." });
        }

        if (record.Lines.Count == 0)
        {
            return Results.Conflict(new { message = "Add at least one material before posting." });
        }

        var userName = currentUser.GetCurrentUser()?.UserName ?? request?.UserName;

        record.Status = MaterialConsumptionStatuses.Posted;
        record.PostedBy = userName;
        record.PostedAt = DateTime.UtcNow;
        record.UpdatedBy = userName;
        record.UpdatedAt = DateTime.UtcNow;
        MaterialConsumptionDefaults.Recalculate(record);

        if (!await repository.UpdateAsync(record.Id, record, cancellationToken))
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(EntityName, record.Id, record.ConsumptionRef ?? record.Id, EventAction.Updated, cancellationToken);

        return Results.Ok(MaterialConsumptionResponse.FromEntity(record));
    }

    /// <summary>Reject with a reason. Allowed from Pending; a rejected record stays Rejected (Copy it to record again).</summary>
    private static async Task<IResult> RejectConsumptionAsync(
        string id,
        RejectMaterialConsumptionRequest request,
        IMaterialConsumptionRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Reason))
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["Reason"] = ["A reason is required to reject."] });
        }

        var (record, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (record is null)
        {
            return error!;
        }

        if (record.Status != MaterialConsumptionStatuses.Pending)
        {
            return Results.Conflict(new { message = $"Only Pending records can be rejected; {record.ConsumptionRef} is {record.Status}." });
        }

        var userName = currentUser.GetCurrentUser()?.UserName ?? request.UserName;

        record.Status = MaterialConsumptionStatuses.Rejected;
        record.RejectedBy = userName;
        record.RejectedAt = DateTime.UtcNow;
        record.RejectionReason = request.Reason.Trim();
        record.UpdatedBy = userName;
        record.UpdatedAt = DateTime.UtcNow;
        MaterialConsumptionDefaults.Recalculate(record);

        if (!await repository.UpdateAsync(record.Id, record, cancellationToken))
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(EntityName, record.Id, record.ConsumptionRef ?? record.Id, EventAction.Updated, cancellationToken);

        return Results.Ok(MaterialConsumptionResponse.FromEntity(record));
    }

    /// <summary>Copy: a new Pending record with the same job, process, location and materials, consumed now.</summary>
    private static async Task<IResult> DuplicateConsumptionAsync(
        string id,
        IMaterialConsumptionRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var (source, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (source is null)
        {
            return error!;
        }

        var user = currentUser.GetCurrentUser();

        var copy = new MaterialConsumptionEntity
        {
            JobId = source.JobId,
            JobOrderNo = source.JobOrderNo,
            JobOrderName = source.JobOrderName,
            TaskId = source.TaskId,
            ProcessMasterId = source.ProcessMasterId,
            ProcessName = source.ProcessName,
            StageId = source.StageId,
            StageName = source.StageName,
            LocationId = source.LocationId,
            LocationName = source.LocationName,
            AssetId = source.AssetId,
            AssetName = source.AssetName,
            ConsumedById = source.ConsumedById,
            ConsumedByName = source.ConsumedByName,
            IssueType = source.IssueType,
            ConsumedOn = DateTime.UtcNow,
            Remarks = source.Remarks,
            Lines = source.Lines.Select(l => new MaterialConsumptionLine
            {
                MaterialId = l.MaterialId, MaterialCode = l.MaterialCode, MaterialName = l.MaterialName,
                Quantity = l.Quantity, Uom = l.Uom, UnitCost = l.UnitCost, BatchNo = l.BatchNo
            }).ToList(),
            Currency = source.Currency,
            Status = MaterialConsumptionStatuses.Pending,
            ClientId = source.ClientId,
            TenantId = source.TenantId,
            CreatedBy = user?.UserName,
            CreatedAt = DateTime.UtcNow,
            IsDeleted = false
        };

        MaterialConsumptionDefaults.Recalculate(copy);
        copy.ConsumptionRef = await repository.GetNextRefAsync(copy.ClientId, cancellationToken);

        try
        {
            copy = await repository.CreateAsync(copy, cancellationToken);
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            return Results.Conflict(new { message = "Another record was saved at the same time. Try again." });
        }

        await eventLogger.LogAsync(EntityName, copy.Id, copy.ConsumptionRef!, EventAction.Created, cancellationToken);

        return Results.Created($"/api/material-consumptions/{copy.Id}", MaterialConsumptionResponse.FromEntity(copy));
    }

    /// <summary>Soft delete of a Pending or Rejected record. Posted records stay as the job's cost history.</summary>
    private static async Task<IResult> DeleteConsumptionAsync(
        string id,
        IMaterialConsumptionRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var (record, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (record is null)
        {
            return error!;
        }

        if (record.Status == MaterialConsumptionStatuses.Posted)
        {
            return Results.Conflict(new { message = $"{record.ConsumptionRef} is posted and cannot be deleted." });
        }

        if (!await repository.SoftDeleteAsync(record.Id, currentUser.GetCurrentUser()?.UserName, cancellationToken))
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(EntityName, record.Id, record.ConsumptionRef ?? record.Id, EventAction.Deleted, cancellationToken);

        return Results.NoContent();
    }

    /// <summary>Deletes the selected Pending / Rejected records and lists the posted ones it kept.</summary>
    private static async Task<IResult> BulkDeleteAsync(
        BulkDeleteMaterialConsumptionsRequest request,
        IMaterialConsumptionRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        if (request.Ids is null || request.Ids.Count == 0)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["Ids"] = ["Select at least one record."] });
        }

        var userName = currentUser.GetCurrentUser()?.UserName ?? request.UserName;
        var deleted = 0;
        var kept = new List<string?>();

        foreach (var id in request.Ids.Distinct())
        {
            var (record, _) = await LoadAsync(id, repository, currentUser, cancellationToken);

            if (record is null)
            {
                continue;
            }

            if (record.Status == MaterialConsumptionStatuses.Posted)
            {
                kept.Add(record.ConsumptionRef);
                continue;
            }

            if (await repository.SoftDeleteAsync(record.Id, userName, cancellationToken))
            {
                deleted++;
            }
        }

        return Results.Ok(new { deleted, keptPosted = kept });
    }

    // ------------------------------------------------------------------ helpers

    private static MaterialConsumptionQuery Query(
        ICurrentUserAccessor currentUser, string? search, string? jobOrderId, string? process, string? location, DateTime? from, DateTime? to, string? status) =>
        new(ClientOf(currentUser), search, jobOrderId, process, location,
            from?.Date is { } f ? DateTime.SpecifyKind(f, DateTimeKind.Utc) : null,
            to?.Date is { } t ? DateTime.SpecifyKind(t.AddDays(1), DateTimeKind.Utc) : null,
            status);

    private static string? ClientOf(ICurrentUserAccessor currentUser) => currentUser.GetCurrentUser()?.ClientId;

    private static bool Visible(MaterialConsumptionEntity m, ICurrentUserAccessor currentUser)
    {
        var clientId = ClientOf(currentUser);
        return !m.IsDeleted && (string.IsNullOrWhiteSpace(clientId) || m.ClientId == clientId);
    }

    private static bool IsDescending(string? sortDir) => string.Equals(sortDir, "desc", StringComparison.OrdinalIgnoreCase);

    private static async Task<(MaterialConsumptionEntity? Record, IResult? Error)> LoadAsync(
        string id,
        IMaterialConsumptionRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return (null, Results.BadRequest(new { message = "Invalid consumption id." }));
        }

        var record = await repository.GetByIdAsync(id, cancellationToken);

        if (record is null || !Visible(record, currentUser))
        {
            return (null, Results.NotFound());
        }

        return (record, null);
    }
}
