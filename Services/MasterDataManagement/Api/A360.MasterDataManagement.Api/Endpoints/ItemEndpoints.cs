using ItemEntity = A360.MasterDataManagement.Domain.Entities.Item;
using A360.MasterDataManagement.Api.Contracts;
using A360.MasterDataManagement.Api.Validation;
using A360.MasterDataManagement.Repository.Repositories;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Repository.Repositories;
using MongoDB.Driver;

namespace A360.MasterDataManagement.Api.Endpoints;

public static class ItemEndpoints
{
    public static RouteGroupBuilder MapItemEndpoints(
        this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/master-data/items")
            .WithTags("Items");

        group.MapGet("", GetItemsAsync)
            .WithName("GetItems");

        // Registered before "/{id}" so these words are not read as record ids.
        group.MapGet("/next-code", async (string? clientId, IMongoDatabase database, CancellationToken cancellationToken) =>
                Results.Ok(new NextItemCodeResponse(PeopleReferences.NextNumber(
                    await InventoryReferences.CodesAsync(database, ItemRepository.CollectionName, "item_code", clientId, cancellationToken), "ITM-0001"))))
            .WithName("GetNextItemCode");

        group.MapGet("/options", () => Results.Ok(new ItemOptionsResponse(
                InventoryChoices.Tracking, InventoryChoices.ValuationMethods, InventoryChoices.StockStates, [MasterDataStatuses.Active, MasterDataStatuses.Inactive])))
            .WithName("GetItemOptions");

        group.MapGet("/{id}", GetItemByIdAsync)
            .WithName("GetItemById");

        group.MapPost("", CreateItemAsync)
            .WithName("CreateItem");

        group.MapPut("/{id}", UpdateItemAsync)
            .WithName("UpdateItem");

        group.MapPatch("/{id}/status", UpdateItemStatusAsync)
            .WithName("UpdateItemStatus");

        group.MapDelete("/{id}", DeleteItemAsync)
            .WithName("DeleteItem");

        return group;
    }

    private static async Task<IResult> GetItemsAsync(
        string? search,
        string? status,
        string? categoryId,
        string? uomId,
        string? stockState,
        string? clientId,
        IItemRepository repository,
        CancellationToken cancellationToken)
    {
        var items = await repository.SearchAsync(
            new ItemFilter(search, status, categoryId, uomId, clientId),
            cancellationToken);

        // Stock state is worked out from the numbers, so it is filtered here: In Stock, Low Stock, Reorder, Out of Stock.
        var responses = items.Select(ItemResponse.FromEntity);
        var wantedState = PeopleOptions.Match(InventoryChoices.StockStates, stockState);

        return Results.Ok(wantedState is null
            ? responses
            : responses.Where(item => item.StockState == wantedState));
    }

    private static async Task<IResult> GetItemByIdAsync(
        string id,
        IItemRepository repository,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid item id." });
        }

        var item = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (item is null)
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(
            "Item",
            item.Id,
            item.ItemName,
            EventAction.Viewed,
            cancellationToken);

