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
using ProcessStageEntity = A360.Wip.Domain.Entities.ProcessStage;

namespace A360.Wip.Api.Endpoints;

/// <summary>
/// Process Stage / Routing API of the WIP / Operations module. Every stage belongs to one Process Master;
/// its No. of Stages is kept in step here. A new stage is Active unless the request says otherwise.
/// </summary>
public static class ProcessStageEndpoints
{
    private const string EntityName = "ProcessStage";
    private const int DefaultPageSize = 10;
    private const int MaxPageSize = 200;

    public static RouteGroupBuilder MapProcessStageEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/process-stages")
            .WithTags("ProcessStages");

        group.MapGet("", GetStagesAsync).WithName("GetProcessStages");
        group.MapGet("/summary", GetSummaryAsync).WithName("GetProcessStageSummary");
        group.MapGet("/filter-options", GetFilterOptionsAsync).WithName("GetProcessStageFilterOptions");
        group.MapGet("/next-stage-no", GetNextStageNoAsync).WithName("GetNextProcessStageNo");
        group.MapGet("/flow", GetFlowAsync).WithName("GetProcessFlow");
        group.MapGet("/export", ExportAsync).WithName("ExportProcessStages");
        group.MapGet("/{id}", GetStageByIdAsync).WithName("GetProcessStageById");
        group.MapGet("/{id}/history", GetHistoryAsync).WithName("GetProcessStageHistory");

        group.MapPost("", CreateStageAsync).WithName("CreateProcessStage");
        group.MapPut("/{id}", UpdateStageAsync).WithName("UpdateProcessStage");
        group.MapPatch("/{id}/status", UpdateStatusAsync).WithName("UpdateProcessStageStatus");
        group.MapPost("/{id}/duplicate", DuplicateStageAsync).WithName("DuplicateProcessStage");
        group.MapDelete("/{id}", DeleteStageAsync).WithName("DeleteProcessStage");
        group.MapPost("/bulk-delete", BulkDeleteAsync).WithName("BulkDeleteProcessStages");

