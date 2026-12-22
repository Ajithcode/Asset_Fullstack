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
using ProcessMasterEntity = A360.Wip.Domain.Entities.ProcessMaster;

namespace A360.Wip.Api.Endpoints;

/// <summary>
/// Process Master API of the WIP / Operations module. Processes are scoped to the signed-in user's client.
/// A new process is Active unless the request says otherwise (the New Process dialog has no status field).
/// </summary>
public static class ProcessMasterEndpoints
{
    private const string EntityName = "ProcessMaster";
    private const int DefaultPageSize = 10;
    private const int MaxPageSize = 200;

    public static RouteGroupBuilder MapProcessMasterEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/process-masters")
            .WithTags("ProcessMasters");

        group.MapGet("", GetProcessMastersAsync).WithName("GetProcessMasters");
        group.MapGet("/summary", GetSummaryAsync).WithName("GetProcessMasterSummary");
        group.MapGet("/filter-options", GetFilterOptionsAsync).WithName("GetProcessMasterFilterOptions");
        group.MapGet("/next-code", GetNextCodeAsync).WithName("GetNextProcessMasterCode");
        group.MapGet("/export", ExportAsync).WithName("ExportProcessMasters");
        group.MapGet("/{id}", GetProcessMasterByIdAsync).WithName("GetProcessMasterById");

        group.MapPost("", CreateProcessMasterAsync).WithName("CreateProcessMaster");
        group.MapPut("/{id}", UpdateProcessMasterAsync).WithName("UpdateProcessMaster");
        group.MapPatch("/{id}/status", UpdateStatusAsync).WithName("UpdateProcessMasterStatus");
        group.MapPost("/{id}/duplicate", DuplicateProcessMasterAsync).WithName("DuplicateProcessMaster");
        group.MapDelete("/{id}", DeleteProcessMasterAsync).WithName("DeleteProcessMaster");
        group.MapPost("/bulk-delete", BulkDeleteAsync).WithName("BulkDeleteProcessMasters");

