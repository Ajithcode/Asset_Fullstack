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
using ResourceMasterEntity = A360.Wip.Domain.Entities.ResourceMaster;

namespace A360.Wip.Api.Endpoints;

/// <summary>
/// Resource Management API of the WIP / Operations module: people, equipment, tools and facilities.
/// Resources are scoped to the signed-in user's client. One employee or asset can back only one resource.
/// </summary>
public static class ResourceMasterEndpoints
{
    private const string EntityName = "ResourceMaster";
    private const int DefaultPageSize = 10;
    private const int MaxPageSize = 200;

    public static RouteGroupBuilder MapResourceMasterEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/resource-masters")
            .WithTags("ResourceMasters");

        group.MapGet("", GetResourcesAsync).WithName("GetResourceMasters");
        group.MapGet("/summary", GetSummaryAsync).WithName("GetResourceMasterSummary");
        group.MapGet("/filter-options", GetFilterOptionsAsync).WithName("GetResourceMasterFilterOptions");
        group.MapGet("/next-id", GetNextIdAsync).WithName("GetNextResourceMasterId");
        group.MapGet("/export", ExportAsync).WithName("ExportResourceMasters");
        group.MapGet("/asset/{assetId}", GetByAssetIdAsync).WithName("GetResourceMastersByAssetId");
        group.MapGet("/{id}", GetResourceByIdAsync).WithName("GetResourceMasterById");

        group.MapPost("", CreateResourceAsync).WithName("CreateResourceMaster");
        group.MapPut("/{id}", UpdateResourceAsync).WithName("UpdateResourceMaster");
        group.MapPatch("/{id}/status", UpdateStatusAsync).WithName("UpdateResourceMasterStatus");
        group.MapPatch("/{id}/availability", UpdateAvailabilityAsync).WithName("UpdateResourceMasterAvailability");
        group.MapPost("/{id}/duplicate", DuplicateResourceAsync).WithName("DuplicateResourceMaster");
        group.MapDelete("/{id}", DeleteResourceAsync).WithName("DeleteResourceMaster");
        group.MapPost("/bulk-delete", BulkDeleteAsync).WithName("BulkDeleteResourceMasters");

