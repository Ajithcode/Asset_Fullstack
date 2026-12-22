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
using TaskMasterEntity = A360.Wip.Domain.Entities.TaskMaster;

namespace A360.Wip.Api.Endpoints;

/// <summary>
/// Task Master (task library) API of the WIP / Operations module. Tasks are scoped to the signed-in user's client.
/// A new task is Active unless the request says otherwise (the New Task dialog has no status field).
/// </summary>
public static class TaskMasterEndpoints
{
    private const string EntityName = "TaskMaster";
    private const int DefaultPageSize = 10;
    private const int MaxPageSize = 200;

    public static RouteGroupBuilder MapTaskMasterEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/task-masters")
            .WithTags("TaskMasters");

        group.MapGet("", GetTaskMastersAsync).WithName("GetTaskMasters");
        group.MapGet("/summary", GetSummaryAsync).WithName("GetTaskMasterSummary");
        group.MapGet("/filter-options", GetFilterOptionsAsync).WithName("GetTaskMasterFilterOptions");
        group.MapGet("/next-code", GetNextCodeAsync).WithName("GetNextTaskMasterCode");
        group.MapGet("/export", ExportAsync).WithName("ExportTaskMasters");
        group.MapGet("/{id}", GetTaskMasterByIdAsync).WithName("GetTaskMasterById");

        group.MapPost("", CreateTaskMasterAsync).WithName("CreateTaskMaster");
        group.MapPut("/{id}", UpdateTaskMasterAsync).WithName("UpdateTaskMaster");
        group.MapPatch("/{id}/status", UpdateStatusAsync).WithName("UpdateTaskMasterStatus");
        group.MapPost("/{id}/duplicate", DuplicateTaskMasterAsync).WithName("DuplicateTaskMaster");
        group.MapDelete("/{id}", DeleteTaskMasterAsync).WithName("DeleteTaskMaster");
        group.MapPost("/bulk-delete", BulkDeleteAsync).WithName("BulkDeleteTaskMasters");

