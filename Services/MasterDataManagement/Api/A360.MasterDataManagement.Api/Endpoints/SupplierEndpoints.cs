using A360.MasterDataManagement.Api.Contracts;
using A360.MasterDataManagement.Api.Validation;
using A360.MasterDataManagement.Repository.Repositories;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Repository.Repositories;
using SupplierEntity = A360.MasterDataManagement.Domain.Entities.Supplier;

namespace A360.MasterDataManagement.Api.Endpoints;

public static class SupplierEndpoints
{
    public static RouteGroupBuilder MapSupplierEndpoints(
        this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/master-data/suppliers")
            .WithTags("Suppliers");

        group.MapGet("", GetSuppliersAsync)
            .WithName("GetSuppliers");

        // Registered before "/{id}" so these words are not read as record ids.
        group.MapGet("/next-code", GetNextSupplierCodeAsync)
            .WithName("GetNextSupplierCode");

        group.MapGet("/options", GetSupplierOptionsAsync)
            .WithName("GetSupplierOptions");

        group.MapGet("/{id}", GetSupplierByIdAsync)
            .WithName("GetSupplierById");

        group.MapPost("", CreateSupplierAsync)
            .WithName("CreateSupplier");

        group.MapPut("/{id}", UpdateSupplierAsync)
            .WithName("UpdateSupplier");

        group.MapPatch("/{id}/status", UpdateSupplierStatusAsync)
            .WithName("UpdateSupplierStatus");

        group.MapDelete("/{id}", DeleteSupplierAsync)
            .WithName("DeleteSupplier");

        return group;
    }

    private static async Task<IResult> GetSuppliersAsync(
        string? search,
        string? status,
        string? country,
        string? category,
        string? clientId,
        ISupplierRepository repository,
        CancellationToken cancellationToken)
    {
        var suppliers = await repository.SearchAsync(
            new SupplierFilter(search, status, country, category, clientId),
            cancellationToken);

        return Results.Ok(
            suppliers.Select(SupplierResponse.FromEntity));
    }

    // The code to pre-fill on a new supplier, e.g. SUP-012 -> SUP-013.
    private static async Task<IResult> GetNextSupplierCodeAsync(
        string? clientId,
        ISupplierRepository repository,
        CancellationToken cancellationToken)
    {
        var codes = await repository.GetCodesAsync(clientId, cancellationToken);

        return Results.Ok(new NextSupplierCodeResponse(PeopleReferences.NextNumber(codes, "SUP-001")));
    }

    // Choices for the supplier form, and the countries / categories in use for the list filters.
    private static async Task<IResult> GetSupplierOptionsAsync(
        string? clientId,
        ISupplierRepository repository,
        CancellationToken cancellationToken)
    {
        return Results.Ok(new SupplierOptionsResponse(
            SupplierOptions.Categories,
            VendorOptions.PaymentTerms,
            VendorOptions.DocumentTypes,
            VendorOptions.ApprovalStatuses,
            VendorOptions.BadgeColors,
            [MasterDataStatuses.Active, MasterDataStatuses.Inactive],
            await repository.GetCountriesInUseAsync(clientId, cancellationToken),
            await repository.GetCategoriesInUseAsync(clientId, cancellationToken)));
    }

    private static async Task<IResult> GetSupplierByIdAsync(
        string id,
        ISupplierRepository repository,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid supplier id." });
        }

        var supplier = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (supplier is null)
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(
            "Supplier",
            supplier.Id,
            supplier.SupplierName,
            EventAction.Viewed,
            cancellationToken);

