using A360.MovementCustody.Api.Contracts;
using A360.MovementCustody.Api.Validation;
using A360.MovementCustody.Api.Workflow;
using A360.MovementCustody.Domain.Entities;
using A360.MovementCustody.Repository.Repositories;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Repository.Repositories;
using A360.Repository.Sequences;
using A360.Security;
using static A360.MovementCustody.Api.Endpoints.EndpointSupport;

namespace A360.MovementCustody.Api.Endpoints;

/// <summary>
/// Asset movement requests: the Create Movement Request steps (draft, then submit), approval levels,
/// dispatch, receipt and cancellation.
/// </summary>
public static class AssetMovementEndpoints
{
    private const string EntityName = "AssetMovement";
    // Request numbers look like "MR-2026-0118": the count restarts every year.
    private const string SequencePrefix = "asset_movement_number_";
    private const string NumberPrefix = "MR-";
    private const int MaxBulkRequests = 200;
    private const int DefaultAssetPageSize = 20;
    private const int MaxAssetPageSize = 200;

    public static RouteGroupBuilder MapAssetMovementEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/asset-movements")
            .WithTags("AssetMovements");

        group.MapGet("", GetMovementsAsync).WithName("GetAssetMovements");
        group.MapGet("/options", GetOptions).WithName("GetAssetMovementOptions");
        group.MapGet("/summary", GetSummaryAsync).WithName("GetAssetMovementSummary");
        group.MapGet("/asset-options", GetAssetOptionsAsync).WithName("GetAssetMovementAssetOptions");
        group.MapGet("/workflow-template", GetWorkflowTemplate).WithName("GetAssetMovementWorkflowTemplate");
        group.MapGet("/drafts", GetMyDraftsAsync).WithName("GetMyAssetMovementDrafts");
        group.MapGet("/{id}", GetMovementByIdAsync).WithName("GetAssetMovementById");
        group.MapGet("/{id}/workflow", GetWorkflowAsync).WithName("GetAssetMovementWorkflow");
        group.MapPost("", CreateMovementAsync).WithName("CreateAssetMovement");
        group.MapPost("/drafts", CreateDraftAsync).WithName("CreateAssetMovementDraft");
        group.MapPost("/bulk", CreateBulkMovementsAsync).WithName("CreateAssetMovementsBulk");
        group.MapPut("/{id}", UpdateMovementAsync).WithName("UpdateAssetMovement");
        group.MapPost("/{id}/submit", SubmitDraftAsync).WithName("SubmitAssetMovement");
        group.MapPost("/{id}/approve", ApproveMovementAsync).WithName("ApproveAssetMovement");
        group.MapPost("/{id}/reject", RejectMovementAsync).WithName("RejectAssetMovement");
        group.MapPost("/{id}/dispatch", DispatchMovementAsync).WithName("DispatchAssetMovement");
        group.MapPost("/{id}/receive", ReceiveMovementAsync).WithName("ReceiveAssetMovement");
        group.MapPost("/{id}/cancel", CancelMovementAsync).WithName("CancelAssetMovement");
        group.MapDelete("/{id}", DeleteMovementAsync).WithName("DeleteAssetMovement");

