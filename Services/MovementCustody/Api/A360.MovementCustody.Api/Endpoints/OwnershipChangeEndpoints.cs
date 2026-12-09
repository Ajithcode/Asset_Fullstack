using A360.MovementCustody.Api.Integration;
using A360.MovementCustody.Api.Contracts;
using A360.MovementCustody.Api.Validation;
using A360.MovementCustody.Domain.Entities;
using A360.MovementCustody.Repository.Repositories;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Repository.Repositories;
using A360.Repository.Sequences;
using A360.Security;
using static A360.MovementCustody.Api.Endpoints.EndpointSupport;

namespace A360.MovementCustody.Api.Endpoints;

/// <summary>Change Ownership: requests to change an asset's owner or ownership type, approved or rejected before they apply.</summary>
public static class OwnershipChangeEndpoints
{
    private const string EntityName = "OwnershipChangeRequest";
    private const string SequenceName = "ownership_change_number";
    private const string NumberPrefix = "OWC-";

    public static RouteGroupBuilder MapOwnershipChangeEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/ownership-changes")
            .WithTags("OwnershipChanges");

        // Writes only on assets within the caller's sites and categories.
        group.AddEndpointFilter(AssetScopeFilter.For<IOwnershipChangeRequestRepository, OwnershipChangeRequest>());

        group.MapGet("", GetChangesAsync).WithName("GetOwnershipChanges");
        group.MapGet("/options", GetOptions).WithName("GetOwnershipChangeOptions");
        group.MapGet("/{id}", GetChangeByIdAsync).WithName("GetOwnershipChangeById");
        group.MapPost("", CreateChangesAsync).WithName("CreateOwnershipChanges");
        group.MapPost("/{id}/approve", ApproveAsync).WithName("ApproveOwnershipChange");
        group.MapPost("/{id}/reject", RejectAsync).WithName("RejectOwnershipChange");
        group.MapPost("/{id}/cancel", CancelAsync).WithName("CancelOwnershipChange");

