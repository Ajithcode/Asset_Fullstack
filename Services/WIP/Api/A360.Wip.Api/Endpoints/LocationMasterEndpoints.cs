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
using LocationMasterEntity = A360.Wip.Domain.Entities.LocationMaster;

namespace A360.Wip.Api.Endpoints;

public sealed record LocationPageResponse(IReadOnlyList<LocationResponse> Items, long Total, int Page, int PageSize);

public sealed record LocationTreeNode(LocationResponse Location, IReadOnlyList<LocationTreeNode> Children);

/// <summary>
/// Location Management API of the WIP / Operations module: the Site → Building → Floor → Zone hierarchy.
/// Locations are scoped to the signed-in user's client. Total Assets and Jobs (Open) include every location below.
/// </summary>
public static class LocationMasterEndpoints
{
    private const string EntityName = "LocationMaster";
    private const int DefaultPageSize = 10;
    private const int MaxPageSize = 200;

    public static RouteGroupBuilder MapLocationMasterEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/location-masters")
            .WithTags("LocationMasters");

        group.MapGet("", GetLocationsAsync).WithName("GetLocationMasters");
        group.MapGet("/summary", GetSummaryAsync).WithName("GetLocationMasterSummary");
        group.MapGet("/filter-options", GetFilterOptionsAsync).WithName("GetLocationMasterFilterOptions");
        group.MapGet("/parents", GetParentsAsync).WithName("GetLocationMasterParents");
        group.MapGet("/next-code", GetNextCodeAsync).WithName("GetNextLocationMasterCode");
        group.MapGet("/tree", GetTreeAsync).WithName("GetLocationMasterTree");
        group.MapGet("/export", ExportAsync).WithName("ExportLocationMasters");
        group.MapGet("/asset/{assetId}", GetByAssetIdAsync).WithName("GetLocationMastersByAssetId");
        group.MapGet("/{id}", GetLocationByIdAsync).WithName("GetLocationMasterById");
        group.MapGet("/{id}/children", GetChildrenAsync).WithName("GetLocationMasterChildren");

        group.MapPost("", CreateLocationAsync).WithName("CreateLocationMaster");
        group.MapPut("/{id}", UpdateLocationAsync).WithName("UpdateLocationMaster");
        group.MapPatch("/{id}/status", UpdateStatusAsync).WithName("UpdateLocationMasterStatus");
        group.MapPost("/{id}/duplicate", DuplicateLocationAsync).WithName("DuplicateLocationMaster");
        group.MapDelete("/{id}", DeleteLocationAsync).WithName("DeleteLocationMaster");
        group.MapPost("/bulk-delete", BulkDeleteAsync).WithName("BulkDeleteLocationMasters");

