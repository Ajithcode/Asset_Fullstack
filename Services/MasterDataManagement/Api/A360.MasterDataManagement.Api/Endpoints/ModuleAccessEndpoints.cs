using ModuleAccessEntity = A360.MasterDataManagement.Domain.Entities.ModuleAccess;
using A360.MasterDataManagement.Api.Contracts;
using A360.MasterDataManagement.Domain.ValueObjects;
using A360.MasterDataManagement.Api.Validation;
using A360.MasterDataManagement.Repository.Repositories;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Repository.Repositories;
using MongoDB.Driver;

namespace A360.MasterDataManagement.Api.Endpoints;

public static class ModuleAccessEndpoints
{
    public static RouteGroupBuilder MapModuleAccessEndpoints(
        this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/master-data/modules")
            .WithTags("ModuleAccesses");

        group.MapGet("", GetModuleAccessesAsync)
            .WithName("GetModuleAccesses");

        group.MapPost("/seed-defaults", SeedDefaultModulesAsync)
            .WithName("SeedDefaultModules");

        // Registered before "/{id}" so these words are not read as record ids.
        group.MapGet("/next-code", async (string? clientId, IMongoDatabase database, CancellationToken cancellationToken) =>
                Results.Ok(new NextModuleAccessCodeResponse(ComplianceReferences.NextInSeries(
                    await InventoryReferences.CodesAsync(database, ModuleAccessRepository.CollectionName, "code", clientId, cancellationToken),
                    ModuleAccessChoices.FirstCode))))
            .WithName("GetNextModuleAccessCode");

        // Categories: the standard list plus any typed ones already in use.
        group.MapGet("/options", async (string? clientId, IMongoDatabase database, CancellationToken cancellationToken) =>
            {
                var inUse = await MaintenanceReferences.InUseValuesAsync(database, ModuleAccessRepository.CollectionName, "category", clientId, cancellationToken);
                var categories = ModuleAccessChoices.Categories
                    .Concat(inUse.Where(value => PeopleOptions.Match(ModuleAccessChoices.Categories, value) is null))
                    .ToList();

                return Results.Ok(new ModuleAccessOptionsResponse(
                    categories, ModuleActions.All, [MasterDataStatuses.Active, MasterDataStatuses.Inactive]));
            })
            .WithName("GetModuleAccessOptions");

        group.MapGet("/{id}", GetModuleAccessByIdAsync)
            .WithName("GetModuleAccessById");

        group.MapPost("", CreateModuleAccessAsync)
            .WithName("CreateModuleAccess");

        group.MapPut("/{id}", UpdateModuleAccessAsync)
            .WithName("UpdateModuleAccess");

        group.MapPatch("/{id}/status", UpdateModuleAccessStatusAsync)
            .WithName("UpdateModuleAccessStatus");

        group.MapDelete("/{id}", DeleteModuleAccessAsync)
            .WithName("DeleteModuleAccess");

        return group;
    }

    private static async Task<IResult> GetModuleAccessesAsync(
        string? search,
        string? status,
        string? category,
        string? clientId,
        IModuleAccessRepository repository,
        CancellationToken cancellationToken)
    {
        var moduleAccesses = await repository.SearchAsync(
            new ModuleAccessFilter(search, status, category, clientId),
            cancellationToken);

        return Results.Ok(
            moduleAccesses.Select(ModuleAccessResponse.FromEntity));
    }

    // The modules shown in the role permission matrix, with the actions each one supports.
    private static readonly (string Name, string Code, string Category, string Icon, string[] Actions)[] DefaultModules =
    [
        ("Dashboard", "DASHBOARD", "General", "home", [ModuleActions.View, ModuleActions.Export]),
        ("Assets", "ASSETS", "Asset Management", "database", [.. ModuleActions.All]),
        ("Tracking & IoT", "TRACKING_IOT", "Asset Management", "wifi", [.. ModuleActions.All]),
        ("Movement & Custody", "MOVEMENT_CUSTODY", "Asset Management", "arrows", [.. ModuleActions.All]),
        ("Maintenance", "MAINTENANCE", "Operations", "wrench", [.. ModuleActions.All]),
        ("Inspection", "INSPECTION", "Operations", "clipboard", [.. ModuleActions.All]),
        ("Inventory", "INVENTORY", "Operations", "box", [.. ModuleActions.All]),
        ("Compliance", "COMPLIANCE", "Governance", "shield", [.. ModuleActions.All]),
        ("Contracts & Warranty", "CONTRACTS_WARRANTY", "Governance", "file-text", [.. ModuleActions.All]),
        ("Financial", "FINANCIAL", "Finance", "dollar", [.. ModuleActions.All]),
        ("Reports & Analytics", "REPORTS_ANALYTICS", "Insights", "bar-chart",
            [ModuleActions.View, ModuleActions.Create, ModuleActions.Edit, ModuleActions.Delete, ModuleActions.Export]),
        ("Administration", "ADMINISTRATION", "Administration", "settings",
            [ModuleActions.View, ModuleActions.Create, ModuleActions.Edit, ModuleActions.Delete, ModuleActions.Export]),
    ];

