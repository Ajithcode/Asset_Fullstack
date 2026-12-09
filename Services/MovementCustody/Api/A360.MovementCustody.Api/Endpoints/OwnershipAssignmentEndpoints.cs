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

/// <summary>Assignment &amp; Ownership: which user, department, location or vendor each asset is assigned to.</summary>
public static class OwnershipAssignmentEndpoints
{
    private const string EntityName = "OwnershipAssignment";
    private const string SequenceName = "ownership_assignment_number";
    private const string NumberPrefix = "ASN-";

    public static RouteGroupBuilder MapOwnershipAssignmentEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/ownership-assignments")
            .WithTags("OwnershipAssignments");

        // Writes only on assets within the caller's sites and categories.
        group.AddEndpointFilter(AssetScopeFilter.For<IOwnershipAssignmentRepository, OwnershipAssignment>());

        group.MapGet("", GetAssignmentsAsync).WithName("GetOwnershipAssignments");
        group.MapGet("/options", GetOptions).WithName("GetOwnershipAssignmentOptions");
        group.MapGet("/assets/{assetId}/current", GetCurrentForAssetAsync).WithName("GetCurrentAssetOwnership");
        group.MapGet("/assets/{assetId}/history", GetHistoryForAssetAsync).WithName("GetAssetOwnershipHistory");
        group.MapGet("/{id}", GetAssignmentByIdAsync).WithName("GetOwnershipAssignmentById");
        group.MapPost("", CreateAssignmentsAsync).WithName("CreateOwnershipAssignments");
        group.MapPut("/{id}", UpdateAssignmentAsync).WithName("UpdateOwnershipAssignment");
        group.MapPost("/{id}/release", ReleaseAssignmentAsync).WithName("ReleaseOwnershipAssignment");
        group.MapPost("/{id}/reassign", ReassignAsync).WithName("ReassignOwnershipAssignment");
        group.MapDelete("/{id}", DeleteAssignmentAsync).WithName("DeleteOwnershipAssignment");