        return group;
    }

    // ------------------------------------------------------------------ queries

    /// <summary>
    /// The grid. level: Site / Building / Floor / Zone. site: a site's id, code or name (its whole subtree).
    /// sortBy: locationCode (default), locationName, level, parent, site, type, totalAssets, openJobs, status, createdAt.
    /// </summary>
    private static async Task<IResult> GetLocationsAsync(
        ILocationMasterRepository repository,
        IJobOrderRepository jobOrders,
        A360.Wip.Repository.Repositories.Operations.IWipStore<A360.Wip.Domain.Entities.ResourceMaster> resourceStore,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken,
        string? search = null,
        string? level = null,
        string? site = null,
        string? siteId = null,
        string? status = null,
        string? type = null,
        string? parentId = null,
        string? sortBy = null,
        string? sortDir = null,
        int page = 1,
        int pageSize = DefaultPageSize)
    {
        page = page < 1 ? 1 : page;
        pageSize = pageSize is < 1 or > MaxPageSize ? DefaultPageSize : pageSize;

        var tree = await LoadTreeAsync(repository, jobOrders, ClientOf(currentUser), cancellationToken, resourceStore);
        var rows = Sort(Filter(tree, search, level, siteId ?? site, status, type, parentId), sortBy, IsDescending(sortDir));

        return Results.Ok(new LocationPageResponse(rows.Skip((page - 1) * pageSize).Take(pageSize).ToList(), rows.Count, page, pageSize));
    }

    /// <summary>The cards: Sites, Buildings, Floors, Zones / Areas and Active. Search and site apply; level and status do not.</summary>
    private static async Task<IResult> GetSummaryAsync(
        ILocationMasterRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken,
        string? search = null,
        string? site = null,
        string? siteId = null)
    {
        var tree = await LoadTreeAsync(repository, null, ClientOf(currentUser), cancellationToken);
        var rows = Filter(tree, search, null, siteId ?? site, null, null, null);

        long Count(string level) => rows.LongCount(r => r.Level == level);

        return Results.Ok(new LocationSummaryResponse(
            rows.Count,
            Count(LocationLevels.Site),
            Count(LocationLevels.Building),
            Count(LocationLevels.Floor),
            Count(LocationLevels.Zone),
            rows.LongCount(r => r.Status == LocationStatuses.Active),
            rows.LongCount(r => r.Status == LocationStatuses.Inactive)));
    }

    /// <summary>Dropdown values: levels, sites, types per level, departments, statuses, and the parents each level may pick.</summary>
    private static async Task<IResult> GetFilterOptionsAsync(
        ILocationMasterRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var tree = await LoadTreeAsync(repository, null, ClientOf(currentUser), cancellationToken);
        var all = tree.All.Select(tree.ToResponse).ToList();

        var typesByLevel = LocationLevels.All.ToDictionary(
            level => level,
            level => Merge(LocationLevels.Types[level], all.Where(l => l.Level == level).Select(l => l.LocationType)));

        return Results.Ok(new
        {
            Levels = LocationLevels.All,
            Sites = all
                .Where(l => l.Level == LocationLevels.Site || l.ParentId is null)
                .OrderBy(l => l.LocationName, StringComparer.OrdinalIgnoreCase)
                .Select(l => new { l.Id, Code = l.LocationCode, Name = l.LocationName, l.Site, l.Status }),
            TypesByLevel = typesByLevel,
            DefaultTypes = LocationLevels.All.ToDictionary(l => l, LocationLevels.DefaultType),
            Departments = Merge(LocationDefaults.Departments, all.Select(l => l.Department)),
            DefaultDepartment = LocationDefaults.DefaultDepartment,
            LayoutTypes = Merge(SaveLocationRequest.LayoutTypes, all.Select(l => l.LayoutType)),
            Environments = Merge(SaveLocationRequest.Environments, all.Select(l => l.Environment)),
            Criticalities = SaveLocationRequest.Criticalities,
            OperationHours = Merge(SaveLocationRequest.OperationHourOptions, all.Select(l => l.OperationHours)),
            AllowedParentLevels = LocationLevels.All.ToDictionary(l => l, LocationLevels.AllowedParents),
            ParentsByLevel = LocationLevels.All
                .Where(l => l != LocationLevels.Site)
                .ToDictionary(l => l, l => ParentOptions(all, l)),
            Statuses = LocationStatuses.All
        });
    }

    /// <summary>The Parent dropdown of an Add dialog: the locations a new location of this level may sit under.</summary>
    private static async Task<IResult> GetParentsAsync(
        ILocationMasterRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken,
        string? level = null)
    {
        var normalized = LocationLevels.Normalize(level);

        if (normalized is null)
        {
            return Results.BadRequest(new { message = $"Level must be one of: {string.Join(", ", LocationLevels.All)}." });
        }

        var tree = await LoadTreeAsync(repository, null, ClientOf(currentUser), cancellationToken);
        return Results.Ok(ParentOptions(tree.All.Select(tree.ToResponse).ToList(), normalized));
    }

    /// <summary>The code a new location would get, e.g. level=Zone&amp;name=Paint Shop → Z-PS-01.</summary>
    private static async Task<IResult> GetNextCodeAsync(
        ILocationMasterRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken,
        string? level = null,
        string? name = null)
    {
        var normalized = LocationLevels.Normalize(level);

        if (normalized is null)
        {
            return Results.BadRequest(new { message = $"Level must be one of: {string.Join(", ", LocationLevels.All)}." });
        }

        var prefix = LocationDefaults.CodePrefix(normalized, name ?? string.Empty);
        return Results.Ok(new { LocationCode = await repository.GetNextCodeAsync(ClientOf(currentUser), prefix, cancellationToken) });
    }

    /// <summary>The hierarchy as nested nodes, sites first; site limits it to one site.</summary>
    private static async Task<IResult> GetTreeAsync(
        ILocationMasterRepository repository,
        IJobOrderRepository jobOrders,
        A360.Wip.Repository.Repositories.Operations.IWipStore<A360.Wip.Domain.Entities.ResourceMaster> resourceStore,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken,
        string? site = null,
        string? siteId = null,
        string? status = null)
    {
        var tree = await LoadTreeAsync(repository, jobOrders, ClientOf(currentUser), cancellationToken, resourceStore);
        var statusFilter = LocationStatuses.Normalize(status);
        var siteKey = siteId ?? site;

        LocationTreeNode Node(LocationMasterEntity l) => new(
            tree.ToResponse(l),
            OrderForDisplay(tree.ChildrenOf(l.Id).Where(c => statusFilter is null || Status(c) == statusFilter)).Select(Node).ToList());

        var roots = tree.All
            .Where(l => tree.ParentOf(l) is null)
            .Where(l => statusFilter is null || Status(l) == statusFilter)
            .Where(l => string.IsNullOrWhiteSpace(siteKey) || MatchesKey(l, siteKey));

        return Results.Ok(OrderForDisplay(roots).Select(Node).ToList());
    }

    private static async Task<IResult> ExportAsync(
        ILocationMasterRepository repository,
        IJobOrderRepository jobOrders,
        A360.Wip.Repository.Repositories.Operations.IWipStore<A360.Wip.Domain.Entities.ResourceMaster> resourceStore,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken,
        string? search = null,
        string? level = null,
        string? site = null,
        string? siteId = null,
        string? status = null,
        string? type = null,
        string? parentId = null,
        string? sortBy = null,
        string? sortDir = null)
    {
        var tree = await LoadTreeAsync(repository, jobOrders, ClientOf(currentUser), cancellationToken, resourceStore);
        var rows = Sort(Filter(tree, search, level, siteId ?? site, status, type, parentId), sortBy, IsDescending(sortDir));
        var csv = JobMasterEndpoints.Csv;

        var text = new StringBuilder();
        text.AppendLine("Location Code,Location Name,Level,Parent Location,Site,Type,Department,Area (m²),Capacity,Address,Total Assets,Jobs (Open),Status");

        foreach (var r in rows)
        {
            text.AppendLine(string.Join(',',
                csv(r.LocationCode),
                csv(r.LocationName),
                csv(r.Level),
                csv(r.ParentLocation),
                csv(r.Site),
                csv(r.LocationType),
                csv(r.Department),
                r.AreaSqm.ToString("0.##", CultureInfo.InvariantCulture),
                r.Capacity.ToString("0.##", CultureInfo.InvariantCulture),
                csv(r.Address),
                r.TotalAssets.ToString(CultureInfo.InvariantCulture),
                r.OpenJobs.ToString(CultureInfo.InvariantCulture),
                csv(r.Status)));
        }

        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(text.ToString())).ToArray();
        return Results.File(bytes, "text/csv", $"locations-{DateTime.UtcNow:yyyyMMdd}.csv");
    }

    private static async Task<IResult> GetByAssetIdAsync(
        string assetId,
        ILocationMasterRepository repository,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(assetId))
        {
            return Results.BadRequest(new { message = "Asset id is required." });
        }

        var tree = await LoadTreeAsync(repository, null, ClientOf(currentUser), cancellationToken);

        return Results.Ok(tree.All
            .Where(l => LocationTree.DirectAssetsOf(l).Contains(assetId.Trim(), StringComparer.OrdinalIgnoreCase))
            .Select(tree.ToResponse));
    }

    private static async Task<IResult> GetLocationByIdAsync(
        string id,
        ILocationMasterRepository repository,
        IJobOrderRepository jobOrders,
        A360.Wip.Repository.Repositories.Operations.IWipStore<A360.Wip.Domain.Entities.ResourceMaster> resourceStore,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var (tree, location, error) = await LoadAsync(id, repository, jobOrders, resourceStore, currentUser, cancellationToken);

        if (location is null)
        {
            return error!;
        }

        await eventLogger.LogAsync(EntityName, location.Id, location.LocationId, EventAction.Viewed, cancellationToken);

        return Results.Ok(tree!.ToResponse(location));
    }

    private static async Task<IResult> GetChildrenAsync(
        string id,
        ILocationMasterRepository repository,
        IJobOrderRepository jobOrders,
        A360.Wip.Repository.Repositories.Operations.IWipStore<A360.Wip.Domain.Entities.ResourceMaster> resourceStore,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var (tree, location, error) = await LoadAsync(id, repository, jobOrders, resourceStore, currentUser, cancellationToken);

        if (location is null)
        {
            return error!;
        }

        return Results.Ok(OrderForDisplay(tree!.ChildrenOf(location.Id)).Select(tree.ToResponse).ToList());
    }

    // ------------------------------------------------------------------ commands

    /// <summary>Add Site / Building / Floor / Zone. The code is generated when not sent (LOC-S01, B01, F01, Z-ASM-01).</summary>
    private static async Task<IResult> CreateLocationAsync(
        SaveLocationRequest request,
        ILocationMasterRepository repository,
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
        var level = LocationLevels.Normalize(request.Level)!;
        var name = request.RequestedName!;

        var tree = await LoadTreeAsync(repository, null, clientId, cancellationToken);

        LocationMasterEntity? parent = null;

        if (level != LocationLevels.Site)
        {
            (parent, var parentError) = CheckParent(tree, request.ParentId, level, null);

            if (parentError is not null)
            {
                return parentError;
            }
        }

        if (SiblingNamed(tree, parent?.Id, name, null) is { } twin)
        {
            return NameTaken(twin);
        }

        var code = SaveLocationRequest.Clean(request.LocationCode)
            ?? await repository.GetNextCodeAsync(clientId, LocationDefaults.CodePrefix(level, name), cancellationToken);

        if (await repository.CodeExistsAsync(clientId, code, null, cancellationToken))
        {
            return CodeTaken(code);
        }

        var location = new LocationMasterEntity
        {
            Id = MongoObjectId.Create(),
            LocationId = code,
            Level = level,
            ParentId = parent?.Id,
            LocationType = LocationLevels.DefaultType(level),
            Department = LocationDefaults.DefaultDepartment,
            Status = LocationStatuses.Active,
            ClientId = clientId,
            TenantId = user?.TenantId,
            CreatedBy = user?.UserName ?? request.UserName,
            CreatedAt = DateTime.UtcNow,
            IsDeleted = false
        };

        request.ApplyTo(location);

        if (level != LocationLevels.Site)
        {
            location.FacilityName = null;
        }

        if (AssetConflict(tree, location) is { } conflict)
        {
            return conflict;
        }

        var withNew = new LocationTree(tree.All.Append(location));
        withNew.RefreshPathFields(location);

        location = await repository.CreateAsync(location, cancellationToken);

        await eventLogger.LogAsync(EntityName, location.Id, location.LocationId, EventAction.Created, cancellationToken);

        return Results.Created($"/api/location-masters/{location.Id}", withNew.ToResponse(location));
    }

    /// <summary>
    /// Edit. A field left null keeps its value. A new parent or name is carried down to every location below
    /// (their site / building / floor / zone). Level and code cannot change.
    /// </summary>
    private static async Task<IResult> UpdateLocationAsync(
        string id,
        SaveLocationRequest request,
        ILocationMasterRepository repository,
        IJobOrderRepository jobOrders,
        A360.Wip.Repository.Repositories.Operations.IWipStore<A360.Wip.Domain.Entities.ResourceMaster> resourceStore,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var (tree, location, error) = await LoadAsync(id, repository, jobOrders, resourceStore, currentUser, cancellationToken);

        if (location is null)
        {
            return error!;
        }

        var errors = request.Validate(isCreate: false);

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        LocationTree.UpgradeLegacy(location);
        var level = location.Level!;

        if (LocationLevels.Normalize(request.Level) is { } requestedLevel && requestedLevel != level)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["Level"] = ["A location's level cannot be changed."] });
        }

        if (SaveLocationRequest.Clean(request.LocationCode) is { } requestedCode
            && !string.Equals(requestedCode, location.LocationId, StringComparison.OrdinalIgnoreCase))
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["LocationCode"] = ["A location's code cannot be changed."] });
        }

        var parentId = location.ParentId;

        if (request.ParentId is not null)
        {
            if (level == LocationLevels.Site)
            {
                if (!string.IsNullOrWhiteSpace(request.ParentId))
                {
                    return Results.ValidationProblem(new Dictionary<string, string[]> { ["ParentId"] = ["A site has no parent."] });
                }
            }
            else
            {
                var (parent, parentError) = CheckParent(tree!, request.ParentId, level, location);

                if (parentError is not null)
                {
                    return parentError;
                }

                parentId = parent!.Id;
            }
        }

        var name = request.RequestedName ?? location.LocationName!;

        if (SiblingNamed(tree!, parentId, name, location.Id) is { } twin)
        {
            return NameTaken(twin);
        }

        location.ParentId = parentId;
        request.ApplyTo(location);

        if (level != LocationLevels.Site)
        {
            location.FacilityName = null;
        }

        if (AssetConflict(tree!, location) is { } conflict)
        {
            return conflict;
        }

        var userName = currentUser.GetCurrentUser()?.UserName ?? request.UserName;
        location.UpdatedBy = userName;
        location.UpdatedAt = DateTime.UtcNow;

        // The tree holds this same entity, so it already sees the new parent and name.
        var refreshed = new LocationTree(tree!.All);
        refreshed.RefreshPathFields(location);

        if (!await repository.UpdateAsync(location.Id, location, cancellationToken))
        {
            return Results.NotFound();
        }

        foreach (var below in refreshed.DescendantsOf(location))
        {
            if (refreshed.RefreshPathFields(below))
            {
                below.UpdatedAt = DateTime.UtcNow;
                below.UpdatedBy = userName;
                await repository.UpdateAsync(below.Id, below, cancellationToken);
            }
        }

        await eventLogger.LogAsync(EntityName, location.Id, location.LocationId, EventAction.Updated, cancellationToken);

        return Results.Ok(refreshed.ToResponse(location));
    }

    /// <summary>Activate / Deactivate. Locations below keep their own status.</summary>
    private static async Task<IResult> UpdateStatusAsync(
        string id,
        UpdateLocationStatusRequest request,
        ILocationMasterRepository repository,
        IJobOrderRepository jobOrders,
        A360.Wip.Repository.Repositories.Operations.IWipStore<A360.Wip.Domain.Entities.ResourceMaster> resourceStore,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var status = LocationStatuses.Normalize(request.Status);

        if (status is null)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["Status"] = ["Status must be Active or Inactive."] });
        }

        var (tree, location, error) = await LoadAsync(id, repository, jobOrders, resourceStore, currentUser, cancellationToken);

        if (location is null)
        {
            return error!;
        }

        location.Status = status;
        location.UpdatedBy = currentUser.GetCurrentUser()?.UserName ?? request.UserName;
        location.UpdatedAt = DateTime.UtcNow;

        if (!await repository.UpdateAsync(location.Id, location, cancellationToken))
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(EntityName, location.Id, location.LocationId, EventAction.Updated, cancellationToken);

        return Results.Ok(tree!.ToResponse(location));
    }

    /// <summary>Copy: a new Active location under the same parent with the same type, department, area and capacity; no assets, no sub-locations.</summary>
    private static async Task<IResult> DuplicateLocationAsync(
        string id,
        ILocationMasterRepository repository,
        IJobOrderRepository jobOrders,
        A360.Wip.Repository.Repositories.Operations.IWipStore<A360.Wip.Domain.Entities.ResourceMaster> resourceStore,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken,
        DuplicateLocationRequest? request = null)
    {
        var (tree, source, error) = await LoadAsync(id, repository, jobOrders, resourceStore, currentUser, cancellationToken);

        if (source is null)
        {
            return error!;
        }

        LocationTree.UpgradeLegacy(source);
        var level = source.Level!;
        var parentId = tree!.ParentOf(source)?.Id;

        var name = SaveLocationRequest.Clean(request?.Name);

        if (name is not null)
        {
            if (SiblingNamed(tree, parentId, name, null) is { } twin)
            {
                return NameTaken(twin);
            }
        }
        else
        {
            name = $"{source.LocationName} (Copy)";

            for (var n = 2; SiblingNamed(tree, parentId, name, null) is not null; n++)
            {
                name = $"{source.LocationName} (Copy {n})";
            }
        }

        var copy = new LocationMasterEntity
        {
            Id = MongoObjectId.Create(),
            LocationId = await repository.GetNextCodeAsync(source.ClientId, LocationDefaults.CodePrefix(level, source.LocationName!), cancellationToken),
            LocationName = name,
            Level = level,
            ParentId = parentId,
            FacilityName = source.FacilityName,
            LocationType = source.LocationType,
            Department = source.Department,
            AreaSqm = source.AreaSqm,
            Capacity = source.Capacity,
            Address = source.Address,
            GeoCoordinates = source.GeoCoordinates,
            Description = source.Description,
            Status = LocationStatuses.Active,
            ClientId = source.ClientId,
            TenantId = source.TenantId,
            CreatedBy = currentUser.GetCurrentUser()?.UserName ?? request?.UserName,
            CreatedAt = DateTime.UtcNow,
            IsDeleted = false
        };

        var withCopy = new LocationTree(tree.All.Append(copy));
        withCopy.RefreshPathFields(copy);

        copy = await repository.CreateAsync(copy, cancellationToken);

        await eventLogger.LogAsync(EntityName, copy.Id, copy.LocationId, EventAction.Created, cancellationToken);

        return Results.Created($"/api/location-masters/{copy.Id}", withCopy.ToResponse(copy));
    }

    /// <summary>Delete. Refused (409) while the location has sub-locations or open job orders of its own.</summary>
    private static async Task<IResult> DeleteLocationAsync(
        string id,
        ILocationMasterRepository repository,
        IJobOrderRepository jobOrders,
        A360.Wip.Repository.Repositories.Operations.IWipStore<A360.Wip.Domain.Entities.ResourceMaster> resourceStore,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var (tree, location, error) = await LoadAsync(id, repository, jobOrders, resourceStore, currentUser, cancellationToken);

        if (location is null)
        {
            return error!;
        }

        if (BlockReason(tree!, location, new HashSet<string>()) is { } reason)
        {
            return Results.Conflict(new { message = reason });
        }

        if (!await repository.SoftDeleteAsync(location.Id, currentUser.GetCurrentUser()?.UserName, cancellationToken))
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(EntityName, location.Id, location.LocationId, EventAction.Deleted, cancellationToken);

        return Results.NoContent();
    }

    /// <summary>
    /// Deletes the selected locations that can go: a location is kept while it has a sub-location that is not also being
    /// deleted, or open job orders of its own. Returns the deleted count and the kept codes with their reasons.
    /// </summary>
    private static async Task<IResult> BulkDeleteAsync(
        BulkDeleteLocationsRequest request,
        ILocationMasterRepository repository,
        IJobOrderRepository jobOrders,
        A360.Wip.Repository.Repositories.Operations.IWipStore<A360.Wip.Domain.Entities.ResourceMaster> resourceStore,
        ICurrentUserAccessor currentUser,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (request.Ids is null || request.Ids.Count == 0)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["Ids"] = ["Select at least one location."] });
        }

        var clientId = ClientOf(currentUser);
        var tree = await LoadTreeAsync(repository, jobOrders, clientId, cancellationToken, resourceStore);
        var selected = request.Ids.Select(tree.Find).OfType<LocationMasterEntity>().DistinctBy(l => l.Id).ToList();
        var deletable = selected.Select(l => l.Id).ToHashSet();
        var kept = new Dictionary<string, string>();

        // Dropping one location can block its parent, so repeat until nothing changes.
        bool changed;
        do
        {
            changed = false;

            foreach (var location in selected.Where(l => deletable.Contains(l.Id)))
            {
                if (BlockReason(tree, location, deletable) is { } reason)
                {
                    deletable.Remove(location.Id);
                    kept[location.LocationId] = reason;
                    changed = true;
                }
            }
        }
        while (changed);

        var deleted = await repository.SoftDeleteManyAsync(
            deletable,
            clientId,
            currentUser.GetCurrentUser()?.UserName ?? request.UserName,
            cancellationToken);

        foreach (var location in selected.Where(l => deletable.Contains(l.Id)))
        {
            await eventLogger.LogAsync(EntityName, location.Id, location.LocationId, EventAction.Deleted, cancellationToken);
        }

        return Results.Ok(new
        {
            deleted,
            kept = kept.Select(k => new { LocationCode = k.Key, Reason = k.Value })
        });
    }

    // ------------------------------------------------------------------ helpers

    private static string? ClientOf(ICurrentUserAccessor currentUser) => currentUser.GetCurrentUser()?.ClientId;

    private static bool IsDescending(string? sortDir) => string.Equals(sortDir, "desc", StringComparison.OrdinalIgnoreCase);

    private static string Status(LocationMasterEntity l) => LocationStatuses.Normalize(l.Status) ?? LocationStatuses.Active;

    private static async Task<LocationTree> LoadTreeAsync(
        ILocationMasterRepository repository,
        IJobOrderRepository? jobOrders,
        string? clientId,
        CancellationToken cancellationToken,
        A360.Wip.Repository.Repositories.Operations.IWipStore<A360.Wip.Domain.Entities.ResourceMaster>? resourceStore = null)
    {
        var locations = await repository.GetAllForClientAsync(clientId, cancellationToken);
        var openJobs = jobOrders is null ? null : await jobOrders.CountOpenByLocationAsync(clientId, cancellationToken);
        var resources = resourceStore is null ? null
            : (await resourceStore.FindAsync(resourceStore.Scope(clientId), cancellationToken: cancellationToken))
                .Select(r => (r.Id, r.LocationId ?? r.LocationName, r.UtilizationPercent)).ToList();

        return new LocationTree(locations, openJobs, resources);
    }

    private static async Task<(LocationTree? Tree, LocationMasterEntity? Location, IResult? Error)> LoadAsync(
        string id,
        ILocationMasterRepository repository,
        IJobOrderRepository jobOrders,
        A360.Wip.Repository.Repositories.Operations.IWipStore<A360.Wip.Domain.Entities.ResourceMaster> resourceStore,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return (null, null, Results.BadRequest(new { message = "Invalid location id." }));
        }

        var tree = await LoadTreeAsync(repository, jobOrders, ClientOf(currentUser), cancellationToken, resourceStore);
        var location = tree.Find(id);

        return location is null ? (null, null, Results.NotFound()) : (tree, location, null);
    }

    private static List<LocationResponse> Filter(
        LocationTree tree,
        string? search,
        string? level,
        string? site,
        string? status,
        string? type,
        string? parentId)
    {
        var levelFilter = LocationLevels.Normalize(level);
        var statusFilter = LocationStatuses.Normalize(status);
        var text = search?.Trim();

        IEnumerable<LocationMasterEntity> rows = tree.All;

        if (!string.IsNullOrWhiteSpace(site))
        {
            rows = rows.Where(l => MatchesKey(tree.RootOf(l), site) || string.Equals(l.Site, site.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(parentId))
        {
            rows = rows.Where(l => tree.ParentOf(l)?.Id == parentId.Trim());
        }

        var responses = rows.Select(tree.ToResponse);

        if (levelFilter is not null)
        {
            responses = responses.Where(r => r.Level == levelFilter);
        }

        if (statusFilter is not null)
        {
            responses = responses.Where(r => r.Status == statusFilter);
        }

        if (!string.IsNullOrWhiteSpace(type))
        {
            responses = responses.Where(r => string.Equals(r.LocationType, type.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrEmpty(text))
        {
            bool Has(string? value) => value?.Contains(text, StringComparison.OrdinalIgnoreCase) == true;

            responses = responses.Where(r =>
                Has(r.LocationCode) || Has(r.LocationName) || Has(r.Address) || Has(r.LocationType)
                || Has(r.Department) || Has(r.ParentLocation) || Has(r.Site) || Has(r.Description));
        }

        return responses.ToList();
    }

    private static List<LocationResponse> Sort(List<LocationResponse> rows, string? sortBy, bool descending)
    {
        var text = StringComparer.OrdinalIgnoreCase;

        IOrderedEnumerable<LocationResponse> ordered = sortBy?.Trim().ToLowerInvariant() switch
        {
            "locationname" or "name" => Order(rows, r => r.LocationName, text, descending),
            "level" => Order(rows, r => LocationLevels.Rank(r.Level), Comparer<int>.Default, descending),
            "parent" or "parentlocation" => Order(rows, r => r.ParentLocation, text, descending),
            "site" => Order(rows, r => r.Site, text, descending),
            "type" or "locationtype" => Order(rows, r => r.LocationType, text, descending),
            "department" => Order(rows, r => r.Department, text, descending),
            "totalassets" or "assets" => Order(rows, r => r.TotalAssets, Comparer<int>.Default, descending),
            "openjobs" or "jobs" => Order(rows, r => r.OpenJobs, Comparer<long>.Default, descending),
            "status" => Order(rows, r => r.Status, text, descending),
            "createdat" => Order(rows, r => r.CreatedAt, Comparer<DateTime?>.Default, descending),
            _ => Order(rows, r => r.LocationCode, text, descending)
        };

        return ordered.ThenBy(r => r.LocationCode, text).ToList();
    }

    private static IOrderedEnumerable<LocationResponse> Order<TKey>(
        IEnumerable<LocationResponse> rows, Func<LocationResponse, TKey> key, IComparer<TKey> comparer, bool descending) =>
        descending ? rows.OrderByDescending(key, comparer) : rows.OrderBy(key, comparer);

    private static IEnumerable<LocationMasterEntity> OrderForDisplay(IEnumerable<LocationMasterEntity> locations) =>
        locations
            .OrderBy(l => LocationLevels.Rank(LocationLevels.Infer(l)))
            .ThenBy(l => l.LocationId, StringComparer.OrdinalIgnoreCase);

    private static bool MatchesKey(LocationMasterEntity location, string key)
    {
        var k = key.Trim();
        return location.Id == k
            || string.Equals(location.LocationId, k, StringComparison.OrdinalIgnoreCase)
            || string.Equals(location.LocationName, k, StringComparison.OrdinalIgnoreCase)
            || string.Equals(location.FacilityName, k, StringComparison.OrdinalIgnoreCase);
    }

    private static IEnumerable<object> ParentOptions(IReadOnlyList<LocationResponse> all, string level)
    {
        var allowed = LocationLevels.AllowedParents(level);

        return all
            .Where(l => allowed.Contains(l.Level))
            .OrderBy(l => Array.IndexOf(allowed, l.Level))
            .ThenBy(l => l.Path, StringComparer.OrdinalIgnoreCase)
            .Select(l => new { l.Id, Code = l.LocationCode, Name = l.LocationName, l.Level, l.Path, l.Site, l.Status });
    }

    private static List<string> Merge(IEnumerable<string> defaults, IEnumerable<string?> inUse) =>
        defaults
            .Concat(inUse.OfType<string>().Where(v => v.Trim().Length > 0).Select(v => v.Trim()))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>Finds the parent and checks it may hold a location of this level (and is not the location or below it).</summary>
    private static (LocationMasterEntity? Parent, IResult? Error) CheckParent(
        LocationTree tree, string? parentId, string level, LocationMasterEntity? self)
    {
        var parent = tree.Find(parentId?.Trim());

        if (parent is null)
        {
            return (null, Results.ValidationProblem(new Dictionary<string, string[]> { ["ParentId"] = ["Parent location not found."] }));
        }

        var allowed = LocationLevels.AllowedParents(level);

        if (!allowed.Contains(LocationLevels.Infer(parent)))
        {
            return (null, Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["ParentId"] = [$"A {level.ToLowerInvariant()} must sit under a {string.Join(" or ", allowed.Select(a => a.ToLowerInvariant()))}."]
            }));
        }

        if (self is not null && (parent.Id == self.Id || tree.DescendantsOf(self).Any(d => d.Id == parent.Id)))
        {
            return (null, Results.ValidationProblem(new Dictionary<string, string[]> { ["ParentId"] = ["A location cannot sit under itself."] }));
        }

        return (parent, null);
    }

    private static LocationMasterEntity? SiblingNamed(LocationTree tree, string? parentId, string name, string? excludeId) =>
        tree.All.FirstOrDefault(l =>
            l.Id != excludeId
            && (tree.ParentOf(l)?.Id) == parentId
            && string.Equals((l.LocationName ?? l.LocationId).Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>An asset can be placed at one location only.</summary>
    private static IResult? AssetConflict(LocationTree tree, LocationMasterEntity location)
    {
        foreach (var assetId in location.AssetIds)
        {
            var other = tree.All.FirstOrDefault(l =>
                l.Id != location.Id && LocationTree.DirectAssetsOf(l).Contains(assetId, StringComparer.OrdinalIgnoreCase));

            if (other is not null)
            {
                return Results.Conflict(new { message = $"Asset '{assetId}' is already placed at {other.LocationId} – {other.LocationName}." });
            }
        }

        return null;
    }

    /// <summary>Why the location cannot be deleted, or null. Sub-locations in <paramref name="alsoDeleting"/> do not block.</summary>
    private static string? BlockReason(LocationTree tree, LocationMasterEntity location, IReadOnlySet<string> alsoDeleting)
    {
        var children = tree.ChildrenOf(location.Id).Where(c => !alsoDeleting.Contains(c.Id)).ToList();

        if (children.Count > 0)
        {
            return $"{location.LocationId} has {children.Count} sub-location(s) ({string.Join(", ", children.Take(5).Select(c => c.LocationId))}). Delete or move them first.";
        }

        var openJobs = tree.OpenJobsOf(location);

        if (openJobs > 0)
        {
            return $"{location.LocationId} has {openJobs} open job order(s).";
        }

        return null;
    }

    private static IResult NameTaken(LocationMasterEntity twin) =>
        Results.Conflict(new { message = $"'{twin.LocationName}' already exists at this level ({twin.LocationId})." });

    private static IResult CodeTaken(string code) =>
        Results.Conflict(new { message = $"Location code '{code}' is already in use." });
}