    /// <summary>Creates any of the standard permission-matrix modules that do not exist yet (matched by code).</summary>
    private static async Task<IResult> SeedDefaultModulesAsync(
        SeedDefaultModulesRequest? request,
        IModuleAccessRepository repository,
        CancellationToken cancellationToken)
    {
        var created = 0;
        var skipped = 0;

        for (var i = 0; i < DefaultModules.Length; i++)
        {
            var module = DefaultModules[i];

            var existing = await repository.GetByCodeAsync(
                module.Code,
                request?.ClientId,
                cancellationToken);

            if (existing is not null)
            {
                skipped++;
                continue;
            }

            await repository.CreateAsync(
                new ModuleAccessEntity
                {
                    ModuleName = module.Name,
                    Code = module.Code,
                    Category = module.Category,
                    Icon = module.Icon,
                    AvailableActions = [.. module.Actions],
                    SortOrder = i + 1,
                    CreatedBy = request?.CreatedBy,
                    ClientId = request?.ClientId,
                    TenantId = request?.TenantId,
                    Status = MasterDataStatuses.Active,
                    CreatedAt = DateTime.UtcNow,
                    IsDeleted = false
                },
                cancellationToken);

            created++;
        }

        var modules = await repository.SearchAsync(
            new ModuleAccessFilter(null, null, null, request?.ClientId),
            cancellationToken);

        return Results.Ok(new SeedDefaultModulesResponse(
            created,
            skipped,
            modules.Select(ModuleAccessResponse.FromEntity).ToList()));
    }

    private static async Task<IResult> GetModuleAccessByIdAsync(
        string id,
        IModuleAccessRepository repository,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid module id." });
        }

        var moduleAccess = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (moduleAccess is null)
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(
            "ModuleAccess",
            moduleAccess.Id,
            moduleAccess.ModuleName,
            EventAction.Viewed,
            cancellationToken);

        return Results.Ok(ModuleAccessResponse.FromEntity(moduleAccess));
    }

    private static async Task<IResult> CreateModuleAccessAsync(
        CreateModuleAccessRequest request,
        IModuleAccessRepository repository,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var validationErrors = request.Validate();

        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var moduleAccess = request.ToEntity();

        var existing = await repository.GetByCodeAsync(
            moduleAccess.Code,
            moduleAccess.ClientId,
            cancellationToken);

        if (existing is not null)
        {
            return Results.Conflict(
                new { message = $"A module with code '{moduleAccess.Code}' already exists." });
        }

        moduleAccess = await repository.CreateAsync(
            moduleAccess,
            cancellationToken);

        await eventLogger.LogAsync(
            "ModuleAccess",
            moduleAccess.Id,
            moduleAccess.ModuleName,
            EventAction.Created,
            cancellationToken);

        return Results.Created(
            $"/api/master-data/modules/{moduleAccess.Id}",
            ModuleAccessResponse.FromEntity(moduleAccess));
    }

    private static async Task<IResult> UpdateModuleAccessAsync(
        string id,
        UpdateModuleAccessRequest request,
        IModuleAccessRepository repository,
        IPermissionRepository permissions,
        IRoleRepository roles,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid module id." });
        }

        var validationErrors = request.Validate();

        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var moduleAccess = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (moduleAccess is null)
        {
            return Results.NotFound();
        }

        var previousName = moduleAccess.ModuleName;

        request.ApplyTo(moduleAccess);

        var existing = await repository.GetByCodeAsync(
            moduleAccess.Code,
            moduleAccess.ClientId,
            cancellationToken);

        if (existing is not null && existing.Id != id)
        {
            return Results.Conflict(
                new { message = $"A module with code '{moduleAccess.Code}' already exists." });
        }

        var updated = await repository.UpdateAsync(
            id,
            moduleAccess,
            cancellationToken);

        if (!updated)
        {
            return Results.NotFound();
        }

        if (previousName != moduleAccess.ModuleName)
        {
            await permissions.UpdateModuleNameAsync(
                id,
                moduleAccess.ModuleName,
                cancellationToken);

            await roles.UpdateModuleNameAsync(
                id,
                moduleAccess.ModuleName,
                cancellationToken);
        }

        await eventLogger.LogAsync(
            "ModuleAccess",
            moduleAccess.Id,
            moduleAccess.ModuleName,
            EventAction.Updated,
            cancellationToken);

        return Results.Ok(ModuleAccessResponse.FromEntity(moduleAccess));
    }

    private static async Task<IResult> UpdateModuleAccessStatusAsync(
        string id,
        UpdateModuleAccessStatusRequest request,
        IModuleAccessRepository repository,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid module id." });
        }

        var validationErrors = request.Validate();

        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var moduleAccess = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (moduleAccess is null)
        {
            return Results.NotFound();
        }

        moduleAccess.Status = PeopleContractText.ActiveInactive(request.Status!);
        moduleAccess.UpdatedBy = request.UpdatedBy;
        moduleAccess.UpdatedAt = DateTime.UtcNow;

        var updated = await repository.UpdateAsync(
            id,
            moduleAccess,
            cancellationToken);

        if (!updated)
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(
            "ModuleAccess",
            moduleAccess.Id,
            moduleAccess.ModuleName,
            EventAction.Updated,
            cancellationToken);

        return Results.Ok(ModuleAccessResponse.FromEntity(moduleAccess));
    }

    private static async Task<IResult> DeleteModuleAccessAsync(
        string id,
        IModuleAccessRepository repository,
        IPermissionRepository permissions,
        IRoleRepository roles,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid module id." });
        }

        var moduleAccess = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (moduleAccess is null)
        {
            return Results.NotFound();
        }

        if (await permissions.AnyWithModuleAsync(id, cancellationToken))
        {
            return Results.Conflict(
                new { message = "Permissions still belong to this module. Delete or move them first." });
        }

        if (await roles.AnyWithModuleAsync(id, cancellationToken))
        {
            return Results.Conflict(
                new { message = "Roles still have access to this module. Remove it from those roles first." });
        }

        var deleted = await repository.DeleteAsync(
            id,
            cancellationToken);

        if (!deleted)
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(
            "ModuleAccess",
            moduleAccess.Id,
            moduleAccess.ModuleName,
            EventAction.Deleted,
            cancellationToken);

        return Results.NoContent();
    }
}