        return group;
    }

    // ------------------------------------------------------------------ queries

    /// <summary>The grid. sortBy: processCode (default), processName, category, operationType, linkedAssetType, estimatedDuration, stages, slaTarget, version, status, createdAt; sortDir: asc (default) or desc.</summary>
    private static async Task<IResult> GetProcessMastersAsync(
        IProcessMasterRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken,
        string? search = null,
        string? category = null,
        string? operationType = null,
        string? assetType = null,
        string? status = null,
        string? sortBy = null,
        string? sortDir = null,
        int page = 1,
        int pageSize = DefaultPageSize)
    {
        page = page < 1 ? 1 : page;
        pageSize = pageSize is < 1 or > MaxPageSize ? DefaultPageSize : pageSize;

        var query = new ProcessMasterQuery(ClientOf(currentUser), search, category, operationType, assetType, status);
        var (items, total) = await repository.SearchAsync(query, sortBy, IsDescending(sortDir), page, pageSize, cancellationToken);

        return Results.Ok(new ProcessMasterPageResponse(items.Select(ProcessMasterResponse.FromEntity).ToList(), total, page, pageSize));
    }

    /// <summary>The four cards: Total / Active / Draft / Inactive.</summary>
    private static async Task<IResult> GetSummaryAsync(
        IProcessMasterRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken,
        string? search = null,
        string? category = null,
        string? operationType = null,
        string? assetType = null)
    {
        var query = new ProcessMasterQuery(ClientOf(currentUser), search, category, operationType, assetType, null);
        return Results.Ok(await repository.GetSummaryAsync(query, cancellationToken));
    }

    /// <summary>Dropdown values: the standard lists merged with values already in use.</summary>
    private static async Task<IResult> GetFilterOptionsAsync(
        IProcessMasterRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var options = await repository.GetFilterOptionsAsync(ClientOf(currentUser), cancellationToken);

        return Results.Ok(new
        {
            options.Categories,
            options.OperationTypes,
            options.LinkedAssetTypes,
            Statuses = JobTemplateStatuses.All,
            Priorities = JobTemplatePriorities.All,
            Recurrences = ProcessMasterDefaults.Recurrences,
            Applicability = ProcessMasterDefaults.Applicability
        });
    }

    private static async Task<IResult> GetNextCodeAsync(
        IProcessMasterRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        return Results.Ok(new { processCode = await repository.GetNextProcessCodeAsync(ClientOf(currentUser), cancellationToken) });
    }

    private static async Task<IResult> ExportAsync(
        IProcessMasterRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken,
        string? search = null,
        string? category = null,
        string? operationType = null,
        string? assetType = null,
        string? status = null,
        string? sortBy = null,
        string? sortDir = null)
    {
        var query = new ProcessMasterQuery(ClientOf(currentUser), search, category, operationType, assetType, status);
        var (items, _) = await repository.SearchAsync(query, sortBy, IsDescending(sortDir), 1, int.MaxValue, cancellationToken);
        var csv = JobMasterEndpoints.Csv;

        string Hours(int minutes) => JobDuration.Hours(minutes).ToString(CultureInfo.InvariantCulture);

        var text = new StringBuilder();
        text.AppendLine("Process Code,Process Name,Category,Operation Type,Linked Asset Type,Est. Duration (h),No. of Stages,SLA Target (h),Version,Status,Description");

        foreach (var p in items)
        {
            text.AppendLine(string.Join(',',
                csv(p.ProcessCode),
                csv(p.ProcessName),
                csv(p.Category),
                csv(p.OperationType),
                csv(p.LinkedAssetType),
                Hours(p.EstimatedDurationMinutes),
                p.StageCount.ToString(CultureInfo.InvariantCulture),
                Hours(p.SlaTargetMinutes),
                csv(p.Version),
                csv(p.Status),
                csv(p.Description)));
        }

        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(text.ToString())).ToArray();
        return Results.File(bytes, "text/csv", $"process-master-{DateTime.UtcNow:yyyyMMdd}.csv");
    }

    private static async Task<IResult> GetProcessMasterByIdAsync(
        string id,
        IProcessMasterRepository repository,
        IProcessStageRepository stages,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var (process, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (process is null)
        {
            return error!;
        }

        await eventLogger.LogAsync(EntityName, process.Id, process.ProcessCode, EventAction.Viewed, cancellationToken);

        // Detail sidebar: tasks and approval levels over the process's stages.
        var processStages = await stages.GetByProcessAsync(process.Id, cancellationToken);

        return Results.Ok(ProcessMasterResponse.FromEntity(process) with
        {
            TotalTasks = processStages.Sum(s => s.Tasks.Count),
            ApprovalLevels = processStages.SelectMany(s => s.Approvers).Select(a => a.Level).DefaultIfEmpty(0).Max()
        });
    }

    // ------------------------------------------------------------------ commands

    private static async Task<IResult> CreateProcessMasterAsync(
        SaveProcessMasterRequest request,
        IProcessMasterRepository repository,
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

        var code = string.IsNullOrWhiteSpace(request.ProcessCode)
            ? await repository.GetNextProcessCodeAsync(clientId, cancellationToken)
            : request.ProcessCode.Trim();

        if (await repository.CodeExistsAsync(clientId, code, null, cancellationToken))
        {
            return CodeTaken(code);
        }

        var process = new ProcessMasterEntity
        {
            ProcessCode = code,
            Status = JobTemplateStatuses.Normalize(request.Status) ?? JobTemplateStatuses.Active,
            ClientId = clientId,
            TenantId = user?.TenantId ?? request.TenantId,
            CreatedBy = user?.UserName ?? request.UserName,
            CreatedAt = DateTime.UtcNow,
            IsDeleted = false
        };

        request.ApplyTo(process);

        try
        {
            process = await repository.CreateAsync(process, cancellationToken);
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            return CodeTaken(code);
        }

        await eventLogger.LogAsync(EntityName, process.Id, process.ProcessCode, EventAction.Created, cancellationToken);

        return Results.Created($"/api/process-masters/{process.Id}", ProcessMasterResponse.FromEntity(process));
    }

    /// <summary>Full update. A blank ProcessCode, Version or Status keeps the current one.</summary>
    private static async Task<IResult> UpdateProcessMasterAsync(
        string id,
        SaveProcessMasterRequest request,
        IProcessMasterRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var (process, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (process is null)
        {
            return error!;
        }

        var errors = request.Validate();

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var code = string.IsNullOrWhiteSpace(request.ProcessCode) ? process.ProcessCode : request.ProcessCode.Trim();

        if (!string.Equals(code, process.ProcessCode, StringComparison.OrdinalIgnoreCase)
            && await repository.CodeExistsAsync(process.ClientId, code, process.Id, cancellationToken))
        {
            return CodeTaken(code);
        }

        process.ProcessCode = code;
        request.ApplyTo(process);
        process.Status = JobTemplateStatuses.Normalize(request.Status) ?? process.Status;
        process.UpdatedBy = currentUser.GetCurrentUser()?.UserName ?? request.UserName;
        process.UpdatedAt = DateTime.UtcNow;

        try
        {
            if (!await repository.UpdateAsync(process.Id, process, cancellationToken))
            {
                return Results.NotFound();
            }
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            return CodeTaken(code);
        }

        await eventLogger.LogAsync(EntityName, process.Id, process.ProcessCode, EventAction.Updated, cancellationToken);

        return Results.Ok(ProcessMasterResponse.FromEntity(process));
    }

    private static async Task<IResult> UpdateStatusAsync(
        string id,
        UpdateProcessMasterStatusRequest request,
        IProcessMasterRepository repository,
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

        var (process, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (process is null)
        {
            return error!;
        }

        process.Status = status;
        process.UpdatedBy = currentUser.GetCurrentUser()?.UserName ?? request.UserName;
        process.UpdatedAt = DateTime.UtcNow;

        if (!await repository.UpdateAsync(process.Id, process, cancellationToken))
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(EntityName, process.Id, process.ProcessCode, EventAction.Updated, cancellationToken);

        return Results.Ok(ProcessMasterResponse.FromEntity(process));
    }

    /// <summary>The Copy action: a Draft copy at v1.0 with the next PRC code unless one is given.</summary>
    private static async Task<IResult> DuplicateProcessMasterAsync(
        string id,
        IProcessMasterRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken,
        DuplicateProcessMasterRequest? request = null)
    {
        var (source, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (source is null)
        {
            return error!;
        }

        var code = string.IsNullOrWhiteSpace(request?.ProcessCode)
            ? await repository.GetNextProcessCodeAsync(source.ClientId, cancellationToken)
            : request.ProcessCode.Trim();

        if (await repository.CodeExistsAsync(source.ClientId, code, null, cancellationToken))
        {
            return CodeTaken(code);
        }

        var copy = new ProcessMasterEntity
        {
            ProcessCode = code,
            ProcessName = string.IsNullOrWhiteSpace(request?.ProcessName) ? $"{source.ProcessName} (Copy)" : request.ProcessName.Trim(),
            Category = source.Category,
            OperationType = source.OperationType,
            LinkedAssetTypeId = source.LinkedAssetTypeId,
            LinkedAssetType = source.LinkedAssetType,
            EstimatedDurationMinutes = source.EstimatedDurationMinutes,
            SlaTargetMinutes = source.SlaTargetMinutes,
            Version = ProcessMasterDefaults.FirstVersion,
            StageCount = 0,
            Description = source.Description,
            Priority = source.Priority,
            Recurrence = source.Recurrence,
            IsStageBased = source.IsStageBased,
            EnforceTaskCompletion = source.EnforceTaskCompletion,
            AutoCreateJobOrder = source.AutoCreateJobOrder,
            RequireMaterialIssue = source.RequireMaterialIssue,
            CaptureOutput = source.CaptureOutput,
            RequireQc = source.RequireQc,
            Applicability = [.. source.Applicability],
            ApplicabilityOther = source.ApplicabilityOther,
            Tags = [.. source.Tags],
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

        await eventLogger.LogAsync(EntityName, copy.Id, copy.ProcessCode, EventAction.Created, cancellationToken);

        return Results.Created($"/api/process-masters/{copy.Id}", ProcessMasterResponse.FromEntity(copy));
    }

    private static async Task<IResult> DeleteProcessMasterAsync(
        string id,
        IProcessMasterRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var (process, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (process is null)
        {
            return error!;
        }

        if (!await repository.SoftDeleteAsync(process.Id, currentUser.GetCurrentUser()?.UserName, cancellationToken))
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(EntityName, process.Id, process.ProcessCode, EventAction.Deleted, cancellationToken);

        return Results.NoContent();
    }

    private static async Task<IResult> BulkDeleteAsync(
        BulkDeleteProcessMastersRequest request,
        IProcessMasterRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        if (request.Ids is null || request.Ids.Count == 0)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["Ids"] = ["Select at least one process."] });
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

    private static async Task<(ProcessMasterEntity? Process, IResult? Error)> LoadAsync(
        string id,
        IProcessMasterRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return (null, Results.BadRequest(new { message = "Invalid process id." }));
        }

        var process = await repository.GetByIdAsync(id, cancellationToken);
        var clientId = ClientOf(currentUser);

        if (process is null || process.IsDeleted || (!string.IsNullOrWhiteSpace(clientId) && process.ClientId != clientId))
        {
            return (null, Results.NotFound());
        }

        return (process, null);
    }

    private static IResult CodeTaken(string code) =>
        Results.Conflict(new { message = $"Process Code '{code}' is already in use." });
}
