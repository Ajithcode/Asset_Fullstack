using A360.MovementCustody.Api.Contracts;
using A360.MovementCustody.Api.Integration;
using A360.MovementCustody.Integration.Administration;
using A360.MovementCustody.Integration.Availability;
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

        // Writes only on assets within the caller's sites and categories.
        group.AddEndpointFilter(AssetScopeFilter.For<IAssetMovementRepository, AssetMovement>());

        group.MapGet("", GetMovementsAsync).WithName("GetAssetMovements");
        group.MapGet("/options", GetOptions).WithName("GetAssetMovementOptions");
        group.MapGet("/summary", GetSummaryAsync).WithName("GetAssetMovementSummary");
        group.MapGet("/asset-options", GetAssetOptionsAsync).WithName("GetAssetMovementAssetOptions");
        group.MapGet("/workflow-template", GetWorkflowTemplate).WithName("GetAssetMovementWorkflowTemplate");
        group.MapGet("/drafts", GetMyDraftsAsync).WithName("GetMyAssetMovementDrafts");
        group.MapGet("/{id}", GetMovementByIdAsync).WithName("GetAssetMovementById");
        group.MapGet("/{id}/workflow", GetWorkflowAsync).WithName("GetAssetMovementWorkflow");
        group.MapGet("/{id}/tracking", GetTrackingAsync).WithName("GetAssetMovementTracking");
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

    /// <summary>Movement types come from the Movement Type master (Master Data Management).</summary>
    private static async Task<IResult> GetOptions(
        MovementCustodyIntegration integration, ICurrentUserAccessor currentUser, CancellationToken cancellationToken) =>
        Results.Ok(new AssetMovementOptionsResponse(
            (await integration.MasterLists.GetAsync(MasterList.MovementTypes, currentUser.GetCurrentUser()?.ClientId, null, cancellationToken))
                .Select(item => item.Name).ToList(),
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

    /// <summary>Where the movement's assets are now (Tracking &amp; IoT), with distance and ETA to the destination while In Transit.</summary>
    private static async Task<IResult> GetTrackingAsync(
        string id,
        IAssetMovementRepository repository,
        MovementTracking tracking,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var (movement, problem) = await LoadAsync(id, repository, currentUser, cancellationToken);
        return problem ?? Results.Ok(await tracking.GetAsync(movement!, DateTime.UtcNow, cancellationToken));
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
        MovementCustodyIntegration integration,
        MovementApprovalSettings settings,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var errors = request.Validate();
        await CheckMovementTypeAsync(errors, "MovementType", request.MovementType, integration, currentUser, cancellationToken);
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        try
        {
            // The open-movement check, lifecycle and policies run inside the transaction that saves the request.
            var movement = await integration.Guard.SaveAsync(
                Availability([request], null, currentUser),
                token => SaveNewAsync(request, AssetMovementStatus.Requested, repository, integration, settings, currentUser, token),
                cancellationToken: cancellationToken);

            await eventLogger.LogAsync(EntityName, movement.Id, movement.MovementNumber, EventAction.Created, cancellationToken);
            return Results.Created($"/api/asset-movements/{movement.Id}", AssetMovementResponse.FromEntity(movement));
        }
        catch (AvailabilityBlockedException blocked)
        {
            return MovementCustodyIntegration.Blocked(blocked, "Assets", AssetLabel(request.Assets));
        }
    }

    /// <summary>
    /// Step 1 "Next": saves what is filled in so far as a Draft and gives it its request number.
    /// Later steps update it with PUT /{id}; "Submit Request" is POST /{id}/submit.
    /// </summary>
    private static async Task<IResult> CreateDraftAsync(
        AssetMovementRequest request,
        IAssetMovementRepository repository,
        MovementCustodyIntegration integration,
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

        // A draft holds nothing, so it is not checked against other bookings until it is submitted.
        var movement = await SaveNewAsync(request, AssetMovementStatus.Draft, repository, integration, settings, currentUser, cancellationToken);
        await eventLogger.LogAsync(EntityName, movement.Id, movement.MovementNumber, EventAction.Created, cancellationToken);

        return Results.Created($"/api/asset-movements/{movement.Id}", AssetMovementResponse.FromEntity(movement));
    }

    /// <summary>The Bulk Request button. Every request is checked first; nothing is saved if any one fails.</summary>
    private static async Task<IResult> CreateBulkMovementsAsync(
        BulkAssetMovementRequest bulk,
        IAssetMovementRepository repository,
        MovementCustodyIntegration integration,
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

            await CheckMovementTypeAsync(errors, $"Requests[{index}].MovementType", request.MovementType, integration, currentUser, cancellationToken);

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

        List<AssetMovement> created;
        try
        {
            // One transaction for the whole batch: all requests are saved, or none.
            created = await integration.Guard.SaveAsync(
                Availability(bulk.Requests, null, currentUser),
                async token =>
                {
                    var saved = new List<AssetMovement>();
                    foreach (var request in bulk.Requests)
                    {
                        saved.Add(await SaveNewAsync(request, AssetMovementStatus.Requested, repository, integration, settings, currentUser, token));
                    }

                    return saved;
                },
                cancellationToken: cancellationToken);
        }
        catch (AvailabilityBlockedException blocked)
        {
            return MovementCustodyIntegration.Blocked(blocked, "Requests", AssetLabel(bulk.Requests.SelectMany(request => request.Assets ?? [])));
        }

        foreach (var movement in created)
        {
            await eventLogger.LogAsync(EntityName, movement.Id, movement.MovementNumber, EventAction.Created, cancellationToken);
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
        MovementCustodyIntegration integration,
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
        if (!isDraft)
        {
            await CheckMovementTypeAsync(errors, "MovementType", request.MovementType, integration, currentUser, cancellationToken);
        }

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        request.ApplyTo(movement);
        if (request.Approvers is not null || movement.ApprovalSteps.Count == 0)
        {
            var approvers = request.Approvers
                ?? await integration.MovementApproversAsync(AssetIds(movement), movement.ClientId, cancellationToken);
            movement.ApprovalSteps = MovementWorkflow.BuildSteps(approvers, settings);
            if (!isDraft)
            {
                MovementWorkflow.Start(movement);
            }
        }

        Stamp(movement, currentUser);

        bool updated;
        try
        {
            updated = isDraft
                ? await repository.UpdateAsync(id, movement, cancellationToken)
                : await integration.Guard.SaveAsync(
                    Availability([request], id, currentUser),
                    token => repository.UpdateAsync(id, movement, token),
                    cancellationToken: cancellationToken);
        }
        catch (AvailabilityBlockedException blocked)
        {
            return MovementCustodyIntegration.Blocked(blocked, "Assets", AssetLabel(request.Assets));
        }

        if (!updated)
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
        MovementCustodyIntegration integration,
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

        var form = FormOf(movement);
        var errors = form.Validate();
        await CheckMovementTypeAsync(errors, "MovementType", movement.MovementType, integration, currentUser, cancellationToken);
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        if (movement.ApprovalSteps.Count == 0)
        {
            movement.ApprovalSteps = MovementWorkflow.BuildSteps(
                await integration.MovementApproversAsync(AssetIds(movement), movement.ClientId, cancellationToken), settings);
        }

        MovementWorkflow.Start(movement);
        movement.Status = AssetMovementStatus.Requested;
        movement.RequestedAt = DateTime.UtcNow;
        Stamp(movement, currentUser);

        bool updated;
        try
        {
            updated = await integration.Guard.SaveAsync(
                Availability([form], id, currentUser),
                token => repository.UpdateAsync(id, movement, token),
                cancellationToken: cancellationToken);
        }
        catch (AvailabilityBlockedException blocked)
        {
            return MovementCustodyIntegration.Blocked(blocked, "Assets", AssetLabel(movement.Assets));
        }

        if (!updated)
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
        ICallerAccessProvider accessProvider,
        ApprovalTaskSyncSettings approvalSettings,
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

        var refusal = MovementWorkflow.Refusal(movement, currentUser.GetCurrentUser()?.UserName)
            ?? await ApproverRoles.RefusalAsync(MovementWorkflow.Current(movement), accessProvider, approvalSettings, cancellationToken);
        if (refusal is not null)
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
        await eventLogger.LogWithReasonAsync(EntityName, movement.Id, description, EventAction.Approved, remarks, cancellationToken: cancellationToken);

        return Results.Ok(AssetMovementResponse.FromEntity(movement));
    }

    private static async Task<IResult> RejectMovementAsync(
        string id,
        RejectMovementRequest? request,
        IAssetMovementRepository repository,
        ICallerAccessProvider accessProvider,
        ApprovalTaskSyncSettings approvalSettings,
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

        var refusal = MovementWorkflow.Refusal(movement, currentUser.GetCurrentUser()?.UserName)
            ?? await ApproverRoles.RefusalAsync(MovementWorkflow.Current(movement), accessProvider, approvalSettings, cancellationToken);
        if (refusal is not null)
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

        await eventLogger.LogWithReasonAsync(EntityName, movement.Id, $"{movement.MovementNumber}: Rejected", EventAction.Rejected, reason, cancellationToken: cancellationToken);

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

        if (target == AssetMovementStatus.Cancelled)
        {
            await eventLogger.LogWithReasonAsync(EntityName, movement.Id, $"{movement.MovementNumber}: {target}", EventAction.Cancelled,
                movement.CancellationReason, cancellationToken: cancellationToken);
        }
        else
        {
            await eventLogger.LogAsync(EntityName, movement.Id, $"{movement.MovementNumber}: {target}", EventAction.Updated, cancellationToken);
        }

        return Results.Ok(AssetMovementResponse.FromEntity(movement));
    }

    /// <summary>Numbers and saves a new movement; the caller logs the event once the save has committed.</summary>
    private static async Task<AssetMovement> SaveNewAsync(
        AssetMovementRequest request,
        string status,
        IAssetMovementRepository repository,
        MovementCustodyIntegration integration,
        MovementApprovalSettings settings,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var user = currentUser.GetCurrentUser();
        var actor = Actor(currentUser);
        var now = DateTime.UtcNow;
        var number = await integration.NextNumberAsync("Asset Movement",
            new NumberingDefault($"{SequencePrefix}{now.Year}", next => $"{NumberPrefix}{now.Year}-{next:D4}"), user?.ClientId, cancellationToken);

        var movement = new AssetMovement
        {
            MovementNumber = number,
            RequestedBy = actor,
            RequestedByName = actor,
            Status = status,
            ClientId = user?.ClientId,
            TenantId = user?.TenantId,
            CreatedBy = actor,
            CreatedAt = now
        };
        request.ApplyTo(movement);
        var approvers = request.Approvers ?? await integration.MovementApproversAsync(AssetIds(movement), user?.ClientId, cancellationToken);
        movement.ApprovalSteps = MovementWorkflow.BuildSteps(approvers, settings);

        if (status == AssetMovementStatus.Requested)
        {
            movement.RequestedAt = now;
            MovementWorkflow.Start(movement);
        }

        return await repository.CreateAsync(movement, cancellationToken);
    }

    private static List<string> AssetIds(AssetMovement movement) =>
        movement.Assets.Select(asset => asset.AssetId).Where(id => !string.IsNullOrWhiteSpace(id)).Distinct().ToList();

    /// <summary>What a movement request asks the availability guard: its assets, their movement type and its dates.</summary>
    private static AvailabilityRequest Availability(IEnumerable<AssetMovementRequest> requests, string? excludeMovementId, ICurrentUserAccessor currentUser)
    {
        var list = requests.ToList();
        var types = new Dictionary<string, string>(StringComparer.Ordinal);
        var sites = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var request in list)
        {
            foreach (var asset in request.Assets ?? [])
            {
                if (string.IsNullOrWhiteSpace(asset?.AssetId))
                {
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(request.MovementType))
                {
                    types[asset.AssetId.Trim()] = request.MovementType.Trim();
                }

                if (!string.IsNullOrWhiteSpace(request.ToLocation?.SiteId))
                {
                    sites[asset.AssetId.Trim()] = request.ToLocation.SiteId.Trim();
                }
            }
        }

        var from = list.Select(request => request.ScheduledDate?.ToUniversalTime()).Where(date => date is not null).Min() ?? DateTime.UtcNow;
        var until = list.Select(request => request.RequiredBy?.ToUniversalTime()).Where(date => date is not null).Max();
        var to = until is { } required && required > from ? required : from.AddHours(1);

        return new AvailabilityRequest(
            AvailabilityOperation.Movement,
            list.SelectMany(request => request.Assets ?? []).Select(asset => asset?.AssetId?.Trim())
                .OfType<string>().Where(id => id.Length > 0).Distinct().ToList(),
            from, to,
            ExcludeMovementId: excludeMovementId,
            ClientId: currentUser.GetCurrentUser()?.ClientId,
            MovementTypeByAsset: types,
            DestinationSiteByAsset: sites);
    }

    /// <summary>The movement type must be an active entry of the Movement Type master (code or name).</summary>
    private static async Task CheckMovementTypeAsync(
        Dictionary<string, string[]> errors, string field, string? movementType, MovementCustodyIntegration integration,
        ICurrentUserAccessor currentUser, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(movementType) || errors.ContainsKey(field))
        {
            return;
        }

        if (await integration.MasterLists.FindAsync(MasterList.MovementTypes, movementType, currentUser.GetCurrentUser()?.ClientId, cancellationToken) is null)
        {
            errors[field] = [$"'{movementType}' is not an active movement type"];
        }
    }

    private static Func<string, string> AssetLabel(IEnumerable<MovementAsset?>? assets)
    {
        var byId = (assets ?? []).OfType<MovementAsset>().Where(asset => !string.IsNullOrWhiteSpace(asset.AssetId))
            .GroupBy(asset => asset.AssetId.Trim()).ToDictionary(group => group.Key, group => group.First().AssetTag ?? group.Key);
        return assetId => byId.GetValueOrDefault(assetId, assetId);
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
}