        return group;
    }

    /// <summary>Submitted movements; drafts are listed by GET /drafts.</summary>
    private static async Task<IResult> GetMovementsAsync(
        string? search,
        string? status,
        string? movementType,
        string? assetId,
        string? clientId,
        DateTime? from,
        DateTime? to,
        IAssetMovementRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var movements = await repository.SearchAsync(
            new AssetMovementFilter(search, status, movementType, assetId, ClientScope(currentUser, clientId), from, to),
            cancellationToken);

        return Results.Ok(movements
            .Where(movement => movement.Status != AssetMovementStatus.Draft)
            .Select(AssetMovementResponse.FromEntity));
    }

    private static IResult GetOptions() => Results.Ok(new AssetMovementOptionsResponse(
        AssetMovementTypes.All,
        AssetMovementStatus.All,
        MovementCustodyValidationExtensions.MovementPriorities));

    private static async Task<IResult> GetSummaryAsync(
        string? clientId,
        IAssetMovementRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var movements = (await repository.SearchAsync(
                new AssetMovementFilter(null, null, null, null, ClientScope(currentUser, clientId), null, null),
                cancellationToken))
            .Where(movement => movement.Status != AssetMovementStatus.Draft)
            .ToList();

        int Count(string status) => movements.Count(movement => movement.Status == status);

        return Results.Ok(new AssetMovementSummaryResponse(
            movements.Count,
            Count(AssetMovementStatus.Requested),
            Count(AssetMovementStatus.Approved),
            Count(AssetMovementStatus.InTransit),
            Count(AssetMovementStatus.Received),
            Count(AssetMovementStatus.Rejected),
            Count(AssetMovementStatus.Cancelled)));
    }

    /// <summary>
    /// Step 2, Select Assets: registered assets to tick. Assets already in another open movement come with
    /// OpenMovementNumber set; excludeMovementId leaves out the request being edited from that check.
    /// </summary>
    private static async Task<IResult> GetAssetOptionsAsync(
        string? search,
        string? category,
        string? location,
        string? excludeMovementId,
        string? clientId,
        int? page,
        int? pageSize,
        IRegisteredAssetReader assetReader,
        IAssetMovementRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var term = search?.Trim();
        bool Has(string? value, string? wanted) => value?.Contains(wanted!, StringComparison.OrdinalIgnoreCase) == true;
        bool All(string? value) => string.IsNullOrWhiteSpace(value) || value.StartsWith("All", StringComparison.OrdinalIgnoreCase);

        var assets = (await assetReader.GetAllAsync(ClientScope(currentUser, clientId), cancellationToken))
            .Where(asset => All(category) || string.Equals(asset.Category, category!.Trim(), StringComparison.OrdinalIgnoreCase))
            .Where(asset => All(location) || Has(asset.Location, location!.Trim()))
            .Where(asset => string.IsNullOrEmpty(term)
                || Has(asset.Code, term) || Has(asset.AssetTag, term) || Has(asset.AssetName, term) || Has(asset.Model, term))
            .OrderBy(asset => asset.Code, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var size = Math.Clamp(pageSize ?? DefaultAssetPageSize, 1, MaxAssetPageSize);
        var totalPages = Math.Max(1, (int)Math.Ceiling(assets.Count / (double)size));
        var current = Math.Clamp(page ?? 1, 1, totalPages);
        var pageAssets = assets.Skip((current - 1) * size).Take(size).ToList();

        // Only the page's assets are checked against open movements.
        var keys = pageAssets
            .SelectMany(asset => new[] { asset.Id, asset.RegistrationId })
            .OfType<string>()
            .ToList();
        var open = keys.Count == 0
            ? []
            : await repository.GetOpenForAssetsAsync(keys, Text.Clean(excludeMovementId), cancellationToken);
        var busy = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var movement in open)
        {
            foreach (var asset in movement.Assets)
            {
                busy.TryAdd(asset.AssetId, movement.MovementNumber);
            }
        }

        return Results.Ok(new MovementAssetOptionsPage(
            pageAssets.Select(asset => new MovementAssetOption(
                    asset.Id,
                    asset.Code,
                    asset.AssetTag,
                    asset.AssetName,
                    asset.Category,
                    asset.AssetType,
                    asset.Model,
                    asset.Location,
                    busy.GetValueOrDefault(asset.Id) ?? (asset.RegistrationId is null ? null : busy.GetValueOrDefault(asset.RegistrationId))))
                .ToList(),
            current,
            size,
            assets.Count,
            totalPages));
    }

    /// <summary>The Workflow &amp; Approvals panel before a draft exists: the configured approval levels.</summary>
    private static IResult GetWorkflowTemplate(MovementApprovalSettings settings, ICurrentUserAccessor currentUser)
    {
        var preview = new AssetMovement
        {
            Status = AssetMovementStatus.Draft,
            RequestedBy = currentUser.GetCurrentUser()?.UserName,
            ApprovalSteps = MovementWorkflow.BuildSteps(null, settings)
        };

        return Results.Ok(MovementWorkflow.Panel(preview));
    }

    /// <summary>The signed-in user's unsubmitted drafts, newest first.</summary>
    private static async Task<IResult> GetMyDraftsAsync(
        string? clientId,
        IAssetMovementRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var userName = currentUser.GetCurrentUser()?.UserName;
        if (string.IsNullOrWhiteSpace(userName))
        {
            return Results.Ok(Array.Empty<AssetMovementResponse>());
        }

        var drafts = await repository.SearchAsync(
            new AssetMovementFilter(null, AssetMovementStatus.Draft, null, null, ClientScope(currentUser, clientId), null, null),
            cancellationToken);

        return Results.Ok(drafts
            .Where(draft => MovementWorkflow.IsRequester(draft, userName))
            .OrderByDescending(draft => draft.UpdatedAt ?? draft.CreatedAt)
            .Select(AssetMovementResponse.FromEntity));
    }

    private static async Task<IResult> GetMovementByIdAsync(
        string id,
        IAssetMovementRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var (movement, problem) = await LoadAsync(id, repository, currentUser, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        await eventLogger.LogAsync(EntityName, movement!.Id, movement.MovementNumber, EventAction.Viewed, cancellationToken);

        return Results.Ok(AssetMovementResponse.FromEntity(movement));
    }

    private static async Task<IResult> GetWorkflowAsync(
        string id,
        IAssetMovementRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var (movement, problem) = await LoadAsync(id, repository, currentUser, cancellationToken);
        return problem ?? Results.Ok(MovementWorkflow.Panel(movement!));
    }

    /// <summary>Creates and submits in one call (all required fields at once).</summary>
    private static async Task<IResult> CreateMovementAsync(
        AssetMovementRequest request,
        IAssetMovementRepository repository,
        ISequenceGenerator sequenceGenerator,
        MovementApprovalSettings settings,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var errors = request.Validate();
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var busy = await BusyAssetsAsync(repository, request.Assets!, null, cancellationToken);
        if (busy is not null)
        {
            return busy;
        }

        var movement = await SaveNewAsync(request, AssetMovementStatus.Requested, repository, sequenceGenerator, settings, currentUser, eventLogger, cancellationToken);

        return Results.Created($"/api/asset-movements/{movement.Id}", AssetMovementResponse.FromEntity(movement));
    }

    /// <summary>
    /// Step 1 "Next": saves what is filled in so far as a Draft and gives it its request number.
    /// Later steps update it with PUT /{id}; "Submit Request" is POST /{id}/submit.
    /// </summary>
    private static async Task<IResult> CreateDraftAsync(
        AssetMovementRequest request,
        IAssetMovementRepository repository,
        ISequenceGenerator sequenceGenerator,
        MovementApprovalSettings settings,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var errors = request.ValidateDraft();
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var movement = await SaveNewAsync(request, AssetMovementStatus.Draft, repository, sequenceGenerator, settings, currentUser, eventLogger, cancellationToken);

        return Results.Created($"/api/asset-movements/{movement.Id}", AssetMovementResponse.FromEntity(movement));
    }

    /// <summary>The Bulk Request button. Every request is checked first; nothing is saved if any one fails.</summary>
    private static async Task<IResult> CreateBulkMovementsAsync(
        BulkAssetMovementRequest bulk,
        IAssetMovementRepository repository,
        ISequenceGenerator sequenceGenerator,
        MovementApprovalSettings settings,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (bulk.Requests is null || bulk.Requests.Count == 0)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["Requests"] = ["Add at least one request"] });
        }

        if (bulk.Requests.Count > MaxBulkRequests)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["Requests"] = [$"At most {MaxBulkRequests} requests can be sent at once"]
            });
        }

        var errors = new Dictionary<string, string[]>();
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);

        for (var index = 0; index < bulk.Requests.Count; index++)
        {
            var request = bulk.Requests[index];
            if (request is null)
            {
                errors[$"Requests[{index}]"] = ["The request is empty"];
                continue;
            }

            foreach (var (field, messages) in request.Validate())
            {
                errors[$"Requests[{index}].{field}"] = messages;
            }

            if (request.Assets is null)
            {
                continue;
            }

            // The same asset cannot be in two requests of one batch.
            foreach (var assetId in request.Assets.Select(asset => asset?.AssetId?.Trim()).OfType<string>().Where(id => id.Length > 0).Distinct())
            {
                if (seen.TryGetValue(assetId, out var other))
                {
                    errors[$"Requests[{index}].Assets"] = [$"{assetId} is also in request {other + 1} of this batch"];
                }
                else
                {
                    seen[assetId] = index;
                }
            }
        }

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        foreach (var request in bulk.Requests)
        {
            if (await BusyAssetsAsync(repository, request.Assets!, null, cancellationToken) is { } busy)
            {
                return busy;
            }
        }

        var created = new List<AssetMovement>();
        foreach (var request in bulk.Requests)
        {
            created.Add(await SaveNewAsync(request, AssetMovementStatus.Requested, repository, sequenceGenerator, settings, currentUser, eventLogger, cancellationToken));
        }

        return Results.Created("/api/asset-movements", created.Select(AssetMovementResponse.FromEntity));
    }

    /// <summary>
    /// Saves a draft after any step (only its creator), or edits a request still waiting for its first decision.
    /// Send the whole form each time: fields left out are cleared.
    /// </summary>
    private static async Task<IResult> UpdateMovementAsync(
        string id,
        AssetMovementRequest request,
        IAssetMovementRepository repository,
        MovementApprovalSettings settings,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var (movement, problem) = await LoadAsync(id, repository, currentUser, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        var isDraft = movement!.Status == AssetMovementStatus.Draft;
        if (!isDraft && movement.Status != AssetMovementStatus.Requested)
        {
            return Conflict("Status", $"Only a draft or a request waiting for approval can be edited; this one is {movement.Status}");
        }

        if (!isDraft && movement.ApprovalSteps.Any(step => step.ActedAt is not null))
        {
            return Conflict("Status", "The request cannot be edited after an approver has acted on it");
        }

        var errors = isDraft ? request.ValidateDraft() : request.Validate();
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        if (!isDraft)
        {
            var busy = await BusyAssetsAsync(repository, request.Assets!, id, cancellationToken);
            if (busy is not null)
            {
                return busy;
            }
        }

        request.ApplyTo(movement);
        if (request.Approvers is not null || movement.ApprovalSteps.Count == 0)
        {
            movement.ApprovalSteps = MovementWorkflow.BuildSteps(request.Approvers, settings);
            if (!isDraft)
            {
                MovementWorkflow.Start(movement);
            }
        }

        Stamp(movement, currentUser);

        if (!await repository.UpdateAsync(id, movement, cancellationToken))
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(EntityName, movement.Id, movement.MovementNumber, EventAction.Updated, cancellationToken);

        return Results.Ok(AssetMovementResponse.FromEntity(movement));
    }

    /// <summary>Step 4 "Submit Request": checks every required field, then sends the draft for approval.</summary>
    private static async Task<IResult> SubmitDraftAsync(
        string id,
        IAssetMovementRepository repository,
        MovementApprovalSettings settings,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var (movement, problem) = await LoadAsync(id, repository, currentUser, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        if (movement!.Status != AssetMovementStatus.Draft)
        {
            return Conflict("Status", $"Only a draft can be submitted; this one is {movement.Status}");
        }

        var errors = FormOf(movement).Validate();
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var busy = await BusyAssetsAsync(repository, movement.Assets, id, cancellationToken);
        if (busy is not null)
        {
            return busy;
        }

        if (movement.ApprovalSteps.Count == 0)
        {
            movement.ApprovalSteps = MovementWorkflow.BuildSteps(null, settings);
        }

        MovementWorkflow.Start(movement);
        movement.Status = AssetMovementStatus.Requested;
        movement.RequestedAt = DateTime.UtcNow;
        Stamp(movement, currentUser);

        if (!await repository.UpdateAsync(id, movement, cancellationToken))
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(EntityName, movement.Id, $"{movement.MovementNumber}: Submitted", EventAction.Updated, cancellationToken);

        return Results.Ok(AssetMovementResponse.FromEntity(movement));
    }

    /// <summary>Approves the current level. The request becomes Approved when the last level approves.</summary>
    private static async Task<IResult> ApproveMovementAsync(
        string id,
        ApproveMovementRequest? request,
        IAssetMovementRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var (movement, problem) = await LoadAsync(id, repository, currentUser, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        if (movement!.Status != AssetMovementStatus.Requested)
        {
            return Conflict("Status", $"A movement that is {movement.Status} cannot be approved");
        }

        if (MovementWorkflow.Refusal(movement, currentUser.GetCurrentUser()?.UserName) is { } refusal)
        {
            return Results.Json(new { message = refusal }, statusCode: StatusCodes.Status403Forbidden);
        }

        var actor = Actor(currentUser);
        var now = DateTime.UtcNow;
        var remarks = Text.Clean(request?.Remarks);
        var level = MovementWorkflow.Current(movement);
        var finished = MovementWorkflow.Approve(movement, actor, now, remarks);

        if (finished)
        {
            movement.Status = AssetMovementStatus.Approved;
            movement.ApprovedBy = actor;
            movement.ApprovedAt = now;
            movement.Remarks = remarks ?? movement.Remarks;
        }

        Stamp(movement, currentUser);
        if (!await repository.UpdateAsync(id, movement, cancellationToken))
        {
            return Results.NotFound();
        }

        var description = level is null
            ? $"{movement.MovementNumber}: Approved"
            : $"{movement.MovementNumber}: Approved by {level.Role}{(finished ? "" : " (next level pending)")}";
        await eventLogger.LogAsync(EntityName, movement.Id, description, EventAction.Updated, cancellationToken);

        return Results.Ok(AssetMovementResponse.FromEntity(movement));
    }

    private static async Task<IResult> RejectMovementAsync(
        string id,
        RejectMovementRequest? request,
        IAssetMovementRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var (movement, problem) = await LoadAsync(id, repository, currentUser, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        if (movement!.Status != AssetMovementStatus.Requested)
        {
            return Conflict("Status", $"A movement that is {movement.Status} cannot be rejected");
        }

        if (MovementWorkflow.Refusal(movement, currentUser.GetCurrentUser()?.UserName) is { } refusal)
        {
            return Results.Json(new { message = refusal }, statusCode: StatusCodes.Status403Forbidden);
        }

        var reason = Text.Clean(request?.Reason);
        if (reason is null)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["Reason"] = ["A rejection reason is required"] });
        }

        var actor = Actor(currentUser);
        var now = DateTime.UtcNow;
        MovementWorkflow.Reject(movement, actor, now, reason);
        movement.Status = AssetMovementStatus.Rejected;
        movement.ApprovedBy = actor;
        movement.ApprovedAt = now;
        movement.RejectionReason = reason;

        Stamp(movement, currentUser);
        if (!await repository.UpdateAsync(id, movement, cancellationToken))
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(EntityName, movement.Id, $"{movement.MovementNumber}: Rejected", EventAction.Updated, cancellationToken);

        return Results.Ok(AssetMovementResponse.FromEntity(movement));
    }

    private static Task<IResult> DispatchMovementAsync(
        string id, DispatchMovementRequest? request, IAssetMovementRepository repository,
        ICurrentUserAccessor currentUser, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        TransitionAsync(id, [AssetMovementStatus.Approved], AssetMovementStatus.InTransit, repository, currentUser, eventLogger,
            (movement, actor, now) =>
            {
                movement.DispatchedBy = actor;
                movement.DispatchedAt = request?.DispatchedAt ?? now;
                movement.Carrier = Text.Clean(request?.Carrier);
                movement.TrackingReference = Text.Clean(request?.TrackingReference);
                movement.Remarks = Text.Clean(request?.Remarks) ?? movement.Remarks;
                return null;
            },
            cancellationToken);

    private static Task<IResult> ReceiveMovementAsync(
        string id, ReceiveMovementRequest? request, IAssetMovementRepository repository,
        ICurrentUserAccessor currentUser, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        TransitionAsync(id, [AssetMovementStatus.InTransit], AssetMovementStatus.Received, repository, currentUser, eventLogger,
            (movement, actor, now) =>
            {
                var receivedAt = request?.ReceivedAt ?? now;
                if (movement.DispatchedAt is not null && receivedAt < movement.DispatchedAt)
                {
                    return "ReceivedAt cannot be before DispatchedAt";
                }

                movement.ReceivedBy = actor;
                movement.ReceivedAt = receivedAt;
                movement.ReceivedCondition = Text.Clean(request?.ReceivedCondition);
                movement.Remarks = Text.Clean(request?.Remarks) ?? movement.Remarks;
                return null;
            },
            cancellationToken);

    private static Task<IResult> CancelMovementAsync(
        string id, CancelMovementRequest? request, IAssetMovementRepository repository,
        ICurrentUserAccessor currentUser, IEventLogger eventLogger, CancellationToken cancellationToken) =>
        TransitionAsync(id, [AssetMovementStatus.Requested, AssetMovementStatus.Approved, AssetMovementStatus.InTransit],
            AssetMovementStatus.Cancelled, repository, currentUser, eventLogger,
            (movement, _, _) =>
            {
                movement.CancellationReason = Text.Clean(request?.Reason);
                MovementWorkflow.SkipRemaining(movement);
                return null;
            },
            cancellationToken);

    /// <summary>The Cancel button on a draft, or deleting a request that has not moved yet.</summary>
    private static async Task<IResult> DeleteMovementAsync(
        string id,
        IAssetMovementRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var (movement, problem) = await LoadAsync(id, repository, currentUser, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        // Soft delete, so the record stays for the audit trail. Assets that physically moved keep their movement.
        if (movement!.Status is AssetMovementStatus.InTransit or AssetMovementStatus.Received)
        {
            return Conflict("Status", $"A movement that is {movement.Status} cannot be deleted; cancel it instead");
        }

        movement.IsDeleted = true;
        Stamp(movement, currentUser);
        await repository.UpdateAsync(id, movement, cancellationToken);

        await eventLogger.LogAsync(EntityName, movement.Id, movement.MovementNumber, EventAction.Deleted, cancellationToken);

        return Results.NoContent();
    }

    /// <summary>Moves a movement to <paramref name="target"/> when its status is one of <paramref name="from"/>.</summary>
    /// <param name="apply">Sets the step's fields; returns an error message to refuse the step.</param>
    private static async Task<IResult> TransitionAsync(
        string id,
        string[] from,
        string target,
        IAssetMovementRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        Func<AssetMovement, string, DateTime, string?> apply,
        CancellationToken cancellationToken)
    {
        var (movement, problem) = await LoadAsync(id, repository, currentUser, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        if (!from.Contains(movement!.Status))
        {
            return Conflict("Status", $"A movement that is {movement.Status} cannot be marked {target}");
        }

        var error = apply(movement, Actor(currentUser), DateTime.UtcNow);
        if (error is not null)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["Request"] = [error] });
        }

        movement.Status = target;
        Stamp(movement, currentUser);

        if (!await repository.UpdateAsync(id, movement, cancellationToken))
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(EntityName, movement.Id, $"{movement.MovementNumber}: {target}", EventAction.Updated, cancellationToken);

        return Results.Ok(AssetMovementResponse.FromEntity(movement));
    }

    private static async Task<AssetMovement> SaveNewAsync(
        AssetMovementRequest request,
        string status,
        IAssetMovementRepository repository,
        ISequenceGenerator sequenceGenerator,
        MovementApprovalSettings settings,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var user = currentUser.GetCurrentUser();
        var actor = Actor(currentUser);
        var now = DateTime.UtcNow;
        var nextSequence = await sequenceGenerator.GetNextValueAsync($"{SequencePrefix}{now.Year}", cancellationToken);

        var movement = new AssetMovement
        {
            MovementNumber = $"{NumberPrefix}{now.Year}-{nextSequence:D4}",
            RequestedBy = actor,
            RequestedByName = actor,
            Status = status,
            ClientId = user?.ClientId,
            TenantId = user?.TenantId,
            CreatedBy = actor,
            CreatedAt = now
        };
        request.ApplyTo(movement);
        movement.ApprovalSteps = MovementWorkflow.BuildSteps(request.Approvers, settings);

        if (status == AssetMovementStatus.Requested)
        {
            movement.RequestedAt = now;
            MovementWorkflow.Start(movement);
        }

        movement = await repository.CreateAsync(movement, cancellationToken);

        await eventLogger.LogAsync(EntityName, movement.Id, movement.MovementNumber, EventAction.Created, cancellationToken);

        return movement;
    }

    /// <summary>A visible movement; a draft only for the user who started it.</summary>
    private static async Task<(AssetMovement? Movement, IResult? Problem)> LoadAsync(
        string id,
        IAssetMovementRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return (null, InvalidId("asset movement"));
        }

        var movement = await repository.GetByIdAsync(id, cancellationToken);
        if (!Visible(movement, currentUser)
            || (movement!.Status == AssetMovementStatus.Draft
                && !MovementWorkflow.IsRequester(movement, currentUser.GetCurrentUser()?.UserName)))
        {
            return (null, Results.NotFound());
        }

        return (movement, null);
    }

    /// <summary>The saved draft as a form, so submit runs the same checks as a direct create.</summary>
    private static AssetMovementRequest FormOf(AssetMovement movement) => new(
        movement.MovementType,
        movement.Assets,
        movement.FromLocation,
        movement.ToLocation,
        movement.Reason,
        movement.Priority,
        movement.ScheduledDate,
        movement.Remarks,
        movement.Attachments,
        movement.Title,
        movement.BusinessUnit,
        movement.RequestedByName,
        // Already checked when saved; a draft whose date has since passed is still caught here.
        movement.RequiredBy);

    /// <summary>409 when any requested asset is already part of another open movement.</summary>
    private static async Task<IResult?> BusyAssetsAsync(
        IAssetMovementRepository repository,
        IEnumerable<MovementAsset> assets,
        string? excludeId,
        CancellationToken cancellationToken)
    {
        var assetIds = assets.Select(asset => asset.AssetId.Trim()).ToHashSet(StringComparer.Ordinal);
        var open = await repository.GetOpenForAssetsAsync(assetIds, excludeId, cancellationToken);
        if (open.Count == 0)
        {
            return null;
        }

        var clashes = open
            .SelectMany(movement => movement.Assets
                .Where(asset => assetIds.Contains(asset.AssetId))
                .Select(asset => $"{asset.AssetTag ?? asset.AssetId} ({movement.MovementNumber})"))
            .Distinct();

        return Conflict("Assets", $"Already in an open movement: {string.Join(", ", clashes)}");
    }
}
