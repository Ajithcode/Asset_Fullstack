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
using A360.Wip.Repository.Repositories.Operations;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;

namespace A360.Wip.Api.Endpoints;

/// <summary>
/// Job Order (Instance) API of the WIP / Operations module. An order is raised from an Active Job Master (Template),
/// whose tasks, resources, materials and permits it copies. Orders are scoped to the signed-in user's client.
/// Status moves: Not Started → In Progress / On Hold / Cancelled; In Progress → On Hold / Completed / Cancelled;
/// On Hold → In Progress / Cancelled; Completed → In Progress (reopen); Cancelled → Not Started (restore).
/// </summary>
public static class JobOrderEndpoints
{
    private const string EntityName = "JobOrder";
    private const int DefaultPageSize = 10;
    private const int MaxPageSize = 200;

    public static RouteGroupBuilder MapJobOrderEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/job-orders")
            .WithTags("JobOrders");

        group.MapGet("", GetJobOrdersAsync).WithName("GetJobOrders");
        group.MapGet("/summary", GetSummaryAsync).WithName("GetJobOrderSummary");
        group.MapGet("/filter-options", GetFilterOptionsAsync).WithName("GetJobOrderFilterOptions");
        group.MapGet("/next-number", GetNextNumberAsync).WithName("GetNextJobOrderNumber");
        group.MapGet("/export", ExportAsync).WithName("ExportJobOrders");
        group.MapGet("/{id}", GetJobOrderByIdAsync).WithName("GetJobOrderById");

        group.MapPost("", CreateJobOrderAsync).WithName("CreateJobOrder");
        group.MapPut("/{id}", UpdateJobOrderAsync).WithName("UpdateJobOrder");
        group.MapPatch("/{id}/status", UpdateStatusAsync).WithName("UpdateJobOrderStatus");
        group.MapPatch("/{id}/progress", UpdateProgressAsync).WithName("UpdateJobOrderProgress");
        group.MapPatch("/{id}/tasks/{sequence:int}", UpdateTaskAsync).WithName("UpdateJobOrderTask");
        group.MapPost("/{id}/tasks", AddTaskAsync).WithName("AddJobOrderTask");
        group.MapPost("/{id}/duplicate", DuplicateJobOrderAsync).WithName("DuplicateJobOrder");
        group.MapDelete("/{id}", DeleteJobOrderAsync).WithName("DeleteJobOrder");
        group.MapPost("/bulk-delete", BulkDeleteAsync).WithName("BulkDeleteJobOrders");