        return group;
    }

    // ------------------------------------------------------------------ queries

    /// <summary>The grid. sortBy: sequence (default), stageNo, stageName, stageType, plannedDuration, status, createdAt.</summary>
    private static async Task<IResult> GetStagesAsync(
        IProcessStageRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken,
        string? processId = null,
        string? search = null,
        string? stageType = null,
        string? status = null,
        string? sortBy = null,
        string? sortDir = null,
        int page = 1,
        int pageSize = DefaultPageSize)
    {
        page = page < 1 ? 1 : page;
        pageSize = pageSize is < 1 or > MaxPageSize ? DefaultPageSize : pageSize;

        var query = new ProcessStageQuery(ClientOf(currentUser), processId, search, stageType, status);
        var (items, total) = await repository.SearchAsync(query, sortBy, IsDescending(sortDir), page, pageSize, cancellationToken);

        return Results.Ok(new ProcessStagePageResponse(items.Select(ProcessStageResponse.FromEntity).ToList(), total, page, pageSize));
    }

    /// <summary>The cards: Processes / Stages / Routing Rules / Active / Inactive (and Draft). processId narrows the stage counts.</summary>
    private static async Task<IResult> GetSummaryAsync(
        IProcessStageRepository repository,
        IProcessMasterRepository processes,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken,
        string? processId = null,
        string? search = null,
        string? stageType = null)
    {
        var clientId = ClientOf(currentUser);
        var stages = await repository.GetSummaryAsync(new ProcessStageQuery(clientId, processId, search, stageType, null), cancellationToken);
        var processCount = await processes.GetSummaryAsync(new ProcessMasterQuery(clientId, null, null, null, null, null), cancellationToken);

        return Results.Ok(new ProcessStageSummaryResponse(processCount.Total, stages.Stages, stages.RoutingRules, stages.Active, stages.Inactive, stages.Draft));
    }

    /// <summary>Dropdown values, including the processes for the Process filter.</summary>
    private static async Task<IResult> GetFilterOptionsAsync(
        IProcessMasterRepository processes,
        IProcessStageRepository stages,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var (items, _) = await processes.SearchAsync(
            new ProcessMasterQuery(ClientOf(currentUser), null, null, null, null, null), "processCode", false, 1, MaxPageSize, cancellationToken);
        var rolesInUse = await stages.GetOwnerRolesAsync(ClientOf(currentUser), cancellationToken);

        return Results.Ok(new
        {
            Processes = items.Select(p => new { p.Id, p.ProcessCode, p.ProcessName, Label = $"{p.ProcessCode} – {p.ProcessName}", p.Status }),
            StageTypes = ProcessStageDefaults.StageTypes,
            RoutingTypes = StageRoutingTypes.All,
            RoutingModes = StageRoutingTypes.All.Select(t => new { Value = t, Label = StageRoutingTypes.Label(t) }),
            OwnerRoles = ProcessStageDefaults.OwnerRoles.Concat(rolesInUse).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            RuleOperators = ProcessStageDefaults.RuleOperators,
            NotificationEvents = ProcessStageDefaults.NotificationEvents,
            NotificationChannels = ProcessStageDefaults.NotificationChannels,
            Statuses = JobTemplateStatuses.All
        });
    }

    /// <summary>What the Add Stage dialog pre-fills: the next STG-NN and the next sequence of the process.</summary>
    private static async Task<IResult> GetNextStageNoAsync(
        string? processId,
        IProcessStageRepository repository,
        IProcessMasterRepository processes,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var (process, error) = await LoadProcessAsync(processId, processes, currentUser, cancellationToken);

        if (process is null)
        {
            return error!;
        }

        return Results.Ok(new
        {
            stageNo = await repository.GetNextStageNoAsync(process.Id, cancellationToken),
            sequence = await repository.GetNextSequenceAsync(process.Id, cancellationToken)
        });
    }

    /// <summary>The Process Flow &amp; Routing diagram of one process.</summary>
    private static async Task<IResult> GetFlowAsync(
        string? processId,
        IProcessStageRepository repository,
        IProcessMasterRepository processes,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var (process, error) = await LoadProcessAsync(processId, processes, currentUser, cancellationToken);

        if (process is null)
        {
            return error!;
        }

        var stages = await repository.GetByProcessAsync(process.Id, cancellationToken);

        var nodes = stages.Select(s => new ProcessFlowNode(
            s.Id,
            s.StageNo,
            s.StageName,
            s.StageType,
            s.Sequence,
            s.Status,
            s.RoutingType,
            RoutesOf(s))).ToList();

        return Results.Ok(new ProcessFlowResponse(process.Id, process.ProcessCode, process.ProcessName, nodes));
    }

    private static async Task<IResult> ExportAsync(
        IProcessStageRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken,
        string? processId = null,
        string? search = null,
        string? stageType = null,
        string? status = null,
        string? sortBy = null,
        string? sortDir = null)
    {
        var query = new ProcessStageQuery(ClientOf(currentUser), processId, search, stageType, status);
        var (items, _) = await repository.SearchAsync(query, sortBy, IsDescending(sortDir), 1, int.MaxValue, cancellationToken);
        var csv = JobMasterEndpoints.Csv;

        var text = new StringBuilder();
        text.AppendLine("Process Code,Process Name,Stage No.,Stage Name,Stage Type,Sequence,Planned Duration (h),Owner Role,Entry Criteria,Exit Criteria,Next Stage (Routing),SLA Target,Status");

        foreach (var s in items)
        {
            text.AppendLine(string.Join(',',
                csv(s.ProcessCode),
                csv(s.ProcessName),
                csv(s.StageNo),
                csv(s.StageName),
                csv(s.StageType),
                s.Sequence,
                JobDuration.Format(s.PlannedDurationMinutes),
                csv(s.OwnerRole),
                csv(s.EntryCriteria),
                csv(s.ExitCriteria),
                csv(ProcessStageResponse.NextLabel(s)),
                JobDuration.Format(s.SlaTargetMinutes),
                csv(s.Status)));
        }

        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(text.ToString())).ToArray();
        return Results.File(bytes, "text/csv", $"process-stages-{DateTime.UtcNow:yyyyMMdd}.csv");
    }

    private static async Task<IResult> GetStageByIdAsync(
        string id,
        IProcessStageRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var (stage, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (stage is null)
        {
            return error!;
        }

        await eventLogger.LogAsync(EntityName, stage.Id, stage.StageNo, EventAction.Viewed, cancellationToken);

        return Results.Ok(ProcessStageResponse.FromEntity(stage));
    }

    /// <summary>The History tab, newest first.</summary>
    private static async Task<IResult> GetHistoryAsync(
        string id,
        IProcessStageRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var (stage, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (stage is null)
        {
            return error!;
        }

        var history = stage.History
            .OrderByDescending(h => h.ChangedAt)
            .Select(h => new StageHistoryDto(h.Action, h.Notes, h.ChangedBy, h.ChangedAt))
            .ToList();

        return Results.Ok(new StageHistoryResponse(stage.Id, stage.StageNo, history));
    }

    // ------------------------------------------------------------------ commands

    private static async Task<IResult> CreateStageAsync(
        SaveProcessStageRequest request,
        IProcessStageRepository repository,
        IProcessMasterRepository processes,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var errors = request.Validate(isCreate: true);

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var (process, error) = await LoadProcessAsync(request.ProcessMasterId, processes, currentUser, cancellationToken);

        if (process is null)
        {
            return error!;
        }

        var user = currentUser.GetCurrentUser();
        var userName = user?.UserName ?? request.UserName;

        var stageNo = string.IsNullOrWhiteSpace(request.StageNo)
            ? await repository.GetNextStageNoAsync(process.Id, cancellationToken)
            : request.StageNo.Trim();

        var sequence = request.Sequence ?? await repository.GetNextSequenceAsync(process.Id, cancellationToken);

        if (await TakenAsync(repository, process.Id, stageNo, sequence, null, cancellationToken) is { } taken)
        {
            return taken;
        }

        var stage = new ProcessStageEntity
        {
            ProcessMasterId = process.Id,
            ProcessCode = process.ProcessCode,
            ProcessName = process.ProcessName,
            StageNo = stageNo,
            Sequence = sequence,
            Status = JobTemplateStatuses.Normalize(request.Status) ?? JobTemplateStatuses.Active,
            ClientId = process.ClientId ?? user?.ClientId ?? request.ClientId,
            TenantId = process.TenantId ?? user?.TenantId ?? request.TenantId,
            CreatedBy = userName,
            CreatedAt = DateTime.UtcNow,
            IsDeleted = false
        };

        request.ApplyTo(stage);

        var siblings = await repository.GetByProcessAsync(process.Id, cancellationToken);

        if (ApplyRouting(stage, request, siblings) is { } routingErrors)
        {
            return Results.ValidationProblem(routingErrors);
        }

        AddHistory(stage, "Created", null, userName);

        try
        {
            stage = await repository.CreateAsync(stage, cancellationToken);
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            return Results.Conflict(new { message = $"Stage No. '{stageNo}' or sequence {sequence} is already used in {process.ProcessCode}." });
        }

        await SyncStageCountAsync(process.Id, repository, processes, cancellationToken);
        await eventLogger.LogAsync(EntityName, stage.Id, stage.StageNo, EventAction.Created, cancellationToken);

        return Results.Created($"/api/process-stages/{stage.Id}", ProcessStageResponse.FromEntity(stage));
    }

    /// <summary>The stage page's Save. A blank StageNo, Status or RoutingType keeps the current one; the process cannot change.</summary>
    private static async Task<IResult> UpdateStageAsync(
        string id,
        SaveProcessStageRequest request,
        IProcessStageRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var (stage, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (stage is null)
        {
            return error!;
        }

        var errors = request.Validate(isCreate: false);

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var userName = currentUser.GetCurrentUser()?.UserName ?? request.UserName;
        var stageNo = string.IsNullOrWhiteSpace(request.StageNo) ? stage.StageNo : request.StageNo.Trim();
        var sequence = request.Sequence ?? stage.Sequence;

        if (await TakenAsync(repository, stage.ProcessMasterId, stageNo, sequence, stage.Id, cancellationToken) is { } taken)
        {
            return taken;
        }

        var renamed = !string.Equals(stageNo, stage.StageNo, StringComparison.Ordinal)
            || !string.Equals(request.StageName?.Trim(), stage.StageName, StringComparison.Ordinal);

        stage.StageNo = stageNo;
        stage.Sequence = sequence;
        request.ApplyTo(stage);

        var siblings = await repository.GetByProcessAsync(stage.ProcessMasterId, cancellationToken);

        if (ApplyRouting(stage, request, siblings) is { } routingErrors)
        {
            return Results.ValidationProblem(routingErrors);
        }

        stage.Status = JobTemplateStatuses.Normalize(request.Status) ?? stage.Status;
        stage.UpdatedBy = userName;
        stage.UpdatedAt = DateTime.UtcNow;
        AddHistory(stage, "Updated", null, userName);

        try
        {
            if (!await repository.UpdateAsync(stage.Id, stage, cancellationToken))
            {
                return Results.NotFound();
            }
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            return Results.Conflict(new { message = $"Stage No. '{stageNo}' or sequence {sequence} is already used in this process." });
        }

        if (renamed)
        {
            await RefreshRoutesToAsync(stage, repository, cancellationToken);
        }

        await eventLogger.LogAsync(EntityName, stage.Id, stage.StageNo, EventAction.Updated, cancellationToken);

        return Results.Ok(ProcessStageResponse.FromEntity(stage));
    }

    /// <summary>Deactivate / Activate.</summary>
    private static async Task<IResult> UpdateStatusAsync(
        string id,
        UpdateProcessStageStatusRequest request,
        IProcessStageRepository repository,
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

        var (stage, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (stage is null)
        {
            return error!;
        }

        var userName = currentUser.GetCurrentUser()?.UserName ?? request.UserName;

        if (!string.Equals(stage.Status, status, StringComparison.Ordinal))
        {
            AddHistory(stage, "Status changed", $"{stage.Status} → {status}", userName);
        }

        stage.Status = status;
        stage.UpdatedBy = userName;
        stage.UpdatedAt = DateTime.UtcNow;

        if (!await repository.UpdateAsync(stage.Id, stage, cancellationToken))
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(EntityName, stage.Id, stage.StageNo, EventAction.Updated, cancellationToken);

        return Results.Ok(ProcessStageResponse.FromEntity(stage));
    }

    /// <summary>
    /// Clone Stage: a Draft copy with the next STG-NN, placed last. Routing is kept only when cloned within the
    /// same process; into another process the copy ends the flow until its routing is set.
    /// </summary>
    private static async Task<IResult> DuplicateStageAsync(
        string id,
        IProcessStageRepository repository,
        IProcessMasterRepository processes,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken,
        DuplicateProcessStageRequest? request = null)
    {
        var (source, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (source is null)
        {
            return error!;
        }

        var (process, processError) = await LoadProcessAsync(request?.ProcessMasterId ?? source.ProcessMasterId, processes, currentUser, cancellationToken);

        if (process is null)
        {
            return processError!;
        }

        var sameProcess = process.Id == source.ProcessMasterId;
        var userName = currentUser.GetCurrentUser()?.UserName ?? request?.UserName;

        var copy = new ProcessStageEntity
        {
            ProcessMasterId = process.Id,
            ProcessCode = process.ProcessCode,
            ProcessName = process.ProcessName,
            StageNo = await repository.GetNextStageNoAsync(process.Id, cancellationToken),
            StageName = string.IsNullOrWhiteSpace(request?.StageName) ? $"{source.StageName} (Copy)" : request.StageName.Trim(),
            StageType = source.StageType,
            Sequence = await repository.GetNextSequenceAsync(process.Id, cancellationToken),
            PlannedDurationMinutes = source.PlannedDurationMinutes,
            OwnerRole = source.OwnerRole,
            Description = source.Description,
            Tags = [.. source.Tags],
            EntryCriteria = source.EntryCriteria,
            EntryConditions = source.EntryConditions.Select(c => new StageCondition { Text = c.Text, IsMandatory = c.IsMandatory }).ToList(),
            ExitCriteria = source.ExitCriteria,
            ExitConditions = source.ExitConditions.Select(c => new StageCondition { Text = c.Text, IsMandatory = c.IsMandatory }).ToList(),
            RoutingType = sameProcess ? source.RoutingType : StageRoutingTypes.End,
            NextStageId = sameProcess ? source.NextStageId : null,
            NextStageNo = sameProcess ? source.NextStageNo : null,
            NextStageName = sameProcess ? source.NextStageName : null,
            RoutingRules = sameProcess
                ? source.RoutingRules.Select(r => new StageRoutingRule
                {
                    Sequence = r.Sequence, Label = r.Label, Field = r.Field, Operator = r.Operator, Value = r.Value,
                    NextStageId = r.NextStageId, NextStageNo = r.NextStageNo, NextStageName = r.NextStageName, IsDefault = r.IsDefault
                }).ToList()
                : [],
            ApprovalFlowId = source.ApprovalFlowId,
            ApprovalFlowName = source.ApprovalFlowName,
            RequiresApproval = source.RequiresApproval,
            Approvers = source.Approvers.Select(a => new StageApprover { Level = a.Level, Role = a.Role, UserId = a.UserId, UserName = a.UserName }).ToList(),
            Tasks = source.Tasks.Select(t => new StageTask
            {
                Sequence = t.Sequence, TaskMasterId = t.TaskMasterId, TaskCode = t.TaskCode, TaskName = t.TaskName,
                EstimatedMinutes = t.EstimatedMinutes, IsMandatory = t.IsMandatory
            }).ToList(),
            ChecklistMasterId = source.ChecklistMasterId,
            Checklist = source.Checklist
                .Select(c => new JobTemplateChecklistItem { Sequence = c.Sequence, Item = c.Item, ResponseType = c.ResponseType, IsMandatory = c.IsMandatory })
                .ToList(),
            Notifications = source.Notifications.Select(n => new StageNotification
            {
                Event = n.Event, Recipients = [.. n.Recipients], Channels = [.. n.Channels], IsEnabled = n.IsEnabled
            }).ToList(),
            SlaTargetMinutes = source.SlaTargetMinutes,
            Escalations = source.Escalations.Select(e => new StageEscalation { Level = e.Level, AfterMinutes = e.AfterMinutes, EscalateTo = e.EscalateTo }).ToList(),
            Status = JobTemplateStatuses.Draft,
            ClientId = process.ClientId,
            TenantId = process.TenantId,
            CreatedBy = userName,
            CreatedAt = DateTime.UtcNow,
            IsDeleted = false
        };

        AddHistory(copy, "Created", $"Cloned from {source.ProcessCode} {source.StageNo}", userName);

        try
        {
            copy = await repository.CreateAsync(copy, cancellationToken);
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            return Results.Conflict(new { message = "Another stage was added at the same time. Try again." });
        }

        await SyncStageCountAsync(process.Id, repository, processes, cancellationToken);
        await eventLogger.LogAsync(EntityName, copy.Id, copy.StageNo, EventAction.Created, cancellationToken);

        return Results.Created($"/api/process-stages/{copy.Id}", ProcessStageResponse.FromEntity(copy));
    }

    /// <summary>Soft delete. Refused while another stage routes to this one.</summary>
    private static async Task<IResult> DeleteStageAsync(
        string id,
        IProcessStageRepository repository,
        IProcessMasterRepository processes,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var (stage, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (stage is null)
        {
            return error!;
        }

        var routedFrom = await repository.GetRoutingToAsync(stage.Id, cancellationToken);

        if (routedFrom.Count > 0)
        {
            return Results.Conflict(new
            {
                message = $"{stage.StageNo} cannot be deleted: {string.Join(", ", routedFrom.Select(s => s.StageNo))} route to it. Change their routing first."
            });
        }

        if (!await repository.SoftDeleteAsync(stage.Id, currentUser.GetCurrentUser()?.UserName, cancellationToken))
        {
            return Results.NotFound();
        }

        await SyncStageCountAsync(stage.ProcessMasterId, repository, processes, cancellationToken);
        await eventLogger.LogAsync(EntityName, stage.Id, stage.StageNo, EventAction.Deleted, cancellationToken);

        return Results.NoContent();
    }

    /// <summary>Deletes the selected stages, except any that a stage left outside the selection still routes to.</summary>
    private static async Task<IResult> BulkDeleteAsync(
        BulkDeleteProcessStagesRequest request,
        IProcessStageRepository repository,
        IProcessMasterRepository processes,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        if (request.Ids is null || request.Ids.Count == 0)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["Ids"] = ["Select at least one stage."] });
        }

        var stages = new Dictionary<string, ProcessStageEntity>();

        foreach (var stageId in request.Ids.Where(MongoObjectId.IsValid).Distinct())
        {
            var (stage, _) = await LoadAsync(stageId, repository, currentUser, cancellationToken);

            if (stage is not null)
            {
                stages[stage.Id] = stage;
            }
        }

        var routedTo = new Dictionary<string, IReadOnlyList<ProcessStageEntity>>();

        foreach (var stage in stages.Values)
        {
            routedTo[stage.Id] = await repository.GetRoutingToAsync(stage.Id, cancellationToken);
        }

        // A stage can go only if everything routing to it goes too. Dropping one stage can block another
        // (its routes then stay), so repeat until the selection no longer changes.
        var deletable = stages.Keys.ToHashSet();
        var blocked = new List<object>();
        bool changed;

        do
        {
            changed = false;

            foreach (var stageId in deletable.ToList())
            {
                var routedFrom = routedTo[stageId].Where(s => !deletable.Contains(s.Id)).ToList();

                if (routedFrom.Count > 0)
                {
                    deletable.Remove(stageId);
                    blocked.Add(new { Id = stageId, stages[stageId].StageNo, routedFrom = routedFrom.Select(s => s.StageNo) });
                    changed = true;
                }
            }
        }
        while (changed);

        var processIds = deletable.Select(id => stages[id].ProcessMasterId).ToHashSet();

        var deleted = await repository.SoftDeleteManyAsync(
            deletable.ToList(),
            ClientOf(currentUser),
            currentUser.GetCurrentUser()?.UserName ?? request.UserName,
            cancellationToken);

        foreach (var processId in processIds)
        {
            await SyncStageCountAsync(processId, repository, processes, cancellationToken);
        }

        return Results.Ok(new { deleted, blocked });
    }

    // ------------------------------------------------------------------ routing

    /// <summary>
    /// Sets the routing from the request, resolving targets among the process's other stages.
    /// A request without RoutingType leaves the routing as it is (a new stage then ends the flow).
    /// </summary>
    private static Dictionary<string, string[]>? ApplyRouting(
        ProcessStageEntity stage,
        SaveProcessStageRequest request,
        IReadOnlyList<ProcessStageEntity> siblings)
    {
        var type = StageRoutingTypes.Normalize(request.RoutingType);

        if (type is null)
        {
            return null;
        }

        var targets = siblings.Where(s => s.Id != stage.Id).ToDictionary(s => s.Id);

        ProcessStageEntity? Target(string? targetId) =>
            targetId is not null && targets.TryGetValue(targetId.Trim(), out var target) ? target : null;

        static Dictionary<string, string[]> Error(string field, string message) => new() { [field] = [message] };

        stage.RoutingType = type;
        stage.NextStageId = null;
        stage.NextStageNo = null;
        stage.NextStageName = null;
        stage.RoutingRules = [];

        switch (type)
        {
            case StageRoutingTypes.Auto:
            case StageRoutingTypes.Approval:
                if (Target(request.NextStageId) is not { } next)
                {
                    return Error("NextStageId", "Choose the next stage: another stage of the same process.");
                }

                stage.NextStageId = next.Id;
                stage.NextStageNo = next.StageNo;
                stage.NextStageName = next.StageName;
                return null;

            case StageRoutingTypes.Conditional:
                if (request.RoutingRules is not { Count: > 0 })
                {
                    return Error("RoutingRules", "Add at least one routing rule.");
                }

                var rules = new List<StageRoutingRule>();

                foreach (var (rule, index) in request.RoutingRules.Select((r, i) => (r, i)))
                {
                    if (Target(rule.NextStageId) is not { } ruleTarget)
                    {
                        return Error("RoutingRules", $"Rule {index + 1}: choose a next stage of the same process.");
                    }

                    rules.Add(new StageRoutingRule
                    {
                        Sequence = rule.Sequence ?? index + 1,
                        Label = SaveProcessStageRequest.Clean(rule.Label),
                        Field = SaveProcessStageRequest.Clean(rule.Field),
                        Operator = SaveProcessStageRequest.Clean(rule.Operator),
                        Value = SaveProcessStageRequest.Clean(rule.Value),
                        NextStageId = ruleTarget.Id,
                        NextStageNo = ruleTarget.StageNo,
                        NextStageName = ruleTarget.StageName,
                        IsDefault = rule.IsDefault ?? false
                    });
                }

                stage.RoutingRules = rules.OrderBy(r => r.Sequence).ToList();
                return null;

            default:
                return null;
        }
    }

    private static List<ProcessFlowRoute> RoutesOf(ProcessStageEntity s) => s.RoutingType switch
    {
        StageRoutingTypes.Auto when s.NextStageId is not null => [new ProcessFlowRoute(s.NextStageId, s.NextStageNo, "Auto")],
        StageRoutingTypes.Approval when s.NextStageId is not null => [new ProcessFlowRoute(s.NextStageId, s.NextStageNo, "After Approval")],
        StageRoutingTypes.Conditional => s.RoutingRules
            .Where(r => r.NextStageId is not null)
            .Select(r => new ProcessFlowRoute(r.NextStageId!, r.NextStageNo, r.IsDefault ? r.Label ?? "Default" : r.Label ?? "Conditional"))
            .ToList(),
        _ => []
    };

    /// <summary>Keeps the stage number and name copied into other stages' routing current after a rename.</summary>
    private static async Task RefreshRoutesToAsync(ProcessStageEntity stage, IProcessStageRepository repository, CancellationToken cancellationToken)
    {
        foreach (var source in await repository.GetRoutingToAsync(stage.Id, cancellationToken))
        {
            if (source.NextStageId == stage.Id)
            {
                source.NextStageNo = stage.StageNo;
                source.NextStageName = stage.StageName;
            }

            foreach (var rule in source.RoutingRules.Where(r => r.NextStageId == stage.Id))
            {
                rule.NextStageNo = stage.StageNo;
                rule.NextStageName = stage.StageName;
            }

            await repository.UpdateAsync(source.Id, source, cancellationToken);
        }
    }

    // ------------------------------------------------------------------ helpers

    private static async Task SyncStageCountAsync(
        string processMasterId,
        IProcessStageRepository repository,
        IProcessMasterRepository processes,
        CancellationToken cancellationToken)
    {
        var count = await repository.CountByProcessAsync(processMasterId, cancellationToken);
        await processes.SetStageCountAsync(processMasterId, count, cancellationToken);
    }

    private static async Task<IResult?> TakenAsync(
        IProcessStageRepository repository,
        string processMasterId,
        string stageNo,
        int sequence,
        string? excludeId,
        CancellationToken cancellationToken)
    {
        if (await repository.StageNoExistsAsync(processMasterId, stageNo, excludeId, cancellationToken))
        {
            return Results.Conflict(new { message = $"Stage No. '{stageNo}' is already used in this process." });
        }

        if (await repository.SequenceExistsAsync(processMasterId, sequence, excludeId, cancellationToken))
        {
            return Results.Conflict(new { message = $"Sequence {sequence} is already used in this process." });
        }

        return null;
    }

    private static void AddHistory(ProcessStageEntity stage, string action, string? notes, string? userName) =>
        stage.History.Add(new StageHistoryEntry { Action = action, Notes = notes, ChangedBy = userName, ChangedAt = DateTime.UtcNow });

    private static string? ClientOf(ICurrentUserAccessor currentUser) => currentUser.GetCurrentUser()?.ClientId;

    private static bool IsDescending(string? sortDir) => string.Equals(sortDir, "desc", StringComparison.OrdinalIgnoreCase);

    private static async Task<(ProcessStageEntity? Stage, IResult? Error)> LoadAsync(
        string id,
        IProcessStageRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return (null, Results.BadRequest(new { message = "Invalid stage id." }));
        }

        var stage = await repository.GetByIdAsync(id, cancellationToken);
        var clientId = ClientOf(currentUser);

        if (stage is null || stage.IsDeleted || (!string.IsNullOrWhiteSpace(clientId) && stage.ClientId != clientId))
        {
            return (null, Results.NotFound());
        }

        return (stage, null);
    }

    private static async Task<(ProcessMasterEntity? Process, IResult? Error)> LoadProcessAsync(
        string? processId,
        IProcessMasterRepository processes,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(processId) || !MongoObjectId.IsValid(processId.Trim()))
        {
            return (null, Results.BadRequest(new { message = "A valid processId is required." }));
        }

        var process = await processes.GetByIdAsync(processId.Trim(), cancellationToken);
        var clientId = ClientOf(currentUser);

        if (process is null || process.IsDeleted || (!string.IsNullOrWhiteSpace(clientId) && process.ClientId != clientId))
        {
            return (null, Results.NotFound(new { message = "Process not found." }));
        }

        return (process, null);
    }
}