        return group;
    }

    // ------------------------------------------------------------------ queries

    /// <summary>
    /// The grid. type: Person / Equipment / Tool / Facility. sortBy: resourceId (default), resourceName, resourceType,
    /// category, roleSkill, location, availability, utilization, hourlyRate, status, createdAt.
    /// </summary>
    private static async Task<IResult> GetResourcesAsync(
        IResourceMasterRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken,
        string? search = null,
        string? type = null,
        string? category = null,
        string? availability = null,
        string? location = null,
        string? status = null,
        string? sortBy = null,
        string? sortDir = null,
        int page = 1,
        int pageSize = DefaultPageSize)
    {
        page = page < 1 ? 1 : page;
        pageSize = pageSize is < 1 or > MaxPageSize ? DefaultPageSize : pageSize;

        var query = new ResourceMasterQuery(ClientOf(currentUser), search, type, category, availability, location, status);
        var (items, total) = await repository.SearchAsync(query, sortBy, IsDescending(sortDir), page, pageSize, cancellationToken);

        return Results.Ok(new ResourceMasterPageResponse(items.Select(ResourceMasterResponse.FromEntity).ToList(), total, page, pageSize));
    }

    /// <summary>The cards: Total / Active / On Leave / On Job / In Maintenance.</summary>
    private static async Task<IResult> GetSummaryAsync(
        IResourceMasterRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken,
        string? search = null,
        string? type = null,
        string? category = null,
        string? location = null)
    {
        var query = new ResourceMasterQuery(ClientOf(currentUser), search, type, category, null, location, null);
        return Results.Ok(await repository.GetSummaryAsync(query, cancellationToken));
    }

    /// <summary>Dropdown values: categories per type (for each Add dialog), departments, locations, roles.</summary>
    private static async Task<IResult> GetFilterOptionsAsync(
        IResourceMasterRepository repository,
        A360.Wip.Repository.Repositories.Operations.IWipStore<ResourceMasterEntity> people,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var options = await repository.GetFilterOptionsAsync(ClientOf(currentUser), cancellationToken);
        var persons = await people.FindAsync(people.Scope(ClientOf(currentUser)) & people.Filter.Eq(x => x.ResourceType, ResourceTypes.Person), cancellationToken: cancellationToken);

        return Results.Ok(new
        {
            ResourceTypes = ResourceTypes.All,
            options.CategoriesByType,
            DefaultCategories = ResourceTypes.All.ToDictionary(t => t, ResourceTypes.DefaultCategory),
            options.Categories,
            options.Departments,
            options.Locations,
            options.RoleSkills,
            Availabilities = ResourceAvailability.All,
            Statuses = ResourceStatuses.All,
            ReportingTo = persons.OrderBy(p => p.ResourceName).Select(p => new { p.Id, p.ResourceId, p.ResourceName, p.RoleSkill }),
            CostTypes = ResourceCertification.CostTypes,
            CertificationStatuses = new[] { "Valid", "Expiring", "Expired" },
            ScheduleStates = new[] { "Available", "Assigned", "On Leave", "In Maintenance" }
        });
    }

    private static async Task<IResult> GetNextIdAsync(
        IResourceMasterRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken) =>
        Results.Ok(new { resourceId = await repository.GetNextResourceIdAsync(ClientOf(currentUser), cancellationToken) });

    private static async Task<IResult> ExportAsync(
        IResourceMasterRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken,
        string? search = null,
        string? type = null,
        string? category = null,
        string? availability = null,
        string? location = null,
        string? status = null,
        string? sortBy = null,
        string? sortDir = null)
    {
        var query = new ResourceMasterQuery(ClientOf(currentUser), search, type, category, availability, location, status);
        var (items, _) = await repository.SearchAsync(query, sortBy, IsDescending(sortDir), 1, int.MaxValue, cancellationToken);
        var csv = JobMasterEndpoints.Csv;

        var text = new StringBuilder();
        text.AppendLine("Resource ID,Resource Name,Type,Category,Role / Skill,Department,Location / Site,Availability,Utilization (%),Hourly Rate (AED),Status");

        foreach (var r in items.Select(ResourceMasterResponse.FromEntity))
        {
            text.AppendLine(string.Join(',',
                csv(r.ResourceId),
                csv(r.ResourceName),
                csv(r.ResourceType),
                csv(r.Category),
                csv(r.RoleSkill),
                csv(r.DepartmentName),
                csv(r.LocationName),
                csv(r.Availability),
                r.UtilizationPercent.ToString("0.#", CultureInfo.InvariantCulture),
                r.HourlyRate?.ToString("0.00", CultureInfo.InvariantCulture) ?? string.Empty,
                csv(r.Status)));
        }

        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(text.ToString())).ToArray();
        return Results.File(bytes, "text/csv", $"resources-{DateTime.UtcNow:yyyyMMdd}.csv");
    }

    private static async Task<IResult> GetByAssetIdAsync(string assetId, IResourceMasterRepository repository, ICurrentUserAccessor currentUser, CancellationToken cancellationToken) =>
        Results.Ok((await repository.GetByAssetIdAsync(assetId, cancellationToken)).Where(r => Visible(r, currentUser)).Select(ResourceMasterResponse.FromEntity));

    private static async Task<IResult> GetResourceByIdAsync(
        string id,
        IResourceMasterRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var (resource, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (resource is null)
        {
            return error!;
        }

        await eventLogger.LogAsync(EntityName, resource.Id, resource.ResourceId, EventAction.Viewed, cancellationToken);

        return Results.Ok(ResourceMasterResponse.FromEntity(resource));
    }

    // ------------------------------------------------------------------ commands

    /// <summary>Add Person / Equipment / Tool / Facility.</summary>
    private static async Task<IResult> CreateResourceAsync(
        SaveResourceMasterRequest request,
        IResourceMasterRepository repository,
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

        var resourceId = string.IsNullOrWhiteSpace(request.ResourceId)
            ? await repository.GetNextResourceIdAsync(clientId, cancellationToken)
            : request.ResourceId.Trim();

        if (await repository.ResourceIdExistsAsync(clientId, resourceId, null, cancellationToken))
        {
            return IdTaken(resourceId);
        }

        if (await repository.FindLinkedAsync(clientId, request.EmployeeId, request.AssetId, null, cancellationToken) is { } linked)
        {
            return AlreadyLinked(linked);
        }

        var resource = new ResourceMasterEntity
        {
            ResourceId = resourceId,
            Status = ResourceStatuses.Normalize(request.Status) ?? ResourceStatuses.Active,
            ClientId = clientId,
            TenantId = user?.TenantId ?? request.TenantId,
            CreatedBy = user?.UserName ?? request.UserName,
            CreatedAt = DateTime.UtcNow,
            IsDeleted = false
        };

        request.ApplyTo(resource);
        resource = await repository.CreateAsync(resource, cancellationToken);

        await eventLogger.LogAsync(EntityName, resource.Id, resource.ResourceId, EventAction.Created, cancellationToken);

        return Results.Created($"/api/resource-masters/{resource.Id}", ResourceMasterResponse.FromEntity(resource));
    }

    /// <summary>Edit. A field left null keeps its value.</summary>
    private static async Task<IResult> UpdateResourceAsync(
        string id,
        SaveResourceMasterRequest request,
        IResourceMasterRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var (resource, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (resource is null)
        {
            return error!;
        }

        var errors = request.Validate(isCreate: false);

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var resourceId = string.IsNullOrWhiteSpace(request.ResourceId) ? resource.ResourceId : request.ResourceId.Trim();

        if (!string.Equals(resourceId, resource.ResourceId, StringComparison.OrdinalIgnoreCase)
            && await repository.ResourceIdExistsAsync(resource.ClientId, resourceId, resource.Id, cancellationToken))
        {
            return IdTaken(resourceId);
        }

        if (await repository.FindLinkedAsync(resource.ClientId, request.EmployeeId, request.AssetId, resource.Id, cancellationToken) is { } linked)
        {
            return AlreadyLinked(linked);
        }

        resource.ResourceId = resourceId;
        request.ApplyTo(resource);
        resource.Status = ResourceStatuses.Normalize(request.Status) ?? resource.Status;
        resource.UpdatedBy = currentUser.GetCurrentUser()?.UserName ?? request.UserName;
        resource.UpdatedAt = DateTime.UtcNow;

        if (!await repository.UpdateAsync(resource.Id, resource, cancellationToken))
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(EntityName, resource.Id, resource.ResourceId, EventAction.Updated, cancellationToken);

        return Results.Ok(ResourceMasterResponse.FromEntity(resource));
    }

    /// <summary>Activate / Deactivate.</summary>
    private static async Task<IResult> UpdateStatusAsync(
        string id,
        UpdateResourceStatusRequest request,
        IResourceMasterRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var status = ResourceStatuses.Normalize(request.Status);

        if (status is null)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["Status"] = [$"Status must be one of: {string.Join(", ", ResourceStatuses.All)}."]
            });
        }

        var (resource, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (resource is null)
        {
            return error!;
        }

        resource.Status = status;
        resource.UpdatedBy = currentUser.GetCurrentUser()?.UserName ?? request.UserName;
        resource.UpdatedAt = DateTime.UtcNow;

        if (!await repository.UpdateAsync(resource.Id, resource, cancellationToken))
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(EntityName, resource.Id, resource.ResourceId, EventAction.Updated, cancellationToken);

        return Results.Ok(ResourceMasterResponse.FromEntity(resource));
    }

    /// <summary>Availability (Available / On Job / In Use / On Leave / In Maintenance / Unavailable) and, optionally, utilization.</summary>
    private static async Task<IResult> UpdateAvailabilityAsync(
        string id,
        UpdateResourceAvailabilityRequest request,
        IResourceMasterRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var availability = ResourceAvailability.Normalize(request.Availability);

        if (availability is null || request.UtilizationPercent is < 0 or > 100)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["Availability"] = [$"Availability must be one of: {string.Join(", ", ResourceAvailability.All)}; utilization 0–100."]
            });
        }

        var (resource, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (resource is null)
        {
            return error!;
        }

        resource.AvailabilityStatus = availability;

        if (request.UtilizationPercent is { } utilization)
        {
            resource.UtilizationPercent = Math.Round(utilization, 1);
        }

        resource.UpdatedBy = currentUser.GetCurrentUser()?.UserName ?? request.UserName;
        resource.UpdatedAt = DateTime.UtcNow;

        if (!await repository.UpdateAsync(resource.Id, resource, cancellationToken))
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(EntityName, resource.Id, resource.ResourceId, EventAction.Updated, cancellationToken);

        return Results.Ok(ResourceMasterResponse.FromEntity(resource));
    }

    /// <summary>Copy: a new Active, Available resource with the next RES id and no employee / asset link.</summary>
    private static async Task<IResult> DuplicateResourceAsync(
        string id,
        IResourceMasterRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken,
        DuplicateResourceRequest? request = null)
    {
        var (source, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (source is null)
        {
            return error!;
        }

        var copy = new ResourceMasterEntity
        {
            ResourceId = await repository.GetNextResourceIdAsync(source.ClientId, cancellationToken),
            ResourceName = string.IsNullOrWhiteSpace(request?.ResourceName) ? $"{source.ResourceName} (Copy)" : request.ResourceName.Trim(),
            ResourceType = source.ResourceType,
            Category = source.Category,
            RoleSkill = source.RoleSkill,
            SkillSet = [.. source.SkillSet],
            DepartmentId = source.DepartmentId,
            DepartmentName = source.DepartmentName,
            LocationId = source.LocationId,
            LocationName = source.LocationName,
            CostPerHour = source.CostPerHour,
            AvailabilityStatus = ResourceAvailability.Available,
            UtilizationPercent = 0,
            ShiftId = source.ShiftId,
            Description = source.Description,
            Status = ResourceStatuses.Active,
            ClientId = source.ClientId,
            TenantId = source.TenantId,
            CreatedBy = currentUser.GetCurrentUser()?.UserName ?? request?.UserName,
            CreatedAt = DateTime.UtcNow,
            IsDeleted = false
        };

        copy = await repository.CreateAsync(copy, cancellationToken);

        await eventLogger.LogAsync(EntityName, copy.Id, copy.ResourceId, EventAction.Created, cancellationToken);

        return Results.Created($"/api/resource-masters/{copy.Id}", ResourceMasterResponse.FromEntity(copy));
    }

    private static async Task<IResult> DeleteResourceAsync(
        string id,
        IResourceMasterRepository repository,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var (resource, error) = await LoadAsync(id, repository, currentUser, cancellationToken);

        if (resource is null)
        {
            return error!;
        }

        if (!await repository.SoftDeleteAsync(resource.Id, currentUser.GetCurrentUser()?.UserName, cancellationToken))
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(EntityName, resource.Id, resource.ResourceId, EventAction.Deleted, cancellationToken);

        return Results.NoContent();
    }

    private static async Task<IResult> BulkDeleteAsync(
        BulkDeleteResourcesRequest request,
        IResourceMasterRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        if (request.Ids is null || request.Ids.Count == 0)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["Ids"] = ["Select at least one resource."] });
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

    private static bool Visible(ResourceMasterEntity r, ICurrentUserAccessor currentUser)
    {
        var clientId = ClientOf(currentUser);
        return !r.IsDeleted && (string.IsNullOrWhiteSpace(clientId) || r.ClientId == clientId);
    }

    private static bool IsDescending(string? sortDir) => string.Equals(sortDir, "desc", StringComparison.OrdinalIgnoreCase);

    private static async Task<(ResourceMasterEntity? Resource, IResult? Error)> LoadAsync(
        string id,
        IResourceMasterRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return (null, Results.BadRequest(new { message = "Invalid resource id." }));
        }

        var resource = await repository.GetByIdAsync(id, cancellationToken);

        if (resource is null || !Visible(resource, currentUser))
        {
            return (null, Results.NotFound());
        }

        return (resource, null);
    }

    private static IResult IdTaken(string resourceId) =>
        Results.Conflict(new { message = $"Resource ID '{resourceId}' is already in use." });

    private static IResult AlreadyLinked(ResourceMasterEntity linked) =>
        Results.Conflict(new { message = $"That employee or asset is already set up as {linked.ResourceId} – {linked.ResourceName}." });
}