        return group;
    }

    // ------------------------------------------------------------------ queries

    private static async Task<IResult> GetJobOrdersAsync(
        IJobOrderRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken,
        string? search = null,
        string? status = null,
        string? operationType = null,
        string? category = null,
        string? templateId = null,
        string? assetId = null,
        string? priority = null,
        DateTime? createdFrom = null,
        DateTime? createdTo = null,
        int page = 1,
        int pageSize = DefaultPageSize)
    {
        page = page < 1 ? 1 : page;
        pageSize = pageSize is < 1 or > MaxPageSize ? DefaultPageSize : pageSize;

        var query = new JobOrderQuery(ClientOf(currentUser), search, status, operationType, category, templateId, assetId, priority, createdFrom, createdTo);
        var (items, total) = await repository.SearchAsync(query, page, pageSize, cancellationToken);
        var now = DateTime.UtcNow;

        return Results.Ok(new JobOrderPageResponse(
            items.Select(o => JobOrderListItemResponse.FromEntity(o, now)).ToList(),
            total,
            page,
            pageSize));
    }

    /// <summary>Total Jobs / In Progress / On Hold / Completed / Overdue cards (plus Not Started and Cancelled). Honours every list filter except status.</summary>
    private static async Task<IResult> GetSummaryAsync(
        IJobOrderRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken,
        string? search = null,
        string? operationType = null,
        string? category = null,
        string? templateId = null,
        string? assetId = null,
        string? priority = null,
        DateTime? createdFrom = null,
        DateTime? createdTo = null)
    {
        var query = new JobOrderQuery(ClientOf(currentUser), search, null, operationType, category, templateId, assetId, priority, createdFrom, createdTo);
        return Results.Ok(await repository.GetSummaryAsync(query, DateTime.UtcNow, cancellationToken));
    }

    private static async Task<IResult> GetFilterOptionsAsync(
        IJobOrderRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var options = await repository.GetFilterOptionsAsync(ClientOf(currentUser), cancellationToken);

        return Results.Ok(new
        {
            options.Categories,
            options.OperationTypes,
            options.Locations,
            Statuses = JobOrderStatuses.All,
            Priorities = JobTemplatePriorities.All
        });
    }

    private static async Task<IResult> GetNextNumberAsync(
        IJobOrderRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        return Results.Ok(new { jobOrderNo = await repository.GetNextJobOrderNoAsync(ClientOf(currentUser), cancellationToken) });
    }

    private static async Task<IResult> ExportAsync(
        IJobOrderRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken,
        string? search = null,
        string? status = null,
        string? operationType = null,
        string? category = null,
        string? templateId = null,
        string? assetId = null,
        string? priority = null,
        DateTime? createdFrom = null,
        DateTime? createdTo = null,
        string? ids = null)
    {
        var query = new JobOrderQuery(ClientOf(currentUser), search, status, operationType, category, templateId, assetId, priority, createdFrom, createdTo);
        var (items, _) = await repository.SearchAsync(query, 1, int.MaxValue, cancellationToken);
        var now = DateTime.UtcNow;
        var csv = JobMasterEndpoints.Csv;

        // "Export selected": only the given rows (comma-separated ids or Job Order Nos.).
        var selected = (ids ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (selected.Count > 0)
        {
            items = items.Where(o => selected.Contains(o.Id) || selected.Contains(o.JobOrderNo)).ToList();
        }

        static string When(DateTime? value) => value?.ToString("dd-MMM-yyyy HH:mm", CultureInfo.InvariantCulture) ?? string.Empty;

        var text = new StringBuilder();
        text.AppendLine("Job Order No.,Job Name,Template,Linked Asset(s),Location / Area,Category,Operation Type,Priority,Planned Start,Due Date,Actual Start,Actual End,Progress (%),Status,Overdue,Assigned To,Created At");

        foreach (var o in items)
        {
            text.AppendLine(string.Join(',',
                csv(o.JobOrderNo),
                csv(o.JobName),
                csv(o.TemplateCode),
                csv(string.Join("; ", JobOrderText.AssetsOf(o))),
                csv(o.LocationName ?? o.LocationId),
                csv(o.Category),
                csv(o.OperationType),
                csv(o.Priority),
                When(o.PlannedStartDate),
                When(o.PlannedEndDate),
                When(o.ActualStartDate),
                When(o.ActualEndDate),
                o.ProgressPercentage.ToString(CultureInfo.InvariantCulture),
                csv(JobOrderText.StatusOf(o)),
                JobOrderText.IsOverdue(o, now) ? "Yes" : "No",
                csv(o.AssignedTo),
                When(o.CreatedAt)));
        }

        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(text.ToString())).ToArray();
        return Results.File(bytes, "text/csv", $"job-orders-{now:yyyyMMdd}.csv");
    }

    private static async Task<IResult> GetJobOrderByIdAsync(
        string id,
        IJobOrderRepository repository,
        IWipStore<IssueMaster> issues,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var (order, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (order is null)
        {
            return error!;
        }

        await eventLogger.LogAsync(EntityName, order.Id, order.JobOrderNo, EventAction.Viewed, cancellationToken);

        var issueCount = await issues.CountAsync(
            issues.Scope(order.ClientId)
            & issues.Filter.Or(
                issues.Filter.Eq(x => x.JobOrderId, order.Id),
                issues.Filter.Eq(x => x.JobOrderId, order.JobOrderNo),
                issues.Filter.Eq(x => x.JobId, order.JobOrderNo)),
            cancellationToken);

        return Results.Ok(JobOrderResponse.FromEntity(order, DateTime.UtcNow) with { IssueCount = issueCount });
    }

    // ------------------------------------------------------------------ commands

    /// <summary>The New Job Order dialog. A blank JobOrderNo gets the next JO-NNNNNN; Priority defaults to Medium.</summary>
    private static async Task<IResult> CreateJobOrderAsync(
        CreateJobOrderRequest request,
        IJobOrderRepository repository,
        IJobMasterRepository templates,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var errors = request.Validate();

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var user = currentUser.GetCurrentUser();
        var clientId = user?.ClientId ?? request.ClientId;
        var userName = user?.UserName ?? request.UserName;

        var template = MongoObjectId.IsValid(request.TemplateId!)
            ? await templates.GetByIdAsync(request.TemplateId!, cancellationToken)
            : null;

        if (template is null || template.IsDeleted || (!string.IsNullOrWhiteSpace(clientId) && template.ClientId != clientId))
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["TemplateId"] = ["Template not found."] });
        }

        if (template.Status != JobTemplateStatuses.Active)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["TemplateId"] = [$"Template {template.TemplateCode} is {template.Status}; only Active templates can raise job orders."]
            });
        }

        var number = string.IsNullOrWhiteSpace(request.JobOrderNo)
            ? await repository.GetNextJobOrderNoAsync(clientId, cancellationToken)
            : request.JobOrderNo.Trim();

        if (await repository.JobOrderNoExistsAsync(clientId, number, null, cancellationToken))
        {
            return Results.Conflict(new { message = $"Job Order No. '{number}' is already in use." });
        }

        var now = DateTime.UtcNow;
        var assets = request.AllLinkedAssets();

        var order = new JobOrder
        {
            JobOrderNo = number,
            JobName = request.JobName!.Trim(),
            Description = JobOrderText.Clean(request.Description),
            ProjectId = JobOrderText.Clean(request.ProjectId),

            TemplateId = template.Id,
            TemplateCode = template.TemplateCode,
            TemplateName = template.TemplateName,
            TemplateVersion = template.Version,
            Category = template.Category,
            OperationType = template.OperationType,
            WorkType = template.JobType,
            EstimatedDurationMinutes = template.EstimatedDurationMinutes,
            SlaTargetMinutes = template.SlaTargetMinutes,
            AssetCategory = template.LinkedAssetType,
            AllowAdHocTasks = template.AllowAdHocTasks,

            AssetId = assets.First(),
            LinkedAssets = assets,
            LocationId = JobOrderText.Clean(request.LocationId) ?? JobOrderText.Clean(request.Location),
            LocationName = JobOrderText.Clean(request.Location) ?? JobOrderText.Clean(request.LocationId),
            Priority = JobTemplatePriorities.Normalize(request.Priority) ?? template.Priority ?? "Medium",
            PlannedStartDate = request.PlannedStart,
            PlannedEndDate = request.DueDate,
            AssignedTo = JobOrderText.Clean(request.AssignedTo),
            SupervisorId = JobOrderText.Clean(request.SupervisorId),
            AssignedAt = JobOrderText.Clean(request.AssignedTo) is null ? null : now,
            Team = JobOrderText.Clean(request.Team),
            SupportingTeam = JobOrderText.Clean(request.SupportingTeam),
            Tools = JobOrderText.List(request.Tools),
            AssetName = JobOrderText.Clean(request.AssetName),
            WorkOrderRef = JobOrderText.Clean(request.WorkOrderRef),
            LinkedIssueId = JobOrderText.Clean(request.LinkedIssueId),

            ProgressPercentage = 0,
            Status = JobOrderStatuses.NotStarted,
            LifecycleStatus = JobLifecycle.Draft,
            StatusHistory = [new JobOrderStatusEntry { Status = JobLifecycle.Draft, ChangedBy = userName, ChangedAt = now, Notes = "Created" }],
            ProcessMasterId = template.ProcessMasterId,
            ProcessCode = template.ProcessCode,
            ProgressMethod = ProgressMethods.Normalize(template.ProgressMethod),

            Tasks = template.Tasks.Select(task => CopyTask(task)).ToList(),
            Resources = Copy(template.Resources),
            Materials = Copy(template.Materials),
            Permits = Copy(template.Permits),

            ClientId = clientId,
            TenantId = user?.TenantId ?? request.TenantId,
            CreatedBy = userName,
            CreatedAt = now,
            IsDeleted = false
        };

        order = await repository.CreateAsync(order, cancellationToken);

        await eventLogger.LogAsync(EntityName, order.Id, order.JobOrderNo, EventAction.Created, cancellationToken);

        return Results.Created($"/api/job-orders/{order.Id}", JobOrderResponse.FromEntity(order, now));
    }

    /// <summary>Edit the dialog fields. The template, status and progress have their own endpoints.</summary>
    private static async Task<IResult> UpdateJobOrderAsync(
        string id,
        UpdateJobOrderRequest request,
        IJobOrderRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var (order, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (order is null)
        {
            return error!;
        }

        var errors = request.Validate();

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        request.ApplyTo(order);
        order.UpdatedBy = currentUser.GetCurrentUser()?.UserName ?? request.UserName;
        order.UpdatedAt = DateTime.UtcNow;

        return await SaveAsync(order, repository, eventLogger, cancellationToken);
    }

    /// <summary>
    /// Start, hold, resume, complete, cancel, reopen or restore. Starting stamps the actual start;
    /// completing stamps the actual end and sets progress to 100, and needs every mandatory task done.
    /// </summary>
    private static async Task<IResult> UpdateStatusAsync(
        string id,
        UpdateJobOrderStatusRequest request,
        IJobOrderRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (string.Equals(request.Status?.Trim(), JobOrderStatuses.Overdue, StringComparison.OrdinalIgnoreCase))
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["Status"] = ["Overdue cannot be set: it is derived from the due date (an open order past its due date shows as Overdue). Change the Due Date instead."]
            });
        }

        var status = JobOrderStatuses.Normalize(request.Status);

        if (status is null)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["Status"] = [$"Status must be one of: {string.Join(", ", JobOrderStatuses.All)}."]
            });
        }

        var (order, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (order is null)
        {
            return error!;
        }

        var current = JobOrderText.StatusOf(order);

        if (current == status)
        {
            return Results.Ok(JobOrderResponse.FromEntity(order, DateTime.UtcNow));
        }

        if (!JobOrderStatuses.CanMove(current, status))
        {
            return Results.Conflict(new { message = $"A job order cannot move from {current} to {status}." });
        }

        if (status == JobOrderStatuses.OnHold && string.IsNullOrWhiteSpace(request.Notes))
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["Notes"] = ["Give a reason for putting the job on hold."] });
        }

        if (status == JobOrderStatuses.Completed)
        {
            var open = order.Tasks.Where(t => t.IsMandatory && !t.IsCompleted).Select(t => t.TaskName).ToList();

            if (open.Count > 0)
            {
                return Results.Conflict(new { message = $"Complete the mandatory tasks first: {string.Join(", ", open)}." });
            }
        }

        var userName = currentUser.GetCurrentUser()?.UserName ?? request.UserName;
        var now = DateTime.UtcNow;

        ApplyStatus(order, status, request.Notes, userName, now);

        return await SaveAsync(order, repository, eventLogger, cancellationToken);
    }

    /// <summary>Set progress by hand (orders without tasks, or to override). 100% completes the order; above 0% starts it.</summary>
    private static async Task<IResult> UpdateProgressAsync(
        string id,
        UpdateJobOrderProgressRequest request,
        IJobOrderRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (request.ProgressPercentage is not { } progress || progress is < 0 or > 100)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["ProgressPercentage"] = ["Progress must be between 0 and 100."] });
        }

        var (order, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (order is null)
        {
            return error!;
        }

        if (JobOrderStatuses.Closed.Contains(JobOrderText.StatusOf(order)) || JobOrderText.StatusOf(order) == JobOrderStatuses.OnHold)
        {
            return Results.Conflict(new { message = $"Progress cannot change while the job order is {JobOrderText.StatusOf(order)}." });
        }

        var userName = currentUser.GetCurrentUser()?.UserName ?? request.UserName;
        var now = DateTime.UtcNow;

        order.ProgressPercentage = Math.Round(progress, 1);
        AdvanceForProgress(order, userName, now);
        order.UpdatedBy = userName;
        order.UpdatedAt = now;

        return await SaveAsync(order, repository, eventLogger, cancellationToken);
    }

    /// <summary>Tick or untick a task; progress becomes the share of tasks done.</summary>
    private static async Task<IResult> UpdateTaskAsync(
        string id,
        int sequence,
        UpdateJobOrderTaskRequest request,
        IJobOrderRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (request.IsCompleted is null)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["IsCompleted"] = ["IsCompleted is required."] });
        }

        var (order, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (order is null)
        {
            return error!;
        }

        var status = JobOrderText.StatusOf(order);

        if (status is JobOrderStatuses.Completed or JobOrderStatuses.Cancelled or JobOrderStatuses.OnHold)
        {
            return Results.Conflict(new { message = $"Tasks cannot change while the job order is {status}." });
        }

        var task = order.Tasks.FirstOrDefault(t => t.Sequence == sequence);

        if (task is null)
        {
            return Results.NotFound(new { message = $"Task {sequence} not found." });
        }

        var userName = currentUser.GetCurrentUser()?.UserName ?? request.UserName;
        var now = DateTime.UtcNow;

        task.IsCompleted = request.IsCompleted.Value;
        task.CompletedAt = task.IsCompleted ? now : null;
        task.CompletedBy = task.IsCompleted ? userName : null;

        order.ProgressPercentage = TaskProgress(order);
        AdvanceForProgress(order, userName, now);
        order.UpdatedBy = userName;
        order.UpdatedAt = now;

        return await SaveAsync(order, repository, eventLogger, cancellationToken);
    }

    /// <summary>Add an ad-hoc task, when the template allows it.</summary>
    private static async Task<IResult> AddTaskAsync(
        string id,
        AddJobOrderTaskRequest request,
        IJobOrderRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.TaskName))
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["TaskName"] = ["Task name is required."] });
        }

        var (order, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (order is null)
        {
            return error!;
        }

        if (!order.AllowAdHocTasks)
        {
            return Results.Conflict(new { message = $"Template {order.TemplateCode} does not allow ad-hoc tasks." });
        }

        if (JobOrderStatuses.Closed.Contains(JobOrderText.StatusOf(order)))
        {
            return Results.Conflict(new { message = $"Tasks cannot be added to a {JobOrderText.StatusOf(order)} job order." });
        }

        var userName = currentUser.GetCurrentUser()?.UserName ?? request.UserName;

        order.Tasks.Add(new JobOrderTask
        {
            Sequence = order.Tasks.Select(t => t.Sequence).DefaultIfEmpty(0).Max() + 1,
            TaskName = request.TaskName.Trim(),
            Description = JobOrderText.Clean(request.Description),
            EstimatedDurationMinutes = request.EstimatedDurationMinutes,
            IsMandatory = request.IsMandatory ?? false,
            IsAdHoc = true
        });

        order.ProgressPercentage = TaskProgress(order);
        order.UpdatedBy = userName;
        order.UpdatedAt = DateTime.UtcNow;

        return await SaveAsync(order, repository, eventLogger, cancellationToken);
    }

    /// <summary>The Copy action: a fresh Not Started order with the next number, the same template snapshot and no progress.</summary>
    private static async Task<IResult> DuplicateJobOrderAsync(
        string id,
        IJobOrderRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken,
        DuplicateJobOrderRequest? request = null)
    {
        var (source, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (source is null)
        {
            return error!;
        }

        var userName = currentUser.GetCurrentUser()?.UserName ?? request?.UserName;
        var now = DateTime.UtcNow;
        var copy = Copy(source);

        copy.Id = null!;
        copy.JobOrderNo = await repository.GetNextJobOrderNoAsync(source.ClientId, cancellationToken);
        copy.JobName = JobOrderText.Clean(request?.JobName) ?? source.JobName;
        copy.PlannedStartDate = request?.PlannedStart ?? source.PlannedStartDate;
        copy.PlannedEndDate = request?.DueDate ?? source.PlannedEndDate;
        copy.Status = JobOrderStatuses.NotStarted;
        copy.LifecycleStatus = JobLifecycle.Draft;
        copy.ResumeToStatus = null;
        copy.ProcessVersionId = null;
        copy.ProcessVersion = null;
        copy.ReleasedAt = null;
        copy.ReleasedBy = null;
        copy.ApprovedAt = null;
        copy.ApprovedBy = null;
        copy.ClosedAt = null;
        copy.ClosedBy = null;
        copy.CancellationReason = null;
        copy.ProgressOverride = false;
        copy.ProgressOverrideReason = null;
        copy.GoodQuantity = 0;
        copy.RejectQuantity = 0;
        copy.ReworkQuantity = 0;
        copy.ScrapQuantity = 0;
        copy.CurrentStageNo = null;
        copy.CurrentStageName = null;
        copy.EstimatedCompletion = null;
        copy.ProgressPercentage = 0;
        copy.ActualStartDate = null;
        copy.ActualEndDate = null;
        copy.HoldReason = null;
        copy.Tasks = source.Tasks.Where(t => !t.IsAdHoc).Select(t => CopyTask(t)).ToList();
        copy.StatusHistory = [new JobOrderStatusEntry { Status = JobOrderStatuses.NotStarted, ChangedBy = userName, ChangedAt = now, Notes = $"Copied from {source.JobOrderNo}" }];
        copy.CreatedBy = userName;
        copy.CreatedAt = now;
        copy.UpdatedBy = null;
        copy.UpdatedAt = null;

        if (copy.PlannedStartDate is { } start && copy.PlannedEndDate is { } due && due < start)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["DueDate"] = ["Due Date cannot be before Planned Start."] });
        }

        copy = await repository.CreateAsync(copy, cancellationToken);

        await eventLogger.LogAsync(EntityName, copy.Id, copy.JobOrderNo, EventAction.Created, cancellationToken);

        return Results.Created($"/api/job-orders/{copy.Id}", JobOrderResponse.FromEntity(copy, now));
    }

    private static async Task<IResult> DeleteJobOrderAsync(
        string id,
        IJobOrderRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var (order, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (order is null)
        {
            return error!;
        }

        if (!await repository.SoftDeleteAsync(order.Id, currentUser.GetCurrentUser()?.UserName, cancellationToken))
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(EntityName, order.Id, order.JobOrderNo, EventAction.Deleted, cancellationToken);

        return Results.NoContent();
    }

    private static async Task<IResult> BulkDeleteAsync(
        BulkDeleteJobOrdersRequest request,
        IJobOrderRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        if (request.Ids is null || request.Ids.Count == 0)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["Ids"] = ["Select at least one job order."] });
        }

        var deleted = await repository.SoftDeleteManyAsync(
            request.Ids,
            ClientOf(currentUser),
            currentUser.GetCurrentUser()?.UserName ?? request.UserName,
            cancellationToken);

        return Results.Ok(new { deleted });
    }

    // ------------------------------------------------------------------ helpers

    private static string? ClientOf(ICurrentUserAccessor currentUser) => currentUser.GetCurrentUser()?.ClientId;

    private static async Task<(JobOrder? Order, IResult? Error)> LoadAsync(
        string id,
        IJobOrderRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return (null, Results.BadRequest(new { message = "Invalid job order id." }));
        }

        var order = await repository.GetByIdAsync(id, cancellationToken);
        var clientId = ClientOf(currentUser);

        if (order is null || order.IsDeleted || (!string.IsNullOrWhiteSpace(clientId) && order.ClientId != clientId))
        {
            return (null, Results.NotFound());
        }

        return (order, null);
    }

    private static async Task<IResult> SaveAsync(
        JobOrder order,
        IJobOrderRepository repository,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!await repository.UpdateAsync(order.Id, order, cancellationToken))
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(EntityName, order.Id, order.JobOrderNo, EventAction.Updated, cancellationToken);

        return Results.Ok(JobOrderResponse.FromEntity(order, DateTime.UtcNow));
    }

    private static void ApplyStatus(JobOrder order, string status, string? notes, string? userName, DateTime now)
    {
        switch (status)
        {
            case JobOrderStatuses.InProgress:
                order.ActualStartDate ??= now;
                order.ActualEndDate = null; // reopened orders run again
                order.HoldReason = null;
                break;
            case JobOrderStatuses.OnHold:
                order.HoldReason = JobOrderText.Clean(notes);
                break;
            case JobOrderStatuses.Completed:
                order.ActualStartDate ??= now;
                order.ActualEndDate = now;
                order.ProgressPercentage = 100;
                order.HoldReason = null;
                break;
            case JobOrderStatuses.Cancelled:
                order.HoldReason = null;
                break;
            case JobOrderStatuses.NotStarted:
                order.ActualStartDate = null;
                order.ActualEndDate = null;
                order.ProgressPercentage = 0;
                foreach (var task in order.Tasks)
                {
                    task.IsCompleted = false;
                    task.CompletedAt = null;
                    task.CompletedBy = null;
                }
                break;
        }

        order.Status = status;
        // Keep the full lifecycle in step when the simple status buttons are used.
        order.LifecycleStatus = status == JobOrderStatuses.NotStarted && order.ReleasedAt is not null
            ? JobLifecycle.Released
            : JobLifecycle.FromAnalyticsStatus(status);
        if (status == JobOrderStatuses.OnHold) order.ResumeToStatus = JobLifecycle.InProgress;
        order.UpdatedBy = userName;
        order.UpdatedAt = now;
        order.StatusHistory.Add(new JobOrderStatusEntry { Status = status, ChangedBy = userName, ChangedAt = now, Notes = JobOrderText.Clean(notes) });
    }

    /// <summary>Progress above 0 starts a Not Started order; 100 completes it once every mandatory task is done.</summary>
    private static void AdvanceForProgress(JobOrder order, string? userName, DateTime now)
    {
        var status = JobOrderText.StatusOf(order);

        if (status == JobOrderStatuses.NotStarted && order.ProgressPercentage > 0)
        {
            ApplyStatus(order, JobOrderStatuses.InProgress, "Work started", userName, now);
            status = JobOrderStatuses.InProgress;
        }

        if (status == JobOrderStatuses.InProgress
            && order.ProgressPercentage >= 100
            && order.Tasks.All(t => !t.IsMandatory || t.IsCompleted))
        {
            ApplyStatus(order, JobOrderStatuses.Completed, "All work done", userName, now);
        }
    }

    private static double TaskProgress(JobOrder order) =>
        order.Tasks.Count == 0 ? order.ProgressPercentage : Math.Round(100d * order.Tasks.Count(t => t.IsCompleted) / order.Tasks.Count, 1);

    private static JobOrderTask CopyTask(JobTemplateTask task) => new()
    {
        Sequence = task.Sequence,
        TaskMasterId = task.TaskMasterId,
        TaskName = task.TaskName,
        Description = task.Description,
        EstimatedDurationMinutes = task.EstimatedDurationMinutes,
        IsMandatory = task.IsMandatory,
        ChecklistMasterId = task.ChecklistMasterId,
        Checklist = Copy(task.Checklist)
    };

    /// <summary>A deep copy through BSON.</summary>
    private static T Copy<T>(T value) => BsonSerializer.Deserialize<T>(value.ToBsonDocument());

    private static List<T> Copy<T>(List<T> values) => values.Select(value => Copy<T>(value)).ToList();
}
