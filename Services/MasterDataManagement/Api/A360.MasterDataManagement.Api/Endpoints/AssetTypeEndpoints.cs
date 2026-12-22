using A360.MasterDataManagement.Api.Contracts;
using A360.MasterDataManagement.Api.Validation;
using A360.MasterDataManagement.Repository.Repositories;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Repository.Repositories;
using AssetTypeEntity = A360.MasterDataManagement.Domain.Entities.AssetType;
using MongoDB.Driver;

namespace A360.MasterDataManagement.Api.Endpoints;

public static class AssetTypeEndpoints
{
    public static RouteGroupBuilder MapAssetTypeEndpoints(
        this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/master-data/asset-types")
            .WithTags("AssetTypes");

        group.MapGet("", GetAssetTypesAsync)
            .WithName("GetAssetTypes");

        group.MapGet("/summary", GetAssetTypeSummaryAsync)
            .WithName("GetAssetTypeSummary");

        group.MapGet("/{id}", GetAssetTypeByIdAsync)
            .WithName("GetAssetTypeById");

        group.MapPost("", CreateAssetTypeAsync)
            .WithName("CreateAssetType");

        group.MapPut("/{id}", UpdateAssetTypeAsync)
            .WithName("UpdateAssetType");

        group.MapPatch("/{id}/status", UpdateAssetTypeStatusAsync)
            .WithName("UpdateAssetTypeStatus");

        group.MapDelete("/{id}", DeleteAssetTypeAsync)
            .WithName("DeleteAssetType");

        return group;
    }

    private static async Task<IResult> GetAssetTypesAsync(
        string? search,
        string? status,
        string? categoryId,
        string? assetClass,
        string? depreciationMethod,
        string? clientId,
        IAssetTypeRepository repository,
        CancellationToken cancellationToken)
    {
        var assetTypes = await repository.SearchAsync(
            new AssetTypeFilter(search, status, categoryId, assetClass, depreciationMethod, clientId),
            cancellationToken);

        return Results.Ok(
            assetTypes.Select(AssetTypeResponse.FromEntity));
    }

    // The cards above the list: Total Asset Types, Active, Inactive and Asset Classes.
    private static async Task<IResult> GetAssetTypeSummaryAsync(
        string? clientId,
        IAssetTypeRepository repository,
        CancellationToken cancellationToken)
    {
        var summary = await repository.GetSummaryAsync(clientId, cancellationToken);

        return Results.Ok(new AssetTypeSummaryResponse(
            summary.Total,
            summary.Active,
            summary.Inactive,
            summary.AssetClasses));
    }

    private static async Task<IResult> GetAssetTypeByIdAsync(
        string id,
        IAssetTypeRepository repository,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid asset type id." });
        }

        var assetType = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (assetType is null)
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(
            "AssetType",
            assetType.Id,
            assetType.AssetTypeName,
            EventAction.Viewed,
            cancellationToken);