        return Results.Ok(SupplierResponse.FromEntity(supplier));
    }

    private static async Task<IResult> CreateSupplierAsync(
        CreateSupplierRequest request,
        ISupplierRepository repository,
        IItemCategoryRepository itemCategories,
        IItemRepository items,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var validationErrors = request.Validate();

        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var supplier = request.ToEntity();

        var existing = await repository.GetByCodeAsync(
            supplier.Code,
            supplier.ClientId,
            cancellationToken);

        if (existing is not null)
        {
            return Results.Conflict(
                new { message = $"A supplier with code '{supplier.Code}' already exists." });
        }

        var referenceError = await ResolveReferencesAsync(supplier, itemCategories, items, cancellationToken);

        if (referenceError is not null)
        {
            return referenceError;
        }

        supplier = await repository.CreateAsync(
            supplier,
            cancellationToken);

        await eventLogger.LogAsync(
            "Supplier",
            supplier.Id,
            supplier.SupplierName,
            EventAction.Created,
            cancellationToken);

        return Results.Created(
            $"/api/master-data/suppliers/{supplier.Id}",
            SupplierResponse.FromEntity(supplier));
    }

    private static async Task<IResult> UpdateSupplierAsync(
        string id,
        UpdateSupplierRequest request,
        ISupplierRepository repository,
        [AsParameters] InventoryLookups lookups,
        IItemCategoryRepository itemCategories,
        IItemRepository items,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid supplier id." });
        }

        var validationErrors = request.Validate();

        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var supplier = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (supplier is null)
        {
            return Results.NotFound();
        }

        var previousName = supplier.SupplierName;

        request.ApplyTo(supplier);

        var existing = await repository.GetByCodeAsync(
            supplier.Code,
            supplier.ClientId,
            cancellationToken);

        if (existing is not null && existing.Id != id)
        {
            return Results.Conflict(
                new { message = $"A supplier with code '{supplier.Code}' already exists." });
        }

        var referenceError = await ResolveReferencesAsync(supplier, itemCategories, items, cancellationToken);

        if (referenceError is not null)
        {
            return referenceError;
        }

        var updated = await repository.UpdateAsync(
            id,
            supplier,
            cancellationToken);

        if (!updated)
        {
            return Results.NotFound();
        }

        if (previousName != supplier.SupplierName)
        {
            await InventoryReferences.RenameAsync(lookups.Database, InventoryReferences.SupplierUses, id, supplier.SupplierName, cancellationToken);
        }

        await eventLogger.LogAsync(
            "Supplier",
            supplier.Id,
            supplier.SupplierName,
            EventAction.Updated,
            cancellationToken);

        return Results.Ok(SupplierResponse.FromEntity(supplier));
    }

    private static async Task<IResult> UpdateSupplierStatusAsync(
        string id,
        UpdateSupplierStatusRequest request,
        ISupplierRepository repository,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid supplier id." });
        }

        var validationErrors = request.Validate();

        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var supplier = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (supplier is null)
        {
            return Results.NotFound();
        }

        supplier.Status = PeopleContractText.ActiveInactive(request.Status!);
        supplier.UpdatedBy = request.UpdatedBy;
        supplier.UpdatedAt = DateTime.UtcNow;

        var updated = await repository.UpdateAsync(
            id,
            supplier,
            cancellationToken);

        if (!updated)
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(
            "Supplier",
            supplier.Id,
            supplier.SupplierName,
            EventAction.Updated,
            cancellationToken);

        return Results.Ok(SupplierResponse.FromEntity(supplier));
    }

    private static async Task<IResult> DeleteSupplierAsync(
        string id,
        ISupplierRepository repository,
        [AsParameters] InventoryLookups lookups,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid supplier id." });
        }

        var supplier = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (supplier is null)
        {
            return Results.NotFound();
        }

        if (await InventoryReferences.InUseAsync(lookups.Database, InventoryReferences.SupplierUses, id, cancellationToken))
        {
            return Results.Conflict(
                new { message = "Items still name this supplier as their preferred supplier. Change them first, or set the supplier to Inactive." });
        }

        var deleted = await repository.DeleteAsync(
            id,
            cancellationToken);

        if (!deleted)
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(
            "Supplier",
            supplier.Id,
            supplier.SupplierName,
            EventAction.Deleted,
            cancellationToken);

        return Results.NoContent();
    }

    /// <summary>
    /// Item categories and items picked from their lists must exist; their names are copied on. A product
    /// picked from the item list without a typed name takes the item's name.
    /// </summary>
    private static async Task<IResult?> ResolveReferencesAsync(
        SupplierEntity supplier,
        IItemCategoryRepository itemCategories,
        IItemRepository items,
        CancellationToken cancellationToken)
    {
        var error = await PeopleReferences.ResolveAllAsync(
            supplier.ItemCategories, "Item category", itemCategories.GetByIdAsync, category => category.CategoryName, cancellationToken);

        if (error is not null)
        {
            return error;
        }

        foreach (var product in supplier.Products)
        {
            error = await PeopleReferences.ResolveAsync(product.Item, "Item", items.GetByIdAsync, item => item.ItemName, cancellationToken);

            if (error is not null)
            {
                return error;
            }

            if (string.IsNullOrWhiteSpace(product.ProductName))
            {
                product.ProductName = product.Item?.Name ?? string.Empty;
            }
        }

        return null;
    }
}
