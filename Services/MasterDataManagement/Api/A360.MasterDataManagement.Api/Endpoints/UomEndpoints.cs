using A360.MasterDataManagement.Api.Contracts;
using A360.MasterDataManagement.Api.Validation;
using A360.MasterDataManagement.Repository.Repositories;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Repository.Repositories;
using MongoDB.Driver;

namespace A360.MasterDataManagement.Api.Endpoints;

public static class UomEndpoints
{
    public static RouteGroupBuilder MapUomEndpoints(
        this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/master-data/uoms")
            .WithTags("Uoms");

        group.MapGet("", GetUomsAsync)
            .WithName("GetUoms");

        // Registered before "/{id}" so these words are not read as record ids.
        group.MapGet("/options", async (string? clientId, IMongoDatabase database, CancellationToken cancellationToken) =>
                Results.Ok(new UomOptionsResponse(
                    InventoryChoices.UomTypes, InventoryChoices.Rounding, [MasterDataStatuses.Active, MasterDataStatuses.Inactive],
                    await MaintenanceReferences.InUseValuesAsync(database, UomRepository.CollectionName, "type", clientId, cancellationToken))))
            .WithName("GetUomOptions");

        group.MapGet("/{id}", GetUomByIdAsync)
            .WithName("GetUomById");

        group.MapPost("", CreateUomAsync)
            .WithName("CreateUom");

        group.MapPut("/{id}", UpdateUomAsync)
            .WithName("UpdateUom");

        group.MapPatch("/{id}/status", UpdateUomStatusAsync)
            .WithName("UpdateUomStatus");

        group.MapDelete("/{id}", DeleteUomAsync)
            .WithName("DeleteUom");

        return group;
    }

    private static async Task<IResult> GetUomsAsync(
        string? search,
        string? status,
        string? type,
        string? clientId,
        IUomRepository repository,
        CancellationToken cancellationToken)
    {
        var uoms = await repository.SearchAsync(
            new UomFilter(search, status, type, clientId),
            cancellationToken);

        return Results.Ok(
            uoms.Select(UomResponse.FromEntity));
    }

    private static async Task<IResult> GetUomByIdAsync(
        string id,
        IUomRepository repository,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid unit of measure id." });
        }

        var uom = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (uom is null)
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(
            "Uom",
            uom.Id,
            uom.UomName,
            EventAction.Viewed,
            cancellationToken);

        return Results.Ok(UomResponse.FromEntity(uom));
    }

    private static async Task<IResult> CreateUomAsync(
        CreateUomRequest request,
        IUomRepository repository,
        [AsParameters] InventoryLookups lookups,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var validationErrors = request.Validate();

        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var uom = request.ToEntity();

        var existing = await repository.GetByCodeAsync(
            uom.Code,
            uom.ClientId,
            cancellationToken);

        if (existing is not null)
        {
            return Results.Conflict(
                new { message = $"A unit of measure with code '{uom.Code}' already exists." });
        }

        var inventoryError = await InventoryReferences.ResolveUomAsync(uom, lookups, cancellationToken);

        if (inventoryError is not null)
        {
            return inventoryError;
        }

        uom = await repository.CreateAsync(
            uom,
            cancellationToken);

        await eventLogger.LogAsync(
            "Uom",
            uom.Id,
            uom.UomName,
            EventAction.Created,
            cancellationToken);

        return Results.Created(
            $"/api/master-data/uoms/{uom.Id}",
            UomResponse.FromEntity(uom));
    }

    private static async Task<IResult> UpdateUomAsync(
        string id,
        UpdateUomRequest request,
        IUomRepository repository,
        [AsParameters] InventoryLookups lookups,
        IItemRepository items,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid unit of measure id." });
        }

        var validationErrors = request.Validate();

        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var uom = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (uom is null)
        {
            return Results.NotFound();
        }

        var previousName = uom.UomName;

        request.ApplyTo(uom);

        var existing = await repository.GetByCodeAsync(
            uom.Code,
            uom.ClientId,
            cancellationToken);

        if (existing is not null && existing.Id != id)
        {
            return Results.Conflict(
                new { message = $"A unit of measure with code '{uom.Code}' already exists." });
        }

        var inventoryError = await InventoryReferences.ResolveUomAsync(uom, lookups, cancellationToken);

        if (inventoryError is not null)
        {
            return inventoryError;
        }

        var updated = await repository.UpdateAsync(
            id,
            uom,
            cancellationToken);

        if (!updated)
        {
            return Results.NotFound();
        }

        if (previousName != uom.UomName)
        {
            await InventoryReferences.RenameAsync(lookups.Database, InventoryReferences.UomUses, id, uom.UomName, cancellationToken);

            await items.UpdateUomNameAsync(
                id,
                uom.UomName,
                cancellationToken);
        }

        await eventLogger.LogAsync(
            "Uom",
            uom.Id,
            uom.UomName,
            EventAction.Updated,
            cancellationToken);

        return Results.Ok(UomResponse.FromEntity(uom));
    }

    private static async Task<IResult> UpdateUomStatusAsync(
        string id,
        UpdateUomStatusRequest request,
        IUomRepository repository,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid unit of measure id." });
        }

        var validationErrors = request.Validate();

        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var uom = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (uom is null)
        {
            return Results.NotFound();
        }

        uom.Status = PeopleContractText.ActiveInactive(request.Status!);
        uom.UpdatedBy = request.UpdatedBy;
        uom.UpdatedAt = DateTime.UtcNow;

        var updated = await repository.UpdateAsync(
            id,
            uom,
            cancellationToken);

        if (!updated)
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(
            "Uom",
            uom.Id,
            uom.UomName,
            EventAction.Updated,
            cancellationToken);

        return Results.Ok(UomResponse.FromEntity(uom));
    }

    private static async Task<IResult> DeleteUomAsync(
        string id,
        IUomRepository repository,
        [AsParameters] InventoryLookups lookups,
        IItemRepository items,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid unit of measure id." });
        }

        var uom = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (uom is null)
        {
            return Results.NotFound();
        }

        if (await items.AnyWithUomAsync(id, cancellationToken))
        {
            return Results.Conflict(
                new { message = "Items still use this unit of measure. Change or delete them first." });
        }

        if (await InventoryReferences.InUseAsync(lookups.Database, InventoryReferences.UomUses, id, cancellationToken))
        {
            return Results.Conflict(
                new { message = "Other UOMs convert to this UOM, or item categories use it as their default. Change them first, or set the UOM to Inactive." });
        }

        var deleted = await repository.DeleteAsync(
            id,
            cancellationToken);

        if (!deleted)
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(
            "Uom",
            uom.Id,
            uom.UomName,
            EventAction.Deleted,
            cancellationToken);

        return Results.NoContent();
    }
}
