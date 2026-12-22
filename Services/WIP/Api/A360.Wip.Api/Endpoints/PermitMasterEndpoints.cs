using System.Text;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Repository.Repositories;
using A360.Security;
using A360.Wip.Api.Contracts;
using A360.Wip.Api.Validation;
using A360.Wip.Domain.Entities;
using A360.Wip.Repository.Repositories;
using PermitMasterEntity = A360.Wip.Domain.Entities.PermitMaster;

namespace A360.Wip.Api.Endpoints;

/// <summary>
/// Permit / Compliance API of the WIP / Operations module: work permits for job orders, their compliance checklists
/// and their lifecycle (Pending → In Progress → Active ⇄ Suspended → Closed, or Cancelled; Expired once past Valid To).
/// Permits are scoped to the signed-in user's client.
/// </summary>
public static class PermitMasterEndpoints
{
    private const string EntityName = "PermitMaster";
    private const int DefaultPageSize = 10;
    private const int MaxPageSize = 200;

    public static RouteGroupBuilder MapPermitMasterEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/permit-masters")
            .WithTags("PermitMasters");

        group.MapGet("", GetPermitsAsync).WithName("GetPermitMasters");
        group.MapGet("/summary", GetSummaryAsync).WithName("GetPermitMasterSummary");
        group.MapGet("/filter-options", GetFilterOptionsAsync).WithName("GetPermitMasterFilterOptions");
        group.MapGet("/next-no", GetNextNoAsync).WithName("GetNextPermitMasterNo");
        group.MapGet("/default-checklist", GetDefaultChecklist).WithName("GetPermitMasterDefaultChecklist");
        group.MapGet("/export", ExportAsync).WithName("ExportPermitMasters");
        group.MapGet("/asset/{assetId}", GetByAssetIdAsync).WithName("GetPermitMastersByAssetId");
        group.MapGet("/job/{jobId}", GetByJobIdAsync).WithName("GetPermitMastersByJobId");
        group.MapGet("/{id}", GetPermitByIdAsync).WithName("GetPermitMasterById");

        group.MapPost("", CreatePermitAsync).WithName("CreatePermitMaster");
        group.MapPut("/{id}", UpdatePermitAsync).WithName("UpdatePermitMaster");
        group.MapPatch("/{id}/checklist", UpdateChecklistAsync).WithName("UpdatePermitMasterChecklist");
        group.MapPost("/{id}/activate", (string id, PermitTransitionRequest? request, IPermitMasterRepository repository, ICurrentUserAccessor currentUser, IEventLogger eventLogger, CancellationToken cancellationToken) =>
            TransitionAsync(id, PermitLifecycle.Activate, request, repository, currentUser, eventLogger, cancellationToken)).WithName("ActivatePermitMaster");
        group.MapPost("/{id}/suspend", (string id, PermitTransitionRequest? request, IPermitMasterRepository repository, ICurrentUserAccessor currentUser, IEventLogger eventLogger, CancellationToken cancellationToken) =>
            TransitionAsync(id, PermitLifecycle.Suspend, request, repository, currentUser, eventLogger, cancellationToken)).WithName("SuspendPermitMaster");
        group.MapPost("/{id}/resume", (string id, PermitTransitionRequest? request, IPermitMasterRepository repository, ICurrentUserAccessor currentUser, IEventLogger eventLogger, CancellationToken cancellationToken) =>
            TransitionAsync(id, PermitLifecycle.Resume, request, repository, currentUser, eventLogger, cancellationToken)).WithName("ResumePermitMaster");
        group.MapPost("/{id}/close", (string id, PermitTransitionRequest? request, IPermitMasterRepository repository, ICurrentUserAccessor currentUser, IEventLogger eventLogger, CancellationToken cancellationToken) =>
            TransitionAsync(id, PermitLifecycle.Close, request, repository, currentUser, eventLogger, cancellationToken)).WithName("ClosePermitMaster");
        group.MapPost("/{id}/cancel", (string id, PermitTransitionRequest? request, IPermitMasterRepository repository, ICurrentUserAccessor currentUser, IEventLogger eventLogger, CancellationToken cancellationToken) =>
            TransitionAsync(id, PermitLifecycle.Cancel, request, repository, currentUser, eventLogger, cancellationToken)).WithName("CancelPermitMaster");
        group.MapPatch("/{id}/status", ChangeStatusAsync).WithName("ChangePermitMasterStatus");
        group.MapPost("/{id}/review", (string id, PermitApprovalRequest? request, IPermitMasterRepository repository, ICurrentUserAccessor currentUser, IEventLogger eventLogger, CancellationToken cancellationToken) =>
            ApprovalAsync(id, PermitApprovalSteps.Reviewed, request, repository, currentUser, eventLogger, cancellationToken)).WithName("ReviewPermitMaster");
        group.MapPost("/{id}/approve", (string id, PermitApprovalRequest? request, IPermitMasterRepository repository, ICurrentUserAccessor currentUser, IEventLogger eventLogger, CancellationToken cancellationToken) =>
            ApprovalAsync(id, PermitApprovalSteps.Approved, request, repository, currentUser, eventLogger, cancellationToken)).WithName("ApprovePermitMaster");
        group.MapPost("/{id}/documents", AddDocumentAsync).WithName("AddPermitMasterDocument");
        group.MapDelete("/{id}/documents/{docId}", RemoveDocumentAsync).WithName("RemovePermitMasterDocument");
        group.MapPost("/{id}/duplicate", DuplicatePermitAsync).WithName("DuplicatePermitMaster");
        group.MapDelete("/{id}", DeletePermitAsync).WithName("DeletePermitMaster");
        group.MapPost("/bulk-delete", BulkDeleteAsync).WithName("BulkDeletePermitMasters");