        return group;
    }

    private static async Task<IResult> GetChangesAsync(
        string? search,
        string? status,
        string? assetId,
        string? clientId,
        IOwnershipChangeRequestRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var changes = await repository.SearchAsync(
            new OwnershipChangeFilter(
                search,
                OwnershipChangeStatus.Normalize(status) ?? Text.Clean(status),
                Text.Clean(assetId),
                null,
                ClientScope(currentUser, clientId)),
            cancellationToken);

        return Results.Ok(changes.Select(OwnershipChangeResponse.FromEntity));
    }

    private static IResult GetOptions() => Results.Ok(new OwnershipChangeOptionsResponse(
        OwnershipTypes.All,
        OwnershipChangeStatus.All,
        MovementCustodyValidationExtensions.OwnershipRemarksMaxLength));

    private static async Task<IResult> GetChangeByIdAsync(
        string id,
        IOwnershipChangeRequestRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return InvalidId("ownership change");
        }

        var change = await repository.GetByIdAsync(id, cancellationToken);
        return Visible(change, currentUser)
            ? Results.Ok(OwnershipChangeResponse.FromEntity(change!))
            : Results.NotFound();
    }

    /// <summary>One Pending Approval request per asset. Nothing is saved if any asset already has a pending request.</summary>
    private static async Task<IResult> CreateChangesAsync(
        CreateOwnershipChangeRequest request,
        IOwnershipChangeRequestRepository repository,
        IRegisteredAssetReader assetReader,
        INumberingService numbering,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var errors = request.Validate();
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var assetIds = request.Assets!
            .GroupBy(asset => asset.AssetId!.Trim(), StringComparer.Ordinal)
            .Select(group => group.First() with { AssetId = group.Key })
            .ToList();
        var toOwner = Text.Clean(request.ToOwner);
        var toOwnershipType = OwnershipTypes.Normalize(request.ToOwnershipType) ?? Text.Clean(request.ToOwnershipType);

        // Check every asset first so a partly saved batch is not left behind.
        var problems = new List<string>();
        var plans = new List<(OwnershipAssetRequest Asset, RegisteredAsset? Registered, string? Owner, string? OwnershipType)>();
        foreach (var asset in assetIds)
        {
            var label = asset.AssetTag ?? asset.AssetId;
            if (await repository.GetPendingForAssetAsync(asset.AssetId!, cancellationToken) is { } pending)
            {
                problems.Add($"{label} already has a pending ownership change ({pending.RequestNumber})");
                continue;
            }

            var registered = await assetReader.FindAsync(asset.AssetId!, cancellationToken);
            var (owner, ownershipType) = await CurrentOwnershipAsync(asset.AssetId!, registered, repository, cancellationToken);
            if (Same(owner, toOwner ?? owner) && Same(ownershipType, toOwnershipType ?? ownershipType))
            {
                problems.Add($"{label} already has this owner and ownership type");
                continue;
            }

            plans.Add((asset, registered, owner, ownershipType));
        }

        if (problems.Count > 0)
        {
            return Results.ValidationProblem(
                new Dictionary<string, string[]> { ["Assets"] = [.. problems] },
                statusCode: StatusCodes.Status409Conflict);
        }

        var user = currentUser.GetCurrentUser();
        var actor = Actor(currentUser);
        var created = new List<OwnershipChangeRequest>();

        foreach (var (asset, registered, owner, ownershipType) in plans)
        {
            var number = await numbering.NextAsync("Movement & Custody", "Ownership Change", new NumberingDefault(SequenceName, next => $"{NumberPrefix}{next:D6}"), user?.ClientId, cancellationToken);
            var change = await repository.CreateAsync(new OwnershipChangeRequest
            {
                RequestNumber = number,
                AssetId = asset.AssetId!,
                AssetTag = Text.Clean(asset.AssetTag) ?? registered?.AssetTag,
                AssetName = Text.Clean(asset.AssetName) ?? registered?.AssetName,
                FromOwner = owner,
                FromOwnershipType = ownershipType,
                // Unchanged parts are copied, so an approved request always holds the full new ownership.
                ToOwner = toOwner ?? owner,
                ToOwnerId = Text.Clean(request.ToOwnerId),
                ToOwnershipType = toOwnershipType ?? ownershipType,
                EffectiveDate = (request.EffectiveDate ?? DateTime.UtcNow).Date,
                Reason = Text.Clean(request.Reason),
                RequestedBy = actor,
                Status = OwnershipChangeStatus.PendingApproval,
                ClientId = user?.ClientId,
                TenantId = user?.TenantId,
                CreatedBy = actor,
                CreatedAt = DateTime.UtcNow
            }, cancellationToken);

            await eventLogger.LogAsync(EntityName, change.Id, change.RequestNumber, EventAction.Created, cancellationToken);
            created.Add(change);
        }

        return Results.Created("/api/ownership-changes", created.Select(OwnershipChangeResponse.FromEntity));
    }

    private static Task<IResult> ApproveAsync(
        string id,
        OwnershipChangeDecisionRequest? request,
        IOwnershipChangeRequestRepository repository,
        ICallerAccessProvider accessProvider,
        ApprovalTaskSyncSettings approvalSettings,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        ErpHandoff erp,
        NotificationPublisher notifications,
        CancellationToken cancellationToken) =>
        DecideAsync(id, OwnershipChangeStatus.Approved, request?.Remarks, false, repository, accessProvider, approvalSettings, currentUser, eventLogger,
            cancellationToken, erp, notifications);

    private static Task<IResult> RejectAsync(
        string id,
        OwnershipChangeDecisionRequest? request,
        IOwnershipChangeRequestRepository repository,
        ICallerAccessProvider accessProvider,
        ApprovalTaskSyncSettings approvalSettings,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        NotificationPublisher notifications,
        CancellationToken cancellationToken) =>
        DecideAsync(id, OwnershipChangeStatus.Rejected, request?.Remarks, true, repository, accessProvider, approvalSettings, currentUser, eventLogger,
            cancellationToken, notifications: notifications);

    private static Task<IResult> CancelAsync(
        string id,
        OwnershipChangeDecisionRequest? request,
        IOwnershipChangeRequestRepository repository,
        ICallerAccessProvider accessProvider,
        ApprovalTaskSyncSettings approvalSettings,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken) =>
        DecideAsync(id, OwnershipChangeStatus.Cancelled, request?.Remarks, false, repository, accessProvider, approvalSettings, currentUser, eventLogger, cancellationToken);

    internal static async Task<IResult> DecideAsync(
        string id,
        string status,
        string? remarks,
        bool remarksRequired,
        IOwnershipChangeRequestRepository repository,
        ICallerAccessProvider accessProvider,
        ApprovalTaskSyncSettings approvalSettings,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken,
        ErpHandoff? erp = null,
        NotificationPublisher? notifications = null)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return InvalidId("ownership change");
        }

        var change = await repository.GetByIdAsync(id, cancellationToken);
        if (!Visible(change, currentUser))
        {
            return Results.NotFound();
        }

        if (change!.Status != OwnershipChangeStatus.PendingApproval)
        {
            return Conflict("Status", $"This request is already {change.Status}");
        }

        // Approving or rejecting needs the approver role, and nobody decides on their own request.
        if (status != OwnershipChangeStatus.Cancelled)
        {
            var userName = currentUser.GetCurrentUser()?.UserName;
            var refusal = userName is not null && string.Equals(userName, change.RequestedBy, StringComparison.OrdinalIgnoreCase)
                ? "You cannot approve or reject your own request"
                : await ApproverRoles.RefusalAsync(approvalSettings.OwnershipChangeApproverRole, null, accessProvider, approvalSettings, cancellationToken);
            if (refusal is not null)
            {
                return Results.Json(new { message = refusal }, statusCode: StatusCodes.Status403Forbidden);
            }
        }

        var remarkErrors = MovementCustodyValidationExtensions.ValidateDecisionRemarks(remarks, remarksRequired);
        if (remarkErrors.Count > 0)
        {
            return Results.ValidationProblem(remarkErrors);
        }

        change.Status = status;
        change.DecidedBy = Actor(currentUser);
        change.DecidedAt = DateTime.UtcNow;
        change.DecisionRemarks = Text.Clean(remarks);
        Stamp(change, currentUser);

        // An approved change is reported to the ERP: the approval and its ERP event commit together.
        var updated = false;
        if (erp is not null && status == OwnershipChangeStatus.Approved)
        {
            await erp.InTransactionAsync(async token =>
            {
                updated = await repository.UpdateAsync(change.Id, change, token);
                if (updated)
                {
                    await erp.OwnershipChangedAsync(change, token);
                }
            }, cancellationToken);
        }
        else
        {
            updated = await repository.UpdateAsync(change.Id, change, cancellationToken);
        }

        if (!updated)
        {
            return Results.NotFound();
        }

        var action = status switch
        {
            OwnershipChangeStatus.Approved => EventAction.Approved,
            OwnershipChangeStatus.Rejected => EventAction.Rejected,
            _ => EventAction.Cancelled
        };
        await eventLogger.LogWithReasonAsync(EntityName, change.Id, $"{change.RequestNumber}: {status}", action, change.DecisionRemarks,
            cancellationToken: cancellationToken);

        // The requester hears about the approval or rejection.
        if (notifications is not null && status is OwnershipChangeStatus.Approved or OwnershipChangeStatus.Rejected)
        {
            await notifications.OwnershipChangeDecidedAsync(change, cancellationToken);
        }

        return Results.Ok(OwnershipChangeResponse.FromEntity(change));
    }

    /// <summary>The asset's latest approved ownership, else what its registration says.</summary>
    private static async Task<(string? Owner, string? OwnershipType)> CurrentOwnershipAsync(
        string assetId,
        RegisteredAsset? registered,
        IOwnershipChangeRequestRepository repository,
        CancellationToken cancellationToken)
    {
        var keys = new[] { assetId, registered?.Id, registered?.RegistrationId }.OfType<string>().Distinct().ToList();
        OwnershipChangeRequest? latest = null;

        foreach (var key in keys)
        {
            var approved = await repository.SearchAsync(
                new OwnershipChangeFilter(null, OwnershipChangeStatus.Approved, key, null, null),
                cancellationToken);
            var candidate = approved.MaxBy(change => change.DecidedAt);
            if (candidate is not null && (latest is null || candidate.DecidedAt > latest.DecidedAt))
            {
                latest = candidate;
            }
        }

        return latest is not null
            ? (latest.ToOwner ?? registered?.Owner, latest.ToOwnershipType ?? registered?.OwnershipType)
            : (registered?.Owner, registered?.OwnershipType);
    }

    private static bool Same(string? left, string? right) =>
        string.Equals(left?.Trim(), right?.Trim(), StringComparison.OrdinalIgnoreCase);
}