        return Results.Ok(AssetTypeResponse.FromEntity(assetType));
    }

    private static async Task<IResult> CreateAssetTypeAsync(
        CreateAssetTypeRequest request,
        IAssetTypeRepository repository,
        IAssetCategoryRepository categories,
        IAssetSubCategoryRepository subCategories,
        IMongoDatabase database,
        IMaintenanceTypeRepository maintenanceTypes,
        IManufacturerRepository manufacturers,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var validationErrors = request.Validate();

        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var assetType = request.ToEntity();

        var existing = await repository.GetByCodeAsync(
            assetType.Code,
            assetType.ClientId,
            cancellationToken);

        if (existing is not null)
        {
            return Results.Conflict(
                new { message = $"An asset type with code '{assetType.Code}' already exists." });
        }

        var referenceError = await ResolveReferencesAsync(
            assetType,
            database,
            categories,
            subCategories,
            maintenanceTypes,
            manufacturers,
            cancellationToken);

        if (referenceError is not null)
        {
            return referenceError;
        }

        assetType = await repository.CreateAsync(
            assetType,
            cancellationToken);

        await eventLogger.LogAsync(
            "AssetType",
            assetType.Id,
            assetType.AssetTypeName,
            EventAction.Created,
            cancellationToken);

        return Results.Created(
            $"/api/master-data/asset-types/{assetType.Id}",
            AssetTypeResponse.FromEntity(assetType));
    }

    private static async Task<IResult> UpdateAssetTypeAsync(
        string id,
        UpdateAssetTypeRequest request,
        IAssetTypeRepository repository,
        IAssetCategoryRepository categories,
        IAssetSubCategoryRepository subCategories,
        IMongoDatabase database,
        IMaintenanceTypeRepository maintenanceTypes,
        IManufacturerRepository manufacturers,
        IAssetModelRepository assetModels,
        IAmcVendorRepository amcVendors,
        IAssetSubTypeRepository subTypes,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid asset type id." });
        }

        var validationErrors = request.Validate();

        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var assetType = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (assetType is null)
        {
            return Results.NotFound();
        }

        var previousName = assetType.AssetTypeName;
        var previousCategoryId = assetType.Category?.Id;
        var previousCategoryName = assetType.Category?.Name;

        request.ApplyTo(assetType);

        var existing = await repository.GetByCodeAsync(
            assetType.Code,
            assetType.ClientId,
            cancellationToken);

        if (existing is not null && existing.Id != id)
        {
            return Results.Conflict(
                new { message = $"An asset type with code '{assetType.Code}' already exists." });
        }

        var referenceError = await ResolveReferencesAsync(
            assetType,
            database,
            categories,
            subCategories,
            maintenanceTypes,
            manufacturers,
            cancellationToken);

        if (referenceError is not null)
        {
            return referenceError;
        }

        var updated = await repository.UpdateAsync(
            id,
            assetType,
            cancellationToken);

        if (!updated)
        {
            return Results.NotFound();
        }

        if (previousName != assetType.AssetTypeName)
        {
            await assetModels.UpdateAssetTypeNameAsync(
                id,
                assetType.AssetTypeName,
                cancellationToken);

            await amcVendors.UpdateAssetTypeNameAsync(
                id,
                assetType.AssetTypeName,
                cancellationToken);

            await PeopleReferenceUsage.RenameInListAsync(database, ServiceProviderRepository.CollectionName,
                "capabilities.asset_types", null, id, assetType.AssetTypeName, cancellationToken);

            await PeopleReferenceUsage.RenameInListAsync(database, FailureCodeRepository.CollectionName,
                "classification.asset_types", null, id, assetType.AssetTypeName, cancellationToken);

            await InventoryReferences.RenameAsync(database, [InventoryReferences.CompatibleAssetTypeUse, .. ComplianceReferences.AssetTypeUses], id, assetType.AssetTypeName, cancellationToken);
        }

        // Sub types copy the asset type's name and follow its category.
        if (previousName != assetType.AssetTypeName
            || previousCategoryId != assetType.Category?.Id
            || previousCategoryName != assetType.Category?.Name)
        {
            await subTypes.UpdateAssetTypeAsync(
                id,
                assetType.AssetTypeName,
                assetType.Category,
                cancellationToken);
        }

        await eventLogger.LogAsync(
            "AssetType",
            assetType.Id,
            assetType.AssetTypeName,
            EventAction.Updated,
            cancellationToken);

        return Results.Ok(AssetTypeResponse.FromEntity(assetType));
    }

    private static async Task<IResult> UpdateAssetTypeStatusAsync(
        string id,
        UpdateAssetTypeStatusRequest request,
        IAssetTypeRepository repository,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid asset type id." });
        }

        var validationErrors = request.Validate();

        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var assetType = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (assetType is null)
        {
            return Results.NotFound();
        }

        assetType.Status = AssetMasterSectionValidation.NormalizeStatus(request.Status!);
        assetType.UpdatedBy = request.UpdatedBy;
        assetType.UpdatedAt = DateTime.UtcNow;

        var updated = await repository.UpdateAsync(
            id,
            assetType,
            cancellationToken);

        if (!updated)
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(
            "AssetType",
            assetType.Id,
            assetType.AssetTypeName,
            EventAction.Updated,
            cancellationToken);

        return Results.Ok(AssetTypeResponse.FromEntity(assetType));
    }

    private static async Task<IResult> DeleteAssetTypeAsync(
        string id,
        IAssetTypeRepository repository,
        IAssetModelRepository assetModels,
        IAmcVendorRepository amcVendors,
        IAssetSubTypeRepository subTypes,
        IMongoDatabase database,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid asset type id." });
        }

        var assetType = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (assetType is null)
        {
            return Results.NotFound();
        }

        if (await subTypes.AnyWithAssetTypeAsync(id, cancellationToken))
        {
            return Results.Conflict(
                new { message = "Asset sub types still use this asset type. Delete or move them first." });
        }

        if (await assetModels.AnyWithAssetTypeAsync(id, cancellationToken))
        {
            return Results.Conflict(
                new { message = "Asset models still use this asset type. Delete or move them first." });
        }

        if (await subTypes.AnyWithAssetTypeAsync(id, cancellationToken))
        {
            return Results.Conflict(
                new { message = "Asset sub types still belong to this asset type. Delete or move them first." });
        }

        if (await amcVendors.AnyWithAssetTypeAsync(id, cancellationToken))
        {
            return Results.Conflict(
                new { message = "AMC vendors still cover this asset type. Change or delete them first." });
        }

        // Service providers only list it as something they can service, so it is taken off them.
        await PeopleReferenceUsage.RemoveFromListAsync(database, ServiceProviderRepository.CollectionName,
            "capabilities.asset_types", null, id, cancellationToken);

        // Failure codes then apply to the remaining asset types (or all, when none is left).
        await PeopleReferenceUsage.RemoveFromListAsync(database, FailureCodeRepository.CollectionName,
            "classification.asset_types", null, id, cancellationToken);

        await InventoryReferences.RemoveFromListAsync(database, InventoryReferences.CompatibleAssetTypeUse, id, cancellationToken);

        await ComplianceReferences.RemoveAsync(database, ComplianceReferences.AssetTypeUses, id, cancellationToken);

        var deleted = await repository.DeleteAsync(
            id,
            cancellationToken);

        if (!deleted)
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(
            "AssetType",
            assetType.Id,
            assetType.AssetTypeName,
            EventAction.Deleted,
            cancellationToken);

        return Results.NoContent();
    }

    /// <summary>
    /// The category (from the Asset service's categories, like Asset Model), its sub-category, and the maintenance type
    /// and manufacturer picked on the tabs. Returns an error result, or null when valid.
    /// </summary>
    private static async Task<IResult?> ResolveReferencesAsync(
        AssetTypeEntity assetType,
        IMongoDatabase database,
        IAssetCategoryRepository categories,
        IAssetSubCategoryRepository subCategories,
        IMaintenanceTypeRepository maintenanceTypes,
        IManufacturerRepository manufacturers,
        CancellationToken cancellationToken)
    {
        return await AssetMasterReferences.ResolveCategoryAsync(assetType.Category, database, categories, cancellationToken)
            ?? await AssetMasterReferences.ResolveSubCategoryAsync(assetType.Classification?.SubCategory, assetType.Category, database, subCategories, cancellationToken)
            ?? await AssetMasterReferences.ResolveSectionsAsync(assetType.Lifecycle, assetType.Defaults, maintenanceTypes, manufacturers, cancellationToken);
    }
}