        return group;
    }

    // ------------------------------------------------------------------ queries

    /// <summary>
    /// The grid. status: Pending, In Progress, Active, Suspended, Expired, Closed, Cancelled or Expiring.
    /// location: a location id or name. jobId: a job order id or number.
    /// </summary>
    private static async Task<IResult> GetPermitsAsync(
        IPermitMasterRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken,
        string? search = null,
        string? permitType = null,
        string? category = null,
        string? location = null,
        string? status = null,
        string? jobId = null,
        string? sortBy = null,
        string? sortDir = null,
        int page = 1,
        int pageSize = DefaultPageSize,
        DateTime? from = null,
        DateTime? to = null)
    {
        page = page < 1 ? 1 : page;
        pageSize = pageSize is < 1 or > MaxPageSize ? DefaultPageSize : pageSize;

        if (UnknownStatus(status) is { } invalid)
        {
            return invalid;
        }

        var now = DateTime.UtcNow;
        var query = new PermitQuery(ClientOf(currentUser), search, permitType, category, location, status, jobId, now, from, to);
        var (items, total) = await repository.SearchAsync(query, sortBy, Descending(sortDir), page, pageSize, cancellationToken);

        return Results.Ok(new PermitPageResponse(items.Select(p => PermitResponse.From(p, now)).ToList(), total, page, pageSize));
    }

    /// <summary>The cards: Total Permits, Active, Expiring (≤ 7 Days), Expired and Compliance (average of the permits, cancelled left out).</summary>
    private static async Task<IResult> GetSummaryAsync(
        IPermitMasterRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken,
        string? search = null,
        string? permitType = null,
        string? category = null,
        string? location = null,
        string? jobId = null,
        DateTime? from = null,
        DateTime? to = null)
    {
        var query = new PermitQuery(ClientOf(currentUser), search, permitType, category, location, null, jobId, DateTime.UtcNow, from, to);
        return Results.Ok(await repository.GetSummaryAsync(query, cancellationToken));
    }

    /// <summary>Dropdown values: types, categories, locations (Location Management), permit owners (people in Resource Management) and job orders.</summary>
    private static async Task<IResult> GetFilterOptionsAsync(
        IPermitMasterRepository repository,
        ILocationMasterRepository locations,
        IResourceMasterRepository resources,
        IJobOrderRepository jobOrders,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var clientId = ClientOf(currentUser);
        var options = await repository.GetFilterOptionsAsync(clientId, cancellationToken);
        var locationList = await locations.GetAllForClientAsync(clientId, cancellationToken);
        var (people, _) = await resources.SearchAsync(
            new ResourceMasterQuery(clientId, null, ResourceTypes.Person, null, null, null, ResourceStatuses.Active), "resourceName", false, 1, 500, cancellationToken);
        var (orders, _) = await jobOrders.SearchAsync(
            new JobOrderQuery(clientId, null, null, null, null, null, null, null, null, null), 1, MaxPageSize, cancellationToken);

        return Results.Ok(new
        {
            PermitTypes = Merge(PermitDefaults.Types, options.PermitTypes),
            Categories = Merge(PermitDefaults.Categories, options.Categories),
            DefaultCategories = PermitDefaults.Types.ToDictionary(t => t, PermitDefaults.DefaultCategory),
            Locations = locationList
                .Where(l => !string.Equals(l.Status, LocationStatuses.Inactive, StringComparison.OrdinalIgnoreCase))
                .OrderBy(l => l.LocationName ?? l.LocationId, StringComparer.OrdinalIgnoreCase)
                .Select(l => new { l.Id, Code = l.LocationId, Name = l.LocationName ?? l.LocationId, Level = LocationLevels.Infer(l) }),
            LocationNames = Merge(locationList.Select(l => l.LocationName ?? l.LocationId), options.Locations),
            Owners = people.Select(p => new { p.Id, p.ResourceId, Name = p.ResourceName, p.RoleSkill }),
            JobOrders = orders
                .Where(o => !JobOrderStatuses.Closed.Contains(o.Status))
                .Select(o => new { o.Id, o.JobOrderNo, o.JobName, Label = $"{o.JobOrderNo} – {o.JobName}", o.LocationId, o.LocationName, o.Status }),
            Statuses = PermitStatuses.All,
            StatusFilters = PermitStatuses.Filters,
            StatusAliases = PermitStatuses.Aliases,
            ApprovalSteps = PermitApprovalSteps.All,
            MandatoryDocuments = PermitApprovalSteps.MandatoryDocuments,
            DefaultType = PermitDefaults.DefaultType
        });
    }

    private static async Task<IResult> GetNextNoAsync(
        IPermitMasterRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken) =>
        Results.Ok(new { PermitNo = await repository.GetNextPermitNoAsync(ClientOf(currentUser), DateTime.UtcNow.Year, cancellationToken) });

    /// <summary>The checks a new permit of this type starts with, and its default category.</summary>
    private static IResult GetDefaultChecklist(string? permitType = null) =>
        Results.Ok(new
        {
            PermitType = permitType ?? PermitDefaults.DefaultType,
            Category = PermitDefaults.DefaultCategory(permitType ?? PermitDefaults.DefaultType),
            Checklist = PermitDefaults.DefaultChecklist(permitType ?? PermitDefaults.DefaultType)
        });

    private static async Task<IResult> ExportAsync(
        IPermitMasterRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken,
        string? search = null,
        string? permitType = null,
        string? category = null,
        string? location = null,
        string? status = null,
        string? jobId = null,
        string? sortBy = null,
        string? sortDir = null,
        DateTime? from = null,
        DateTime? to = null)
    {
        if (UnknownStatus(status) is { } invalid)
        {
            return invalid;
        }

        var now = DateTime.UtcNow;
        var query = new PermitQuery(ClientOf(currentUser), search, permitType, category, location, status, jobId, now, from, to);
        var (items, _) = await repository.SearchAsync(query, sortBy, Descending(sortDir), 1, int.MaxValue, cancellationToken);
        var csv = JobMasterEndpoints.Csv;

        var text = new StringBuilder();
        text.AppendLine("Permit No.,Permit Title,Permit Type,Compliance Category,Related Job,Location,Valid From,Valid To,Permit Owner,Status,Compliance (%)");

        foreach (var p in items.Select(p => PermitResponse.From(p, now)))
        {
            text.AppendLine(string.Join(',',
                csv(p.PermitNo),
                csv(p.PermitTitle),
                csv(p.PermitType),
                csv(p.ComplianceCategory),
                csv(p.JobOrderNo),
                csv(p.LocationName),
                p.ValidFrom?.ToString("yyyy-MM-dd HH:mm") ?? string.Empty,
                p.ValidTo?.ToString("yyyy-MM-dd HH:mm") ?? string.Empty,
                csv(p.PermitOwnerName),
                csv(p.Status),
                p.CompliancePercent.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)));
        }

        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(text.ToString())).ToArray();
        return Results.File(bytes, "text/csv", $"permits-{now:yyyyMMdd}.csv");
    }

    private static async Task<IResult> GetByAssetIdAsync(string assetId, IPermitMasterRepository repository, ICurrentUserAccessor currentUser, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        return Results.Ok((await repository.GetByAssetIdAsync(assetId, cancellationToken)).Where(p => Visible(p, currentUser)).Select(p => PermitResponse.From(p, now)));
    }

    /// <summary>The permits of a job order (by id or Job Order No.).</summary>
    private static async Task<IResult> GetByJobIdAsync(string jobId, IPermitMasterRepository repository, ICurrentUserAccessor currentUser, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        return Results.Ok((await repository.GetByJobIdAsync(jobId, cancellationToken)).Where(p => Visible(p, currentUser)).Select(p => PermitResponse.From(p, now)));
    }

    private static async Task<IResult> GetPermitByIdAsync(
        string id,
        IPermitMasterRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var (permit, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (permit is null)
        {
            return error!;
        }

        await eventLogger.LogAsync(EntityName, permit.Id, permit.PermitId, EventAction.Viewed, cancellationToken);

        return Results.Ok(PermitResponse.From(permit, DateTime.UtcNow));
    }

    // ------------------------------------------------------------------ commands

    /// <summary>
    /// New Permit. Starts Pending with the type's default checks (unless a checklist is sent). The job order fills in
    /// the location when none is sent; a location id from Location Management fills in its name.
    /// </summary>
    private static async Task<IResult> CreatePermitAsync(
        SavePermitRequest request,
        IPermitMasterRepository repository,
        IJobOrderRepository jobOrders,
        ILocationMasterRepository locations,
        IResourceMasterRepository resources,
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
        var userName = user?.UserName ?? request.UserName;

        var order = await FindJobOrderAsync(request.RequestedJob!, jobOrders, clientId, cancellationToken);

        if (order is null)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["RelatedJob"] = [$"Job Order '{request.RequestedJob}' not found."] });
        }

        var permitNo = SavePermitRequest.Clean(request.PermitNo)
            ?? await repository.GetNextPermitNoAsync(clientId, DateTime.UtcNow.Year, cancellationToken);

        if (await repository.PermitNoExistsAsync(clientId, permitNo, null, cancellationToken))
        {
            return Results.Conflict(new { message = $"Permit No. '{permitNo}' is already in use." });
        }

        var type = SavePermitRequest.Clean(request.PermitType) ?? PermitDefaults.DefaultType;

        var permit = new PermitMasterEntity
        {
            PermitId = permitNo,
            PermitType = type,
            ComplianceCategory = PermitDefaults.DefaultCategory(type),
            Checklist = PermitDefaults.DefaultChecklist(type).Select(item => new PermitCheck { Item = item }).ToList(),
            Status = PermitStatuses.Pending,
            ClientId = clientId,
            TenantId = user?.TenantId,
            CreatedBy = userName,
            CreatedAt = DateTime.UtcNow,
            IsDeleted = false
        };

        request.ApplyTo(permit, userName);
        LinkJob(permit, order);

        if (permit.LocationId is null && permit.LocationName is null)
        {
            permit.LocationId = order.LocationId;
            permit.LocationName = order.LocationName;
        }

        await FillNamesAsync(permit, locations, resources, clientId, cancellationToken);

        if (permit.AssetId is null && order.AssetId is not null)
        {
            permit.AssetId = order.AssetId;
            SavePermitRequest.SyncAssets(permit);
        }

        permit.Approvals = [new PermitApproval { Step = PermitApprovalSteps.Requested, By = userName, At = DateTime.UtcNow, Done = true }];
        PermitApprovalSteps.Ensure(permit);
        Record(permit, "Created", userName, null);

        permit = await repository.CreateAsync(permit, cancellationToken);

        await eventLogger.LogAsync(EntityName, permit.Id, permit.PermitId, EventAction.Created, cancellationToken);

        return Results.Created($"/api/permit-masters/{permit.Id}", PermitResponse.From(permit, DateTime.UtcNow));
    }

    /// <summary>Edit. A field left null keeps its value. Closed and cancelled permits cannot be edited.</summary>
    private static async Task<IResult> UpdatePermitAsync(
        string id,
        SavePermitRequest request,
        IPermitMasterRepository repository,
        IJobOrderRepository jobOrders,
        ILocationMasterRepository locations,
        IResourceMasterRepository resources,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var (permit, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (permit is null)
        {
            return error!;
        }

        if (Locked(permit) is { } locked)
        {
            return locked;
        }

        var errors = request.Validate(isCreate: false);

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        if (SavePermitRequest.Clean(request.PermitNo) is { } no && !string.Equals(no, permit.PermitId, StringComparison.OrdinalIgnoreCase))
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["PermitNo"] = ["A permit's number cannot be changed."] });
        }

        var userName = currentUser.GetCurrentUser()?.UserName ?? request.UserName;

        if (request.RequestedJob is { } job && !string.Equals(job, permit.JobId) && !string.Equals(job, permit.JobOrderNo, StringComparison.OrdinalIgnoreCase))
        {
            var order = await FindJobOrderAsync(job, jobOrders, permit.ClientId, cancellationToken);

            if (order is null)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["RelatedJob"] = [$"Job Order '{job}' not found."] });
            }

            LinkJob(permit, order);
        }

        request.ApplyTo(permit, userName);

        if (permit.ValidFrom is { } from && permit.ValidTo is { } to && to <= from)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["ValidTo"] = ["Valid To must be after Valid From."] });
        }

        await FillNamesAsync(permit, locations, resources, permit.ClientId, cancellationToken);
        SyncProgress(permit);

        permit.UpdatedBy = userName;
        permit.UpdatedAt = DateTime.UtcNow;

        if (!await repository.UpdateAsync(permit.Id, permit, cancellationToken))
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(EntityName, permit.Id, permit.PermitId, EventAction.Updated, cancellationToken);

        return Results.Ok(PermitResponse.From(permit, DateTime.UtcNow));
    }

    /// <summary>Ticks or unticks checks. A Pending permit moves to In Progress once a check is done (and back when none are).</summary>
    private static async Task<IResult> UpdateChecklistAsync(
        string id,
        UpdatePermitChecklistRequest request,
        IPermitMasterRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (request.Checks is null || request.Checks.Count == 0)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["Checks"] = ["Send at least one check."] });
        }

        var (permit, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (permit is null)
        {
            return error!;
        }

        if (Locked(permit) is { } locked)
        {
            return locked;
        }

        var userName = currentUser.GetCurrentUser()?.UserName ?? request.UserName;
        var now = DateTime.UtcNow;

        foreach (var update in request.Checks)
        {
            var check = update.Sequence is { } seq
                ? permit.Checklist.FirstOrDefault(c => c.Sequence == seq)
                : permit.Checklist.FirstOrDefault(c => string.Equals(c.Item.Trim(), update.Item?.Trim(), StringComparison.OrdinalIgnoreCase));

            if (check is null)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["Checks"] = [$"Check '{update.Sequence?.ToString() ?? update.Item}' is not on this permit."]
                });
            }

            if (check.IsDone != update.IsDone)
            {
                check.IsDone = update.IsDone;
                check.DoneBy = update.IsDone ? userName : null;
                check.DoneAt = update.IsDone ? now : null;
            }

            if (update.Remarks is not null)
            {
                check.Remarks = SavePermitRequest.Clean(update.Remarks);
            }
        }

        PermitDefaults.Recalculate(permit);
        SyncProgress(permit);
        Record(permit, "Checklist updated", userName, $"{permit.Checklist.Count(c => c.IsDone)}/{permit.Checklist.Count} done");

        permit.UpdatedBy = userName;
        permit.UpdatedAt = now;

        if (!await repository.UpdateAsync(permit.Id, permit, cancellationToken))
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(EntityName, permit.Id, permit.PermitId, EventAction.Updated, cancellationToken);

        return Results.Ok(PermitResponse.From(permit, now));
    }

    /// <summary>
    /// Activate (issue; every check must be done and the permit still valid), Suspend (remarks required), Resume,
    /// Close, or Cancel (remarks required). Refused with 409 when the permit's status does not allow it.
    /// </summary>
    private static async Task<IResult> TransitionAsync(
        string id,
        string action,
        PermitTransitionRequest? request,
        IPermitMasterRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var (permit, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (permit is null)
        {
            return error!;
        }

        var now = DateTime.UtcNow;
        var shown = PermitStatuses.Effective(permit, now);

        if (!PermitLifecycle.AllowedActions(permit, now).Contains(action))
        {
            return Results.Conflict(new { message = $"{permit.PermitId} is {shown}; it cannot be {PastTense(action)}.", allowedActions = PermitLifecycle.AllowedActions(permit, now) });
        }

        var remarks = SavePermitRequest.Clean(request?.Remarks);

        if (action is PermitLifecycle.Suspend or PermitLifecycle.Cancel && remarks is null)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["Remarks"] = ["Give a reason."] });
        }

        if (action == PermitLifecycle.Activate && permit.Checklist.Any(c => !c.IsDone))
        {
            var open = permit.Checklist.Where(c => !c.IsDone).Select(c => c.Item);
            return Results.Conflict(new { message = $"Complete every check before activating. Still open: {string.Join(", ", open)}." });
        }

        var userName = currentUser.GetCurrentUser()?.UserName ?? request?.UserName;

        switch (action)
        {
            case PermitLifecycle.Activate:
                permit.Status = PermitStatuses.Active;
                permit.ActivatedAt = now;
                permit.ApprovedBy ??= userName;
                permit.IssuedBy ??= userName;
                PermitApprovalSteps.Complete(permit, PermitApprovalSteps.Issued, userName, remarks, now);
                break;
            case PermitLifecycle.Suspend:
                permit.Status = PermitStatuses.Suspended;
                break;
            case PermitLifecycle.Resume:
                permit.Status = PermitStatuses.Active;
                break;
            case PermitLifecycle.Close:
                permit.Status = PermitStatuses.Closed;
                permit.ClosedAt = now;
                permit.ClosedBy = userName;
                permit.ClosureRemarks = remarks;
                break;
            case PermitLifecycle.Cancel:
                permit.Status = PermitStatuses.Cancelled;
                permit.ClosedAt = now;
                permit.ClosedBy = userName;
                permit.ClosureRemarks = remarks;
                break;
        }

        Record(permit, char.ToUpperInvariant(action[0]) + action[1..], userName, remarks);
        permit.UpdatedBy = userName;
        permit.UpdatedAt = now;

        if (!await repository.UpdateAsync(permit.Id, permit, cancellationToken))
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(EntityName, permit.Id, permit.PermitId, EventAction.Updated, cancellationToken);

        return Results.Ok(PermitResponse.From(permit, now));
    }

    /// <summary>
    /// The screen's status menu, routed to the lifecycle action: Active → activate (or resume a Suspended permit),
    /// Suspended → suspend, Closed → close, Cancelled → cancel. Draft / Pending and In Progress follow the checklist and
    /// are accepted only when the permit already is in that state. 409 (with the allowed actions) when the move is not
    /// allowed; 400 for Expired / Expiring Soon, which follow from Valid To.
    /// </summary>
    private static async Task<IResult> ChangeStatusAsync(
        string id,
        PermitStatusRequest request,
        IPermitMasterRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var target = PermitStatuses.NormalizeFilter(request.Status);

        if (target is null)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["Status"] = [$"Status must be one of: Draft, {string.Join(", ", PermitStatuses.Stored)}."]
            });
        }

        if (target is PermitStatuses.Expired or PermitStatuses.Expiring)
        {
            return Results.BadRequest(new
            {
                message = $"{(target == PermitStatuses.Expired ? "Expired" : "Expiring Soon")} is not set by hand: it follows from the permit's Valid To. Change Valid To, or close the permit."
            });
        }

        var (permit, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (permit is null)
        {
            return error!;
        }

        var now = DateTime.UtcNow;
        var stored = PermitStatuses.Normalize(permit.Status) is { } s && PermitStatuses.Stored.Contains(s) ? s : PermitStatuses.Pending;
        var allowed = PermitLifecycle.AllowedActions(permit, now);

        if (target is PermitStatuses.Pending or PermitStatuses.InProgress)
        {
            return stored == target
                ? Results.Ok(PermitResponse.From(permit, now))
                : Results.Conflict(new
                {
                    message = $"{permit.PermitId} is {PermitStatuses.Effective(permit, now)}; {(target == PermitStatuses.Pending ? "Draft / Pending" : "In Progress")} follows the checklist and cannot be set.",
                    allowedActions = allowed
                });
        }

        if (target == stored && !(target == PermitStatuses.Active && PermitStatuses.Effective(permit, now) == PermitStatuses.Expired))
        {
            return Results.Ok(PermitResponse.From(permit, now));
        }

        var action = target switch
        {
            PermitStatuses.Active => stored == PermitStatuses.Suspended ? PermitLifecycle.Resume : PermitLifecycle.Activate,
            PermitStatuses.Suspended => PermitLifecycle.Suspend,
            PermitStatuses.Closed => PermitLifecycle.Close,
            _ => PermitLifecycle.Cancel
        };

        return await TransitionAsync(id, action, new PermitTransitionRequest(request.Remarks, request.UserName), repository, currentUser, eventLogger, cancellationToken);
    }

    /// <summary>Approvals &amp; Workflow: Review (after the request), then Approve (after review). Issued is set on activation.</summary>
    private static async Task<IResult> ApprovalAsync(
        string id,
        string step,
        PermitApprovalRequest? request,
        IPermitMasterRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var (permit, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (permit is null)
        {
            return error!;
        }

        if (Locked(permit) is { } locked)
        {
            return locked;
        }

        var now = DateTime.UtcNow;
        PermitApprovalSteps.Ensure(permit);

        if (PermitLifecycle.StepDone(permit, step))
        {
            return Results.Conflict(new { message = $"{permit.PermitId} is already {step.ToLowerInvariant()}.", allowedActions = PermitLifecycle.AllowedActions(permit, now) });
        }

        if (step == PermitApprovalSteps.Approved && !PermitLifecycle.StepDone(permit, PermitApprovalSteps.Reviewed))
        {
            return Results.Conflict(new { message = $"{permit.PermitId} must be reviewed before it is approved.", allowedActions = PermitLifecycle.AllowedActions(permit, now) });
        }

        var userName = currentUser.GetCurrentUser()?.UserName ?? request?.UserName;
        var remarks = SavePermitRequest.Clean(request?.Remarks);

        PermitApprovalSteps.Complete(permit, step, userName, remarks, now);

        if (step == PermitApprovalSteps.Approved)
        {
            permit.ApprovedBy = userName ?? permit.ApprovedBy;
        }

        Record(permit, step, userName, remarks);
        permit.UpdatedBy = userName;
        permit.UpdatedAt = now;

        if (!await repository.UpdateAsync(permit.Id, permit, cancellationToken))
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(EntityName, permit.Id, permit.PermitId, EventAction.Updated, cancellationToken);

        return Results.Ok(PermitResponse.From(permit, now));
    }

    /// <summary>Documents tab: records an uploaded file's metadata (name and url; the file is in the Media service).</summary>
    private static async Task<IResult> AddDocumentAsync(
        string id,
        AddPermitDocumentRequest request,
        IPermitMasterRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();

        if (SavePermitRequest.Clean(request.Name) is null)
        {
            errors["Name"] = ["Name is required."];
        }

        if (SavePermitRequest.Clean(request.Url) is null)
        {
            errors["Url"] = ["Url is required."];
        }

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var (permit, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (permit is null)
        {
            return error!;
        }

        if (Locked(permit) is { } locked)
        {
            return locked;
        }

        var userName = currentUser.GetCurrentUser()?.UserName ?? request.UserName;
        var now = DateTime.UtcNow;
        var document = new PermitDocument
        {
            Id = MongoDB.Bson.ObjectId.GenerateNewId().ToString(),
            Name = request.Name!.Trim(),
            Url = request.Url!.Trim(),
            Size = request.SizeText,
            UploadedBy = userName,
            UploadedAt = now
        };

        permit.Documents.Add(document);
        Record(permit, "Document added", userName, document.Name);
        permit.UpdatedBy = userName;
        permit.UpdatedAt = now;

        if (!await repository.UpdateAsync(permit.Id, permit, cancellationToken))
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(EntityName, permit.Id, permit.PermitId, EventAction.Updated, cancellationToken);

        return Results.Created($"/api/permit-masters/{permit.Id}/documents/{document.Id}", PermitResponse.From(permit, now));
    }

    private static async Task<IResult> RemoveDocumentAsync(
        string id,
        string docId,
        IPermitMasterRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var (permit, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (permit is null)
        {
            return error!;
        }

        if (Locked(permit) is { } locked)
        {
            return locked;
        }

        var document = permit.Documents.FirstOrDefault(d => d.Id == docId);

        if (document is null)
        {
            return Results.NotFound(new { message = "Document not found." });
        }

        var userName = currentUser.GetCurrentUser()?.UserName;
        var now = DateTime.UtcNow;

        permit.Documents.Remove(document);
        Record(permit, "Document removed", userName, document.Name);
        permit.UpdatedBy = userName;
        permit.UpdatedAt = now;

        if (!await repository.UpdateAsync(permit.Id, permit, cancellationToken))
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(EntityName, permit.Id, permit.PermitId, EventAction.Updated, cancellationToken);

        return Results.Ok(PermitResponse.From(permit, now));
    }

    /// <summary>Copy: a new Pending permit for the same job, type and location with the same checks (none done), titled "… (Copy)".</summary>
    private static async Task<IResult> DuplicatePermitAsync(
        string id,
        IPermitMasterRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken,
        DuplicatePermitRequest? request = null)
    {
        var (source, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (source is null)
        {
            return error!;
        }

        var validFrom = request?.ValidFrom ?? source.ValidFrom;
        var validTo = request?.ValidTo ?? source.ValidTo;

        if (validFrom is { } from && validTo is { } to && to <= from)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["ValidTo"] = ["Valid To must be after Valid From."] });
        }

        var userName = currentUser.GetCurrentUser()?.UserName ?? request?.UserName;

        var copy = new PermitMasterEntity
        {
            PermitId = await repository.GetNextPermitNoAsync(source.ClientId, DateTime.UtcNow.Year, cancellationToken),
            PermitTitle = SavePermitRequest.Clean(request?.PermitTitle) ?? $"{source.PermitTitle} (Copy)",
            PermitType = source.PermitType,
            ComplianceCategory = source.ComplianceCategory,
            JobId = source.JobId,
            JobOrderNo = source.JobOrderNo,
            JobName = source.JobName,
            LocationId = source.LocationId,
            LocationName = source.LocationName,
            ValidFrom = validFrom,
            ValidTo = validTo,
            PermitOwnerId = source.PermitOwnerId,
            PermitOwnerName = source.PermitOwnerName,
            Description = source.Description,
            Checklist = source.Checklist.Select(c => new PermitCheck { Item = c.Item }).ToList(),
            AssetId = source.AssetId,
            AssetName = source.AssetName,
            Assets = source.Assets.Select(a => new PermitAsset { AssetId = a.AssetId, Code = a.Code, Name = a.Name }).ToList(),
            MaxWorkDuration = source.MaxWorkDuration,
            AreaZone = source.AreaZone,
            SpecialConditions = [.. source.SpecialConditions],
            Approvals = [new PermitApproval { Step = PermitApprovalSteps.Requested, By = userName, At = DateTime.UtcNow, Done = true }],
            Status = PermitStatuses.Pending,
            ClientId = source.ClientId,
            TenantId = source.TenantId,
            CreatedBy = userName,
            CreatedAt = DateTime.UtcNow,
            IsDeleted = false
        };

        PermitDefaults.Recalculate(copy);
        PermitApprovalSteps.Ensure(copy);
        Record(copy, "Created", userName, $"Copied from {source.PermitId}");

        copy = await repository.CreateAsync(copy, cancellationToken);

        await eventLogger.LogAsync(EntityName, copy.Id, copy.PermitId, EventAction.Created, cancellationToken);

        return Results.Created($"/api/permit-masters/{copy.Id}", PermitResponse.From(copy, DateTime.UtcNow));
    }

    /// <summary>Delete. Only Pending or Cancelled permits can be deleted; others are kept as compliance records (409).</summary>
    private static async Task<IResult> DeletePermitAsync(
        string id,
        IPermitMasterRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var (permit, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (permit is null)
        {
            return error!;
        }

        if (!PermitLifecycle.AllowedActions(permit, DateTime.UtcNow).Contains(PermitLifecycle.Delete))
        {
            return Results.Conflict(new { message = $"{permit.PermitId} is {PermitStatuses.Effective(permit, DateTime.UtcNow)}. Only Pending or Cancelled permits can be deleted; cancel it first." });
        }

        if (!await repository.SoftDeleteAsync(permit.Id, currentUser.GetCurrentUser()?.UserName, cancellationToken))
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(EntityName, permit.Id, permit.PermitId, EventAction.Deleted, cancellationToken);

        return Results.NoContent();
    }

    /// <summary>Deletes the selected Pending or Cancelled permits; returns the count and the numbers kept.</summary>
    private static async Task<IResult> BulkDeleteAsync(
        BulkDeletePermitsRequest request,
        IPermitMasterRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (request.Ids is null || request.Ids.Count == 0)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["Ids"] = ["Select at least one permit."] });
        }

        var now = DateTime.UtcNow;
        var deletable = new List<PermitMasterEntity>();
        var kept = new List<string>();

        foreach (var id in request.Ids.Distinct())
        {
            var (permit, _) = await LoadAsync(id, repository, currentUser, cancellationToken);

            if (permit is null)
            {
                continue;
            }

            if (PermitLifecycle.AllowedActions(permit, now).Contains(PermitLifecycle.Delete))
            {
                deletable.Add(permit);
            }
            else
            {
                kept.Add(permit.PermitId);
            }
        }

        var deleted = await repository.SoftDeleteManyAsync(
            deletable.Select(p => p.Id).ToList(),
            ClientOf(currentUser),
            currentUser.GetCurrentUser()?.UserName ?? request.UserName,
            cancellationToken);

        foreach (var permit in deletable)
        {
            await eventLogger.LogAsync(EntityName, permit.Id, permit.PermitId, EventAction.Deleted, cancellationToken);
        }

        return Results.Ok(new { deleted, kept });
    }

    // ------------------------------------------------------------------ helpers

    private static string? ClientOf(ICurrentUserAccessor currentUser) => currentUser.GetCurrentUser()?.ClientId;

    /// <summary>400 for a status filter that is not a known status (rather than silently listing everything).</summary>
    private static IResult? UnknownStatus(string? status) =>
        string.IsNullOrWhiteSpace(status) || PermitStatuses.NormalizeFilter(status) is not null
            ? null
            : Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["status"] = [$"Unknown status '{status}'. Use one of: {string.Join(", ", PermitStatuses.Filters)} (or Draft, Expiring Soon)."]
            });

    private static bool Visible(PermitMasterEntity p, ICurrentUserAccessor currentUser)
    {
        var clientId = ClientOf(currentUser);
        return !p.IsDeleted && (string.IsNullOrWhiteSpace(clientId) || p.ClientId == clientId);
    }

    /// <summary>null keeps the field's own default direction (permit no. newest first).</summary>
    private static bool? Descending(string? sortDir) =>
        string.IsNullOrWhiteSpace(sortDir) ? null : string.Equals(sortDir, "desc", StringComparison.OrdinalIgnoreCase);

    private static async Task<(PermitMasterEntity? Permit, IResult? Error)> LoadAsync(
        string id,
        IPermitMasterRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return (null, Results.BadRequest(new { message = "Invalid permit id." }));
        }

        var permit = await repository.GetByIdAsync(id, cancellationToken);

        if (permit is null || !Visible(permit, currentUser))
        {
            return (null, Results.NotFound());
        }

        // Records saved before checklists existed.
        if (permit.Checklist.Count == 0 && permit.CompliancePercent == 0)
        {
            PermitDefaults.Recalculate(permit);
        }

        return (permit, null);
    }

    private static IResult? Locked(PermitMasterEntity permit) =>
        PermitStatuses.Normalize(permit.Status) is PermitStatuses.Closed or PermitStatuses.Cancelled
            ? Results.Conflict(new { message = $"{permit.PermitId} is {permit.Status} and can no longer be changed." })
            : null;

    private static async Task<JobOrder?> FindJobOrderAsync(string reference, IJobOrderRepository jobOrders, string? clientId, CancellationToken cancellationToken)
    {
        var order = MongoObjectId.IsValid(reference)
            ? await jobOrders.GetByIdAsync(reference, cancellationToken)
            : await jobOrders.FindByNoAsync(clientId, reference, cancellationToken);

        return order is null || order.IsDeleted || (!string.IsNullOrWhiteSpace(clientId) && order.ClientId != clientId) ? null : order;
    }

    private static void LinkJob(PermitMasterEntity permit, JobOrder order)
    {
        permit.JobId = order.Id;
        permit.JobOrderNo = order.JobOrderNo;
        permit.JobName = order.JobName;
    }

    /// <summary>Fills the location name from Location Management (id or code) and the owner name from Resource Management.</summary>
    private static async Task FillNamesAsync(
        PermitMasterEntity permit,
        ILocationMasterRepository locations,
        IResourceMasterRepository resources,
        string? clientId,
        CancellationToken cancellationToken)
    {
        if (permit.LocationId is { } locationId)
        {
            var location = (await locations.GetAllForClientAsync(clientId, cancellationToken))
                .FirstOrDefault(l => l.Id == locationId || string.Equals(l.LocationId, locationId, StringComparison.OrdinalIgnoreCase));

            if (location is not null)
            {
                permit.LocationId = location.Id;
                permit.LocationName ??= location.LocationName ?? location.LocationId;
            }
        }

        if (permit.PermitOwnerId is { } ownerId && permit.PermitOwnerName is null && MongoObjectId.IsValid(ownerId))
        {
            var owner = await resources.GetByIdAsync(ownerId, cancellationToken);

            if (owner is not null && !owner.IsDeleted)
            {
                permit.PermitOwnerName = owner.ResourceName;
            }
        }
    }

    /// <summary>Pending ⇄ In Progress follows the checklist; other statuses are left alone.</summary>
    private static void SyncProgress(PermitMasterEntity permit)
    {
        var stored = PermitStatuses.Normalize(permit.Status) ?? PermitStatuses.Pending;
        var anyDone = permit.Checklist.Any(c => c.IsDone);

        if (stored == PermitStatuses.Pending && anyDone)
        {
            permit.Status = PermitStatuses.InProgress;
        }
        else if (stored == PermitStatuses.InProgress && !anyDone)
        {
            permit.Status = PermitStatuses.Pending;
        }
    }

    private static void Record(PermitMasterEntity permit, string action, string? by, string? notes) =>
        permit.History.Add(new PermitHistoryEntry { Action = action, Status = permit.Status, By = by, At = DateTime.UtcNow, Notes = notes });

    private static string PastTense(string action) => action switch
    {
        PermitLifecycle.Activate => "activated",
        PermitLifecycle.Suspend => "suspended",
        PermitLifecycle.Resume => "resumed",
        PermitLifecycle.Close => "closed",
        PermitLifecycle.Cancel => "cancelled",
        _ => action
    };

    private static List<string> Merge(IEnumerable<string> defaults, IEnumerable<string?> inUse) =>
        defaults
            .Concat(inUse.OfType<string>().Where(v => v.Trim().Length > 0).Select(v => v.Trim()))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
}
