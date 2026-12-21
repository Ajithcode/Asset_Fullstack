using ItemCategoryEntity = A360.MasterDataManagement.Domain.Entities.ItemCategory;
using A360.MasterDataManagement.Api.Contracts;
using A360.MasterDataManagement.Api.Validation;
using A360.MasterDataManagement.Repository.Repositories;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Repository.Repositories;
using MongoDB.Driver;

namespace A360.MasterDataManagement.Api.Endpoints;

public static class ItemCategoryEndpoints
{
    // Guards the parent-chain walk against corrupt data that already contains a loop.
    private const int MaxHierarchyDepth = 100;

    public static RouteGroupBuilder MapItemCategoryEndpoints(
        this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/master-data/item-categories")
            .WithTags("ItemCategories");

        group.MapGet("", GetItemCategoriesAsync)
            .WithName("GetItemCategories");

        // Registered before "/{id}" so these words are not read as record ids.
        group.MapGet("/next-code", async (string? clientId, IMongoDatabase database, CancellationToken cancellationToken) =>
                Results.Ok(new NextItemCategoryCodeResponse(PeopleReferences.NextNumber(
                    await InventoryReferences.CodesAsync(database, ItemCategoryRepository.CollectionName, "code", clientId, cancellationToken), "CAT-001"))))
            .WithName("GetNextItemCategoryCode");

        group.MapGet("/options", () => Results.Ok(new ItemOptionsResponse(
                InventoryChoices.Tracking, InventoryChoices.ValuationMethods, InventoryChoices.StockStates, [MasterDataStatuses.Active, MasterDataStatuses.Inactive])))
            .WithName("GetItemCategoryOptions");

        group.MapGet("/{id}", GetItemCategoryByIdAsync)
            .WithName("GetItemCategoryById");

        group.MapGet("/{id}/children", GetChildItemCategoriesAsync)
            .WithName("GetChildItemCategories");

        group.MapPost("", CreateItemCategoryAsync)
            .WithName("CreateItemCategory");

        group.MapPut("/{id}", UpdateItemCategoryAsync)
            .WithName("UpdateItemCategory");

        group.MapPatch("/{id}/status", UpdateItemCategoryStatusAsync)
            .WithName("UpdateItemCategoryStatus");

        group.MapDelete("/{id}", DeleteItemCategoryAsync)
            .WithName("DeleteItemCategory");

        return group;
    }

    private static async Task<IResult> GetItemCategoriesAsync(
        string? search,
        string? status,
        string? parentCategoryId,
        string? clientId,
        IItemCategoryRepository repository,
        [AsParameters] InventoryLookups lookups,
        CancellationToken cancellationToken)
    {
        var itemCategories = await repository.SearchAsync(
            new ItemCategoryFilter(search, status, parentCategoryId, clientId),
            cancellationToken);

        return Results.Ok(
            await InventoryReferences.CategoryResponsesAsync(itemCategories, lookups, cancellationToken));
    }

    private static async Task<IResult> GetItemCategoryByIdAsync(
        string id,
        IItemCategoryRepository repository,
        [AsParameters] InventoryLookups lookups,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid item category id." });
        }

        var itemCategory = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (itemCategory is null)
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(
            "ItemCategory",
            itemCategory.Id,
            itemCategory.CategoryName,
            EventAction.Viewed,
            cancellationToken);