        return Results.Ok(ItemResponse.FromEntity(item));
    }

    private static async Task<IResult> CreateItemAsync(
        CreateItemRequest request,
        IItemRepository repository,
        [AsParameters] InventoryLookups lookups,
        IItemCategoryRepository itemCategories,
        IUomRepository uoms,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var validationErrors = request.Validate();

        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var item = request.ToEntity();

        var existing = await repository.GetByItemCodeAsync(
            item.ItemCode,
            item.ClientId,
            cancellationToken);

        if (existing is not null)
        {
            return Results.Conflict(
                new { message = $"An item with code '{item.ItemCode}' already exists." });
        }

        var referenceError = await ResolveReferencesAsync(
            item,
            itemCategories,
            uoms,
            cancellationToken);

        if (referenceError is not null)
        {
            return referenceError;
        }

        var inventoryError = await InventoryReferences.ResolveItemAsync(item, lookups, cancellationToken);

        if (inventoryError is not null)
        {
            return inventoryError;
        }

        item = await repository.CreateAsync(
            item,
            cancellationToken);

        await eventLogger.LogAsync(
            "Item",
            item.Id,
            item.ItemName,
            EventAction.Created,
            cancellationToken);

        return Results.Created(
            $"/api/master-data/items/{item.Id}",
            ItemResponse.FromEntity(item));
    }

    private static async Task<IResult> UpdateItemAsync(
        string id,
        UpdateItemRequest request,
        IItemRepository repository,
        [AsParameters] InventoryLookups lookups,
        IItemCategoryRepository itemCategories,
        IUomRepository uoms,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid item id." });
        }

        var validationErrors = request.Validate();

        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var item = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (item is null)
        {
            return Results.NotFound();
        }

        var previousName = item.ItemName;

        request.ApplyTo(item);

        var existing = await repository.GetByItemCodeAsync(
            item.ItemCode,
            item.ClientId,
            cancellationToken);

        if (existing is not null && existing.Id != id)
        {
            return Results.Conflict(
                new { message = $"An item with code '{item.ItemCode}' already exists." });
        }

        var referenceError = await ResolveReferencesAsync(
            item,
            itemCategories,
            uoms,
            cancellationToken);

        if (referenceError is not null)
        {
            return referenceError;
        }

        var inventoryError = await InventoryReferences.ResolveItemAsync(item, lookups, cancellationToken);

        if (inventoryError is not null)
        {
            return inventoryError;
        }

        var updated = await repository.UpdateAsync(
            id,
            item,
            cancellationToken);

        if (!updated)
        {
            return Results.NotFound();
        }

        if (previousName != item.ItemName)
        {
            await InventoryReferences.RenameAsync(lookups.Database, [InventoryReferences.AlternateItemUse, InventoryReferences.SupplierProductUse], id, item.ItemName, cancellationToken);
        }

        await eventLogger.LogAsync(
            "Item",
            item.Id,
            item.ItemName,
            EventAction.Updated,
            cancellationToken);

        return Results.Ok(ItemResponse.FromEntity(item));
    }

    private static async Task<IResult> UpdateItemStatusAsync(
        string id,
        UpdateItemStatusRequest request,
        IItemRepository repository,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid item id." });
        }

        var validationErrors = request.Validate();

        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var item = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (item is null)
        {
            return Results.NotFound();
        }

        item.Status = PeopleContractText.ActiveInactive(request.Status!);
        item.UpdatedBy = request.UpdatedBy;
        item.UpdatedAt = DateTime.UtcNow;

        var updated = await repository.UpdateAsync(
            id,
            item,
            cancellationToken);

        if (!updated)
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(
            "Item",
            item.Id,
            item.ItemName,
            EventAction.Updated,
            cancellationToken);

        return Results.Ok(ItemResponse.FromEntity(item));
    }

    private static async Task<IResult> DeleteItemAsync(
        string id,
        IItemRepository repository,
        [AsParameters] InventoryLookups lookups,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid item id." });
        }

        var item = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (item is null)
        {
            return Results.NotFound();
        }

        if (await InventoryReferences.InUseAsync(lookups.Database, [InventoryReferences.SupplierProductUse], id, cancellationToken))
        {
            return Results.Conflict(
                new { message = "Suppliers still list this item among their products. Remove it there first, or set the item to Inactive." });
        }

        // Other items only list it as an alternate, so it is taken off them.
        await InventoryReferences.RemoveFromListAsync(lookups.Database, InventoryReferences.AlternateItemUse, id, cancellationToken);

        var deleted = await repository.DeleteAsync(
            id,
            cancellationToken);

        if (!deleted)
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(
            "Item",
            item.Id,
            item.ItemName,
            EventAction.Deleted,
            cancellationToken);

        return Results.NoContent();
    }

    /// <summary>
    /// Checks every linked record exists and copies its current name across. Returns an error result, or null when valid.
    /// </summary>
    private static async Task<IResult?> ResolveReferencesAsync(
        ItemEntity item,
        IItemCategoryRepository itemCategories,
        IUomRepository uoms,
        CancellationToken cancellationToken)
    {
        var categoryError = await MasterDataReferenceResolver.ResolveItemCategoryAsync(
            item.Category,
            itemCategories,
            cancellationToken);

        if (categoryError is not null)
        {
            return categoryError;
        }

        var uomError = await MasterDataReferenceResolver.ResolveUomAsync(
            item.Uom,
            uoms,
            cancellationToken);

        if (uomError is not null)
        {
            return uomError;
        }

        return null;
    }
}