        return group;
    }

    // ------------------------------------------------------------------ queries

    /// <summary>The grid. sortBy: taskCode (default), taskName, category, taskType, linkedAssetType, estimatedTime, skillRole, criticality, status, createdAt; sortDir: asc (default) or desc.</summary>
    private static async Task<IResult> GetTaskMastersAsync(
        ITaskMasterRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken,
        string? search = null,
        string? category = null,
        string? taskType = null,
        string? assetType = null,
        string? criticality = null,
        string? status = null,
        string? sortBy = null,
        string? sortDir = null,
        int page = 1,
        int pageSize = DefaultPageSize)
    {
        page = page < 1 ? 1 : page;
        pageSize = pageSize is < 1 or > MaxPageSize ? DefaultPageSize : pageSize;

        var query = new TaskMasterQuery(ClientOf(currentUser), search, category, taskType, assetType, criticality, status);
        var (items, total) = await repository.SearchAsync(query, sortBy, IsDescending(sortDir), page, pageSize, cancellationToken);

        return Results.Ok(new TaskMasterPageResponse(items.Select(TaskMasterResponse.FromEntity).ToList(), total, page, pageSize));
    }

    private static async Task<IResult> GetSummaryAsync(
        ITaskMasterRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken,
        string? search = null,
        string? category = null,
        string? taskType = null,
        string? assetType = null,
        string? criticality = null)
    {
        var query = new TaskMasterQuery(ClientOf(currentUser), search, category, taskType, assetType, criticality, null);
        return Results.Ok(await repository.GetSummaryAsync(query, cancellationToken));
    }

    /// <summary>Dropdown values: the standard lists merged with values already in use.</summary>
    private static async Task<IResult> GetFilterOptionsAsync(
        ITaskMasterRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var options = await repository.GetFilterOptionsAsync(ClientOf(currentUser), cancellationToken);

        return Results.Ok(new
        {
            options.Categories,
            options.TaskTypes,
            options.LinkedAssetTypes,
            options.SkillRoles,
            Criticalities = TaskMasterDefaults.Criticalities,
            Statuses = JobTemplateStatuses.All,
            Frequencies = TaskMasterDefaults.Frequencies,
            PpeOptions = TaskMasterDefaults.PpeOptions
        });
    }

    private static async Task<IResult> GetNextCodeAsync(
        ITaskMasterRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        return Results.Ok(new { taskCode = await repository.GetNextTaskCodeAsync(ClientOf(currentUser), cancellationToken) });
    }

    private static async Task<IResult> ExportAsync(
        ITaskMasterRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken,
        string? search = null,
        string? category = null,
        string? taskType = null,
        string? assetType = null,
        string? criticality = null,
        string? status = null,
        string? sortBy = null,
        string? sortDir = null)
    {
        var query = new TaskMasterQuery(ClientOf(currentUser), search, category, taskType, assetType, criticality, status);
        var (items, _) = await repository.SearchAsync(query, sortBy, IsDescending(sortDir), 1, int.MaxValue, cancellationToken);
        var csv = JobMasterEndpoints.Csv;

        var text = new StringBuilder();
        text.AppendLine("Task Code,Task Name,Category,Task Type,Linked Asset Type,Estimated Time (h),Skill / Role,Criticality,Status,Description");

        foreach (var t in items)
        {
            text.AppendLine(string.Join(',',
                csv(t.TaskCode),
                csv(t.TaskName),
                csv(t.Category),
                csv(t.TaskType),
                csv(t.LinkedAssetType),
                JobDuration.Format(t.EstimatedMinutes),
                csv(t.SkillRole),
                csv(t.Criticality),
                csv(t.Status),
                csv(t.Description)));
        }

        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(text.ToString())).ToArray();
        return Results.File(bytes, "text/csv", $"task-master-{DateTime.UtcNow:yyyyMMdd}.csv");
    }

    private static async Task<IResult> GetTaskMasterByIdAsync(
        string id,
        ITaskMasterRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var (task, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (task is null)
        {
            return error!;
        }

        await eventLogger.LogAsync(EntityName, task.Id, task.TaskCode, EventAction.Viewed, cancellationToken);

        return Results.Ok(TaskMasterResponse.FromEntity(task));
    }

    // ------------------------------------------------------------------ commands

    private static async Task<IResult> CreateTaskMasterAsync(
        SaveTaskMasterRequest request,
        ITaskMasterRepository repository,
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

        var code = string.IsNullOrWhiteSpace(request.TaskCode)
            ? await repository.GetNextTaskCodeAsync(clientId, cancellationToken)
            : request.TaskCode.Trim();

        if (await repository.CodeExistsAsync(clientId, code, null, cancellationToken))
        {
            return CodeTaken(code);
        }

        var task = new TaskMasterEntity
        {
            TaskCode = code,
            Status = JobTemplateStatuses.Normalize(request.Status) ?? JobTemplateStatuses.Active,
            ClientId = clientId,
            TenantId = user?.TenantId ?? request.TenantId,
            CreatedBy = user?.UserName ?? request.UserName,
            CreatedAt = DateTime.UtcNow,
            IsDeleted = false
        };

        request.ApplyTo(task);

        try
        {
            task = await repository.CreateAsync(task, cancellationToken);
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            return CodeTaken(code);
        }

        await eventLogger.LogAsync(EntityName, task.Id, task.TaskCode, EventAction.Created, cancellationToken);

        return Results.Created($"/api/task-masters/{task.Id}", TaskMasterResponse.FromEntity(task));
    }

    /// <summary>Full update. A blank TaskCode or Status keeps the current one.</summary>
    private static async Task<IResult> UpdateTaskMasterAsync(
        string id,
        SaveTaskMasterRequest request,
        ITaskMasterRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var (task, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (task is null)
        {
            return error!;
        }

        var errors = request.Validate();

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var code = string.IsNullOrWhiteSpace(request.TaskCode) ? task.TaskCode : request.TaskCode.Trim();

        if (!string.Equals(code, task.TaskCode, StringComparison.OrdinalIgnoreCase)
            && await repository.CodeExistsAsync(task.ClientId, code, task.Id, cancellationToken))
        {
            return CodeTaken(code);
        }

        task.TaskCode = code;
        request.ApplyTo(task);
        task.Status = JobTemplateStatuses.Normalize(request.Status) ?? task.Status;
        task.UpdatedBy = currentUser.GetCurrentUser()?.UserName ?? request.UserName;
        task.UpdatedAt = DateTime.UtcNow;

        try
        {
            if (!await repository.UpdateAsync(task.Id, task, cancellationToken))
            {
                return Results.NotFound();
            }
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            return CodeTaken(code);
        }

        await eventLogger.LogAsync(EntityName, task.Id, task.TaskCode, EventAction.Updated, cancellationToken);

        return Results.Ok(TaskMasterResponse.FromEntity(task));
    }

    private static async Task<IResult> UpdateStatusAsync(
        string id,
        UpdateTaskMasterStatusRequest request,
        ITaskMasterRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var status = JobTemplateStatuses.Normalize(request.Status);

        if (status is null)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["Status"] = [$"Status must be one of: {string.Join(", ", JobTemplateStatuses.All)}."]
            });
        }

        var (task, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (task is null)
        {
            return error!;
        }

        task.Status = status;
        task.UpdatedBy = currentUser.GetCurrentUser()?.UserName ?? request.UserName;
        task.UpdatedAt = DateTime.UtcNow;

        if (!await repository.UpdateAsync(task.Id, task, cancellationToken))
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(EntityName, task.Id, task.TaskCode, EventAction.Updated, cancellationToken);

        return Results.Ok(TaskMasterResponse.FromEntity(task));
    }

    /// <summary>The Copy action: a Draft copy with the next TSK code unless one is given.</summary>
    private static async Task<IResult> DuplicateTaskMasterAsync(
        string id,
        ITaskMasterRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken,
        DuplicateTaskMasterRequest? request = null)
    {
        var (source, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (source is null)
        {
            return error!;
        }

        var code = string.IsNullOrWhiteSpace(request?.TaskCode)
            ? await repository.GetNextTaskCodeAsync(source.ClientId, cancellationToken)
            : request.TaskCode.Trim();

        if (await repository.CodeExistsAsync(source.ClientId, code, null, cancellationToken))
        {
            return CodeTaken(code);
        }

        var copy = new TaskMasterEntity
        {
            TaskCode = code,
            TaskName = string.IsNullOrWhiteSpace(request?.TaskName) ? $"{source.TaskName} (Copy)" : request.TaskName.Trim(),
            Category = source.Category,
            TaskType = source.TaskType,
            LinkedAssetTypeId = source.LinkedAssetTypeId,
            LinkedAssetType = source.LinkedAssetType,
            Criticality = source.Criticality,
            CriticalityRank = source.CriticalityRank,
            EstimatedMinutes = source.EstimatedMinutes,
            SkillRole = source.SkillRole,
            Description = source.Description,
            ChecklistMasterId = source.ChecklistMasterId,
            Checklist = source.Checklist
                .Select(c => new JobTemplateChecklistItem { Sequence = c.Sequence, Item = c.Item, ResponseType = c.ResponseType, IsMandatory = c.IsMandatory })
                .ToList(),
            Tags = [.. source.Tags],
            Frequency = source.Frequency,
            TeamSize = source.TeamSize,
            RequiresDowntime = source.RequiresDowntime,
            CaptureOutput = source.CaptureOutput,
            RequirePhotoEvidence = source.RequirePhotoEvidence,
            RequiresApproval = source.RequiresApproval,
            PermitRequired = source.PermitRequired,
            ReferenceDocument = source.ReferenceDocument,
            WorkAid = source.WorkAid,
            SlaTargetMinutes = source.SlaTargetMinutes,
            Escalations = source.Escalations
                .Select(e => new TaskEscalation { Level = e.Level, AfterMinutes = e.AfterMinutes, EscalateTo = e.EscalateTo, Text = e.Text })
                .ToList(),
            Instructions = [.. source.Instructions],
            Ppe = [.. source.Ppe],
            Status = JobTemplateStatuses.Draft,
            ClientId = source.ClientId,
            TenantId = source.TenantId,
            CreatedBy = currentUser.GetCurrentUser()?.UserName ?? request?.UserName,
            CreatedAt = DateTime.UtcNow,
            IsDeleted = false
        };

        try
        {
            copy = await repository.CreateAsync(copy, cancellationToken);
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            return CodeTaken(code);
        }

        await eventLogger.LogAsync(EntityName, copy.Id, copy.TaskCode, EventAction.Created, cancellationToken);

        return Results.Created($"/api/task-masters/{copy.Id}", TaskMasterResponse.FromEntity(copy));
    }

    /// <summary>Soft delete. Templates that picked the task keep their own copy of it.</summary>
    private static async Task<IResult> DeleteTaskMasterAsync(
        string id,
        ITaskMasterRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var (task, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (task is null)
        {
            return error!;
        }

        if (!await repository.SoftDeleteAsync(task.Id, currentUser.GetCurrentUser()?.UserName, cancellationToken))
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(EntityName, task.Id, task.TaskCode, EventAction.Deleted, cancellationToken);

        return Results.NoContent();
    }

    private static async Task<IResult> BulkDeleteAsync(
        BulkDeleteTaskMastersRequest request,
        ITaskMasterRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        if (request.Ids is null || request.Ids.Count == 0)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["Ids"] = ["Select at least one task."] });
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

    private static bool IsDescending(string? sortDir) => string.Equals(sortDir, "desc", StringComparison.OrdinalIgnoreCase);

    private static async Task<(TaskMasterEntity? Task, IResult? Error)> LoadAsync(
        string id,
        ITaskMasterRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return (null, Results.BadRequest(new { message = "Invalid task id." }));
        }

        var task = await repository.GetByIdAsync(id, cancellationToken);
        var clientId = ClientOf(currentUser);

        if (task is null || task.IsDeleted || (!string.IsNullOrWhiteSpace(clientId) && task.ClientId != clientId))
        {
            return (null, Results.NotFound());
        }

        return (task, null);
    }

    private static IResult CodeTaken(string code) =>
        Results.Conflict(new { message = $"Task Code '{code}' is already in use." });
}