        return Results.Ok((await InventoryReferences.CategoryResponsesAsync([itemCategory], lookups, cancellationToken))[0]);
    }

    private static async Task<IResult> GetChildItemCategoriesAsync(
        string id,
        IItemCategoryRepository repository,
        [AsParameters] InventoryLookups lookups,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid item category id." });
        }

        var children = await repository.GetChildrenAsync(
            id,
            cancellationToken);

        return Results.Ok(
            await InventoryReferences.CategoryResponsesAsync(children, lookups, cancellationToken));
    }

    private static async Task<IResult> CreateItemCategoryAsync(
        CreateItemCategoryRequest request,
        IItemCategoryRepository repository,
        [AsParameters] InventoryLookups lookups,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var validationErrors = request.Validate();

        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var itemCategory = request.ToEntity();

        var existing = await repository.GetByCodeAsync(
            itemCategory.Code,
            itemCategory.ClientId,
            cancellationToken);

        if (existing is not null)
        {
            return Results.Conflict(
                new { message = $"An item category with code '{itemCategory.Code}' already exists." });
        }

        var referenceError = await ResolveReferencesAsync(
            itemCategory,
            repository,
            cancellationToken);

        if (referenceError is not null)
        {
            return referenceError;
        }

        var inventoryError = await InventoryReferences.ResolveCategoryAsync(itemCategory, lookups, cancellationToken);

        if (inventoryError is not null)
        {
            return inventoryError;
        }

        itemCategory = await repository.CreateAsync(
            itemCategory,
            cancellationToken);

        await eventLogger.LogAsync(
            "ItemCategory",
            itemCategory.Id,
            itemCategory.CategoryName,
            EventAction.Created,
            cancellationToken);

        return Results.Created(
            $"/api/master-data/item-categories/{itemCategory.Id}",
            (await InventoryReferences.CategoryResponsesAsync([itemCategory], lookups, cancellationToken))[0]);
    }

    private static async Task<IResult> UpdateItemCategoryAsync(
        string id,
        UpdateItemCategoryRequest request,
        IItemCategoryRepository repository,
        [AsParameters] InventoryLookups lookups,
        IItemRepository items,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid item category id." });
        }

        var validationErrors = request.Validate();

        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var itemCategory = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (itemCategory is null)
        {
            return Results.NotFound();
        }

        var previousName = itemCategory.CategoryName;

        request.ApplyTo(itemCategory);

        var existing = await repository.GetByCodeAsync(
            itemCategory.Code,
            itemCategory.ClientId,
            cancellationToken);

        if (existing is not null && existing.Id != id)
        {
            return Results.Conflict(
                new { message = $"An item category with code '{itemCategory.Code}' already exists." });
        }

        var referenceError = await ResolveReferencesAsync(
            itemCategory,
            repository,
            cancellationToken);

        if (referenceError is not null)
        {
            return referenceError;
        }

        var inventoryError = await InventoryReferences.ResolveCategoryAsync(itemCategory, lookups, cancellationToken);

        if (inventoryError is not null)
        {
            return inventoryError;
        }

        var updated = await repository.UpdateAsync(
            id,
            itemCategory,
            cancellationToken);

        if (!updated)
        {
            return Results.NotFound();
        }

        if (previousName != itemCategory.CategoryName)
        {
            await InventoryReferences.RenameAsync(lookups.Database, [InventoryReferences.SupplierCategoryUse], id, itemCategory.CategoryName, cancellationToken);

            await repository.UpdateParentCategoryNameAsync(
                id,
                itemCategory.CategoryName,
                cancellationToken);

            await items.UpdateCategoryNameAsync(
                id,
                itemCategory.CategoryName,
                cancellationToken);
        }

        await eventLogger.LogAsync(
            "ItemCategory",
            itemCategory.Id,
            itemCategory.CategoryName,
            EventAction.Updated,
            cancellationToken);

        return Results.Ok((await InventoryReferences.CategoryResponsesAsync([itemCategory], lookups, cancellationToken))[0]);
    }

    private static async Task<IResult> UpdateItemCategoryStatusAsync(
        string id,
        UpdateItemCategoryStatusRequest request,
        IItemCategoryRepository repository,
        [AsParameters] InventoryLookups lookups,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid item category id." });
        }

        var validationErrors = request.Validate();

        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var itemCategory = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (itemCategory is null)
        {
            return Results.NotFound();
        }

        itemCategory.Status = PeopleContractText.ActiveInactive(request.Status!);
        itemCategory.UpdatedBy = request.UpdatedBy;
        itemCategory.UpdatedAt = DateTime.UtcNow;

        var updated = await repository.UpdateAsync(
            id,
            itemCategory,
            cancellationToken);

        if (!updated)
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(
            "ItemCategory",
            itemCategory.Id,
            itemCategory.CategoryName,
            EventAction.Updated,
            cancellationToken);

        return Results.Ok((await InventoryReferences.CategoryResponsesAsync([itemCategory], lookups, cancellationToken))[0]);
    }

    private static async Task<IResult> DeleteItemCategoryAsync(
        string id,
        IItemCategoryRepository repository,
        [AsParameters] InventoryLookups lookups,
        IItemRepository items,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid item category id." });
        }

        var itemCategory = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (itemCategory is null)
        {
            return Results.NotFound();
        }

        if (await repository.HasChildrenAsync(id, cancellationToken))
        {
            return Results.Conflict(
                new { message = "This item category has sub-categories. Delete or move them first." });
        }

        if (await items.AnyWithCategoryAsync(id, cancellationToken))
        {
            return Results.Conflict(
                new { message = "Items still use this category. Change or delete them first." });
        }

        // Suppliers only list it as a category they supply, so it is taken off them.
        await InventoryReferences.RemoveFromListAsync(lookups.Database, InventoryReferences.SupplierCategoryUse, id, cancellationToken);

        var deleted = await repository.DeleteAsync(
            id,
            cancellationToken);

        if (!deleted)
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(
            "ItemCategory",
            itemCategory.Id,
            itemCategory.CategoryName,
            EventAction.Deleted,
            cancellationToken);

        return Results.NoContent();
    }

    /// <summary>
    /// Checks the parent category exists and is not this category or one of its sub-categories, copying the parent's current name across. Returns an error result, or null when valid.
    /// </summary>
    private static async Task<IResult?> ResolveReferencesAsync(
        ItemCategoryEntity itemCategory,
        IItemCategoryRepository repository,
        CancellationToken cancellationToken)
    {
        var parentId = itemCategory.ParentCategory?.Id;

        if (parentId is not null)
        {
            if (parentId == itemCategory.Id)
            {
                return Results.BadRequest(
                    new { message = "An item category cannot be its own parent." });
            }

            var parent = MongoObjectId.IsValid(parentId)
                ? await repository.GetByIdAsync(parentId, cancellationToken)
                : null;

            if (parent is null)
            {
                return Results.BadRequest(
                    new { message = $"Item category '{parentId}' was not found." });
            }

            itemCategory.ParentCategory!.Name = parent.CategoryName;

            // New records have no id yet, so they cannot appear in any existing chain.
            if (!string.IsNullOrEmpty(itemCategory.Id))
            {
                var ancestor = parent;

                for (var depth = 0; ancestor?.ParentCategory?.Id is not null && depth < MaxHierarchyDepth; depth++)
                {
                    if (ancestor.ParentCategory.Id == itemCategory.Id)
                    {
                        return Results.BadRequest(
                            new { message = "The parent cannot be one of this item category's own sub-categories." });
                    }

                    ancestor = await repository.GetByIdAsync(
                        ancestor.ParentCategory.Id,
                        cancellationToken);
                }
            }
        }

        return null;
    }
}