        return group;
    }

    private static async Task<IResult> GetAssignmentsAsync(
        string? search,
        string? status,
        string? assignmentType,
        string? assetId,
        string? assignedToId,
        string? clientId,
        IOwnershipAssignmentRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var expiredOnly = string.Equals(status, OwnershipAssignmentStatus.Expired, StringComparison.OrdinalIgnoreCase);
        var assignments = await repository.SearchAsync(
            new OwnershipAssignmentFilter(
                search,
                expiredOnly ? null : status,
                OwnershipAssignmentTypes.Normalize(assignmentType) ?? Text.Clean(assignmentType),
                assetId,
                assignedToId,
                expiredOnly,
                ClientScope(currentUser, clientId)),
            cancellationToken);

        return Results.Ok(assignments.Select(OwnershipAssignmentResponse.FromEntity));
    }

    private static IResult GetOptions() => Results.Ok(new OwnershipAssignmentOptionsResponse(
        OwnershipAssignmentTypes.All,
        OwnershipAssignmentStatus.All,
        MovementCustodyValidationExtensions.OwnershipRemarksMaxLength));

    private static async Task<IResult> GetCurrentForAssetAsync(
        string assetId,
        IOwnershipAssignmentRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var assignment = await repository.GetActiveForAssetAsync(assetId, cancellationToken);
        return Visible(assignment, currentUser)
            ? Results.Ok(OwnershipAssignmentResponse.FromEntity(assignment!))
            : Results.NotFound(new { message = "The asset is not assigned to anyone." });
    }

    private static async Task<IResult> GetHistoryForAssetAsync(
        string assetId,
        IOwnershipAssignmentRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var assignments = await repository.GetHistoryForAssetAsync(assetId, cancellationToken);
        return Results.Ok(assignments
            .Where(assignment => Visible(assignment, currentUser))
            .Select(OwnershipAssignmentResponse.FromEntity));
    }

    private static async Task<IResult> GetAssignmentByIdAsync(
        string id,
        IOwnershipAssignmentRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return InvalidId("ownership assignment");
        }

        var assignment = await repository.GetByIdAsync(id, cancellationToken);
        if (!Visible(assignment, currentUser))
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(EntityName, assignment!.Id, assignment.AssignmentNumber, EventAction.Viewed, cancellationToken);

        return Results.Ok(OwnershipAssignmentResponse.FromEntity(assignment));
    }

    /// <summary>The Assign Asset button: one assignment per selected asset. Nothing is saved if any asset is already assigned.</summary>
    private static async Task<IResult> CreateAssignmentsAsync(
        CreateOwnershipAssignmentRequest request,
        IOwnershipAssignmentRepository repository,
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

        var assets = request.Assets!
            .GroupBy(asset => asset.AssetId!.Trim(), StringComparer.Ordinal)
            .Select(group => group.First() with { AssetId = group.Key })
            .ToList();
        var effectiveFrom = request.EffectiveFrom!.Value.Date;

        // Check every asset first so a partly saved batch is not left behind.
        var conflicts = new List<string>();
        foreach (var asset in assets)
        {
            var active = await repository.GetActiveForAssetAsync(asset.AssetId!, cancellationToken);
            if (active is not null && Overlaps(active, effectiveFrom))
            {
                conflicts.Add($"{asset.AssetTag ?? asset.AssetId} is already assigned to {active.AssignedTo.Name} ({active.AssignmentNumber})");
            }
        }

        if (conflicts.Count > 0)
        {
            return Results.ValidationProblem(
                new Dictionary<string, string[]> { ["Assets"] = [.. conflicts, "Release the current assignment first"] },
                statusCode: StatusCodes.Status409Conflict);
        }

        var user = currentUser.GetCurrentUser();
        var actor = Actor(currentUser);
        var assignee = new OwnershipAssignee
        {
            Id = Text.Clean(request.AssignedTo!.Id),
            Code = Text.Clean(request.AssignedTo.Code),
            Name = request.AssignedTo.Name.Trim()
        };
        var created = new List<OwnershipAssignment>();

        foreach (var asset in assets)
        {
            var number = await numbering.NextAsync("Movement & Custody", "Ownership Assignment", new NumberingDefault(SequenceName, next => $"{NumberPrefix}{next:D6}"), user?.ClientId, cancellationToken);
            var assignment = await repository.CreateAsync(new OwnershipAssignment
            {
                AssignmentNumber = number,
                AssetId = asset.AssetId!,
                AssetTag = Text.Clean(asset.AssetTag),
                AssetName = Text.Clean(asset.AssetName),
                AssignmentType = OwnershipAssignmentTypes.Normalize(request.AssignmentType)!,
                AssignedTo = new OwnershipAssignee { Id = assignee.Id, Code = assignee.Code, Name = assignee.Name },
                EffectiveFrom = effectiveFrom,
                EffectiveTo = request.EffectiveTo?.Date,
                Remarks = Text.Clean(request.Remarks),
                AssignedBy = actor,
                Status = OwnershipAssignmentStatus.Active,
                ClientId = user?.ClientId,
                TenantId = user?.TenantId,
                CreatedBy = actor,
                CreatedAt = DateTime.UtcNow
            }, cancellationToken);

            await eventLogger.LogAsync(EntityName, assignment.Id, assignment.AssignmentNumber, EventAction.Created, cancellationToken);
            created.Add(assignment);
        }

        return Results.Created("/api/ownership-assignments", created.Select(OwnershipAssignmentResponse.FromEntity));
    }

    private static async Task<IResult> UpdateAssignmentAsync(
        string id,
        UpdateOwnershipAssignmentRequest request,
        IOwnershipAssignmentRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var (assignment, problem) = await LoadActiveAsync(id, repository, currentUser, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        var errors = request.Validate(assignment!);
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        request.ApplyTo(assignment!);
        return await SaveAsync(assignment!, repository, currentUser, eventLogger, assignment!.AssignmentNumber, cancellationToken);
    }

    private static async Task<IResult> ReleaseAssignmentAsync(
        string id,
        ReleaseOwnershipAssignmentRequest? request,
        IOwnershipAssignmentRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var (assignment, problem) = await LoadActiveAsync(id, repository, currentUser, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        var releasedAt = (request?.ReleasedAt ?? DateTime.UtcNow).Date;
        if (releasedAt < assignment!.EffectiveFrom.Date)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["ReleasedAt"] = ["ReleasedAt cannot be before EffectiveFrom"]
            });
        }

        if (request?.Remarks?.Trim().Length > MovementCustodyValidationExtensions.OwnershipRemarksMaxLength)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["Remarks"] = [$"Remarks cannot be longer than {MovementCustodyValidationExtensions.OwnershipRemarksMaxLength} characters"]
            });
        }

        assignment.Status = OwnershipAssignmentStatus.Released;
        assignment.EffectiveTo = releasedAt;
        assignment.ReleasedAt = DateTime.UtcNow;
        assignment.ReleasedBy = Actor(currentUser);
        assignment.ReleaseRemarks = Text.Clean(request?.Remarks);

        return await SaveAsync(assignment, repository, currentUser, eventLogger, $"{assignment.AssignmentNumber}: Released", cancellationToken);
    }

    /// <summary>Releases the Active assignment and assigns the asset to someone else from the same day.</summary>
    private static async Task<IResult> ReassignAsync(
        string id,
        ReassignOwnershipRequest request,
        IOwnershipAssignmentRepository repository,
        INumberingService numbering,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var (current, problem) = await LoadActiveAsync(id, repository, currentUser, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        var errors = request.Validate(current!);
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var effectiveFrom = (request.EffectiveFrom ?? DateTime.UtcNow).Date;
        var actor = Actor(currentUser);
        var user = currentUser.GetCurrentUser();

        current!.Status = OwnershipAssignmentStatus.Released;
        current.EffectiveTo = effectiveFrom;
        current.ReleasedAt = DateTime.UtcNow;
        current.ReleasedBy = actor;
        current.ReleaseRemarks = "Reassigned";
        Stamp(current, currentUser);

        if (!await repository.UpdateAsync(current.Id, current, cancellationToken))
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(EntityName, current.Id, $"{current.AssignmentNumber}: Released (reassigned)", EventAction.Updated, cancellationToken);

        var number = await numbering.NextAsync("Movement & Custody", "Ownership Assignment", new NumberingDefault(SequenceName, next => $"{NumberPrefix}{next:D6}"), user?.ClientId, cancellationToken);
        var reassigned = await repository.CreateAsync(new OwnershipAssignment
        {
            AssignmentNumber = number,
            AssetId = current.AssetId,
            AssetTag = current.AssetTag,
            AssetName = current.AssetName,
            AssignmentType = OwnershipAssignmentTypes.Normalize(request.AssignmentType) ?? current.AssignmentType,
            AssignedTo = new OwnershipAssignee
            {
                Id = Text.Clean(request.AssignedTo!.Id),
                Code = Text.Clean(request.AssignedTo.Code),
                Name = request.AssignedTo.Name.Trim()
            },
            EffectiveFrom = effectiveFrom,
            EffectiveTo = request.EffectiveTo?.Date,
            Remarks = Text.Clean(request.Remarks),
            AssignedBy = actor,
            PreviousAssignmentId = current.Id,
            IsReassignment = true,
            Status = OwnershipAssignmentStatus.Active,
            ClientId = current.ClientId ?? user?.ClientId,
            TenantId = current.TenantId ?? user?.TenantId,
            CreatedBy = actor,
            CreatedAt = DateTime.UtcNow
        }, cancellationToken);

        await eventLogger.LogAsync(EntityName, reassigned.Id, $"{reassigned.AssignmentNumber}: Reassigned from {current.AssignmentNumber}", EventAction.Created, cancellationToken);

        return Results.Ok(OwnershipAssignmentResponse.FromEntity(reassigned));
    }

    private static async Task<IResult> DeleteAssignmentAsync(
        string id,
        IOwnershipAssignmentRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return InvalidId("ownership assignment");
        }

        var assignment = await repository.GetByIdAsync(id, cancellationToken);
        if (!Visible(assignment, currentUser))
        {
            return Results.NotFound();
        }

        // Released assignments are the asset's ownership history and stay; only an Active one made by mistake can be removed.
        if (assignment!.Status != OwnershipAssignmentStatus.Active)
        {
            return Conflict("Status", "Only an Active assignment can be deleted");
        }

        assignment.IsDeleted = true;
        Stamp(assignment, currentUser);
        await repository.UpdateAsync(id, assignment, cancellationToken);

        await eventLogger.LogAsync(EntityName, assignment.Id, assignment.AssignmentNumber, EventAction.Deleted, cancellationToken);

        return Results.NoContent();
    }

    /// <summary>An Active assignment blocks a new one unless it ends before the new one starts.</summary>
    private static bool Overlaps(OwnershipAssignment active, DateTime effectiveFrom) =>
        active.EffectiveTo is null || active.EffectiveTo.Value.Date >= effectiveFrom;

    /// <summary>Loads a visible Active assignment, or the response to send instead.</summary>
    private static async Task<(OwnershipAssignment? Assignment, IResult? Problem)> LoadActiveAsync(
        string id,
        IOwnershipAssignmentRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return (null, InvalidId("ownership assignment"));
        }

        var assignment = await repository.GetByIdAsync(id, cancellationToken);
        if (!Visible(assignment, currentUser))
        {
            return (null, Results.NotFound());
        }

        return assignment!.Status == OwnershipAssignmentStatus.Active
            ? (assignment, null)
            : (null, Conflict("Status", $"This assignment is already {assignment.Status}"));
    }

    private static async Task<IResult> SaveAsync(
        OwnershipAssignment assignment,
        IOwnershipAssignmentRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        string description,
        CancellationToken cancellationToken)
    {
        Stamp(assignment, currentUser);

        if (!await repository.UpdateAsync(assignment.Id, assignment, cancellationToken))
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(EntityName, assignment.Id, description, EventAction.Updated, cancellationToken);

        return Results.Ok(OwnershipAssignmentResponse.FromEntity(assignment));
    }
}
