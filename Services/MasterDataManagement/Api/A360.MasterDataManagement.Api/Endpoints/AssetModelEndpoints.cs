using AssetModelEntity = A360.MasterDataManagement.Domain.Entities.AssetModel;
using A360.MasterDataManagement.Api.Contracts;
using A360.MasterDataManagement.Api.Validation;
using A360.MasterDataManagement.Domain.ValueObjects;
using A360.MasterDataManagement.Repository.Repositories;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Repository.Repositories;
using MongoDB.Driver;

namespace A360.MasterDataManagement.Api.Endpoints;

public static class AssetModelEndpoints
{
    public static RouteGroupBuilder MapAssetModelEndpoints(
        this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/master-data/asset-models")
            .WithTags("AssetModels");

        group.MapGet("", GetAssetModelsAsync)
            .WithName("GetAssetModels");

        group.MapGet("/summary", GetAssetModelSummaryAsync)
            .WithName("GetAssetModelSummary");

        group.MapGet("/{id}", GetAssetModelByIdAsync)
            .WithName("GetAssetModelById");

        group.MapPost("", CreateAssetModelAsync)
            .WithName("CreateAssetModel");

        group.MapPut("/{id}", UpdateAssetModelAsync)
            .WithName("UpdateAssetModel");

        group.MapPatch("/{id}/status", UpdateAssetModelStatusAsync)
            .WithName("UpdateAssetModelStatus");

        group.MapPost("/{id}/duplicate", DuplicateAssetModelAsync)
            .WithName("DuplicateAssetModel");

        group.MapDelete("/{id}", DeleteAssetModelAsync)
            .WithName("DeleteAssetModel");

        return group;
    }

    private static async Task<IResult> GetAssetModelsAsync(
        string? search,
        string? status,
        string? manufacturerId,
        string? assetTypeId,
        string? categoryId,
        string? lifecycle,
        string? clientId,
        IAssetModelRepository repository,
        CancellationToken cancellationToken)
    {
        var models = await repository.SearchAsync(
            new AssetModelFilter(search, status, manufacturerId, assetTypeId, categoryId, lifecycle, clientId),
            cancellationToken);

        return Results.Ok(
            models.Select(AssetModelResponse.FromEntity));
    }

    // The cards above the list: Total Models, Active, Inactive, Manufacturers and Asset Types.
    private static async Task<IResult> GetAssetModelSummaryAsync(
        string? clientId,
        IAssetModelRepository repository,
        CancellationToken cancellationToken)
    {
        var summary = await repository.GetSummaryAsync(clientId, cancellationToken);

        return Results.Ok(new AssetModelSummaryResponse(
            summary.Total,
            summary.Active,
            summary.Inactive,
            summary.Manufacturers,
            summary.AssetTypes));
    }

    private static async Task<IResult> GetAssetModelByIdAsync(
        string id,
        IAssetModelRepository repository,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid asset model id." });
        }

        var model = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (model is null)
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(
            "AssetModel",
            model.Id,
            model.ModelName,
            EventAction.Viewed,
            cancellationToken);

        return Results.Ok(AssetModelResponse.FromEntity(model));
    }

    private static async Task<IResult> CreateAssetModelAsync(
        CreateAssetModelRequest request,
        IAssetModelRepository repository,
        IManufacturerRepository manufacturers,
        IAssetTypeRepository mdmAssetTypes,
        IAssetCategoryRepository mdmCategories,
        IMaintenanceTypeRepository maintenanceTypes,
        IMongoDatabase database,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var validationErrors = request.Validate();

        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var model = request.ToEntity();
        model.Status = AssetMasterSectionValidation.NormalizeStatus(model.Status ?? MasterDataStatuses.Active);

        var existing = await repository.GetByModelCodeAsync(
            model.ModelCode,
            model.ClientId,
            cancellationToken);

        if (existing is not null)
        {
            return Results.Conflict(
                new { message = $"An asset model with code '{model.ModelCode}' already exists." });
        }

        var referenceError = await ResolveReferencesAsync(
                model,
                manufacturers,
                mdmAssetTypes,
                mdmCategories,
                database,
                cancellationToken)
            ?? await AssetMasterReferences.ResolveSectionsAsync(
                model.LifecycleSettings,
                model.Defaults,
                maintenanceTypes,
                manufacturers,
                cancellationToken);

        if (referenceError is not null)
        {
            return referenceError;
        }

        model = await repository.CreateAsync(
            model,
            cancellationToken);

        await eventLogger.LogAsync(
            "AssetModel",
            model.Id,
            model.ModelName,
            EventAction.Created,
            cancellationToken);

        return Results.Created(
            $"/api/master-data/asset-models/{model.Id}",
            AssetModelResponse.FromEntity(model));
    }

    private static async Task<IResult> UpdateAssetModelAsync(
        string id,
        UpdateAssetModelRequest request,
        IAssetModelRepository repository,
        IManufacturerRepository manufacturers,
        IAssetTypeRepository mdmAssetTypes,
        IAssetCategoryRepository mdmCategories,
        IMaintenanceTypeRepository maintenanceTypes,
        IMongoDatabase database,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid asset model id." });
        }

        var validationErrors = request.Validate();

        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var model = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (model is null)
        {
            return Results.NotFound();
        }

        request.ApplyTo(model);
        model.Status = AssetMasterSectionValidation.NormalizeStatus(model.Status ?? MasterDataStatuses.Active);

        var existing = await repository.GetByModelCodeAsync(
            model.ModelCode,
            model.ClientId,
            cancellationToken);

        if (existing is not null && existing.Id != id)
        {
            return Results.Conflict(
                new { message = $"An asset model with code '{model.ModelCode}' already exists." });
        }

        var referenceError = await ResolveReferencesAsync(
                model,
                manufacturers,
                mdmAssetTypes,
                mdmCategories,
                database,
                cancellationToken)
            ?? await AssetMasterReferences.ResolveSectionsAsync(
                model.LifecycleSettings,
                model.Defaults,
                maintenanceTypes,
                manufacturers,
                cancellationToken);

        if (referenceError is not null)
        {
            return referenceError;
        }

        var updated = await repository.UpdateAsync(
            id,
            model,
            cancellationToken);

        if (!updated)
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(
            "AssetModel",
            model.Id,
            model.ModelName,
            EventAction.Updated,
            cancellationToken);

        return Results.Ok(AssetModelResponse.FromEntity(model));
    }

    private static async Task<IResult> UpdateAssetModelStatusAsync(
        string id,
        UpdateAssetModelStatusRequest request,
        IAssetModelRepository repository,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid asset model id." });
        }

        var validationErrors = request.Validate();

        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var model = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (model is null)
        {
            return Results.NotFound();
        }

        model.Status = AssetMasterSectionValidation.NormalizeStatus(request.Status!);
        model.UpdatedBy = request.UpdatedBy;
        model.UpdatedAt = DateTime.UtcNow;

        var updated = await repository.UpdateAsync(
            id,
            model,
            cancellationToken);

        if (!updated)
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(
            "AssetModel",
            model.Id,
            model.ModelName,
            EventAction.Updated,
            cancellationToken);

        return Results.Ok(AssetModelResponse.FromEntity(model));
    }

    // Copies the model with its specifications and tabs (new ids); manufacturer, category and type stay the same.
    private static async Task<IResult> DuplicateAssetModelAsync(
        string id,
        DuplicateAssetModelRequest? request,
        IAssetModelRepository repository,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid asset model id." });
        }

        request ??= new DuplicateAssetModelRequest(null, null, null);
        var validationErrors = request.Validate();

        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var source = await repository.GetByIdAsync(id, cancellationToken);

        if (source is null)
        {
            return Results.NotFound();
        }

        var code = string.IsNullOrWhiteSpace(request.ModelCode)
            ? await FreeCopyCodeAsync(source, repository, cancellationToken)
            : request.ModelCode.Trim();

        if (await repository.GetByModelCodeAsync(code, source.ClientId, cancellationToken) is not null)
        {
            return Results.Conflict(
                new { message = $"An asset model with code '{code}' already exists." });
        }

        var copy = new AssetModelEntity
        {
            ModelName = string.IsNullOrWhiteSpace(request.ModelName) ? $"Copy of {source.ModelName}" : request.ModelName.Trim(),
            ModelCode = code,
            Manufacturer = Copy(source.Manufacturer),
            AssetType = Copy(source.AssetType),
            Category = Copy(source.Category),
            SubCategory = Copy(source.SubCategory),
            Description = source.Description,
            Lifecycle = source.Lifecycle,
            ImageUrl = source.ImageUrl,
            Specifications = AssetSpecificationDto.ToEntities(AssetSpecificationDto.FromEntities(source.Specifications)),
            LifecycleSettings = AssetLifecycleSettingsDto.FromEntity(source.LifecycleSettings)?.ToEntity(),
            Financial = AssetFinancialSettingsDto.FromEntity(source.Financial)?.ToEntity(),
            Defaults = AssetDefaultSettingsDto.FromEntity(source.Defaults)?.ToEntity(),
            MaintenanceStrategy = source.MaintenanceStrategy,
            ProcurementType = source.ProcurementType,
            Subcategories = [.. source.Subcategories],
            TaggingFormat = source.TaggingFormat,
            TrackingMethod = source.TrackingMethod,
            SerialRequired = source.SerialRequired,
            Assignable = source.Assignable,
            Status = source.Status,
            CreatedBy = request.CreatedBy,
            ClientId = source.ClientId,
            TenantId = source.TenantId,
            CreatedAt = DateTime.UtcNow,
            IsDeleted = false
        };

        copy = await repository.CreateAsync(copy, cancellationToken);

        await eventLogger.LogAsync(
            "AssetModel",
            copy.Id,
            copy.ModelName,
            EventAction.Created,
            cancellationToken);

        return Results.Created(
            $"/api/master-data/asset-models/{copy.Id}",
            AssetModelResponse.FromEntity(copy));
    }

    private static async Task<string> FreeCopyCodeAsync(AssetModelEntity source, IAssetModelRepository repository, CancellationToken cancellationToken)
    {
        var baseCode = $"{source.ModelCode}-COPY";
        var candidate = baseCode;
        for (var n = 2; await repository.GetByModelCodeAsync(candidate, source.ClientId, cancellationToken) is not null; n++)
        {
            candidate = $"{baseCode}{n}";
        }

        return candidate;
    }

    private static MasterDataReference? Copy(MasterDataReference? reference) =>
        reference is null ? null : new MasterDataReference { Id = reference.Id, Name = reference.Name };

    private static async Task<IResult> DeleteAssetModelAsync(
        string id,
        IAssetModelRepository repository,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid asset model id." });
        }

        var model = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (model is null)
        {
            return Results.NotFound();
        }

        var deleted = await repository.DeleteAsync(
            id,
            cancellationToken);

        if (!deleted)
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(
            "AssetModel",
            model.Id,
            model.ModelName,
            EventAction.Deleted,
            cancellationToken);

        return Results.NoContent();
    }

    /// <summary>
    /// Checks the manufacturer exists, and that the category and asset type exist in the Asset service's masters (the
    /// same category / sub-category / type lists Asset Registration uses), copying their current names onto the model.
    /// The category is a top-level category; the type must belong to it or to one of its sub-categories. When no category
    /// is given the type's (top-level) category is used. Returns an error result, or null when valid.
    /// </summary>
    private static async Task<IResult?> ResolveReferencesAsync(
        AssetModelEntity model,
        IManufacturerRepository manufacturers,
        IAssetTypeRepository mdmAssetTypes,
        IAssetCategoryRepository mdmCategories,
        IMongoDatabase database,
        CancellationToken cancellationToken)
    {
        if (model.Manufacturer is not null)
        {
            var manufacturer = MongoObjectId.IsValid(model.Manufacturer.Id!)
                ? await manufacturers.GetByIdAsync(model.Manufacturer.Id!, cancellationToken)
                : null;

            if (manufacturer is null)
            {
                return Results.BadRequest(
                    new { message = $"Manufacturer '{model.Manufacturer.Id}' was not found." });
            }

            model.Manufacturer.Name = manufacturer.ManufacturerName;
        }

        AssetCatalogLookup.CatalogCategory? typeCategory = null;
        AssetCatalogLookup.CatalogCategory? typeSubCategory = null;

        if (model.AssetType is not null)
        {
            var assetType = await AssetCatalogLookup.FindTypeAsync(database, model.AssetType.Id, cancellationToken);

            if (assetType is null)
            {
                // Older models point at this service's asset types (Master Data > Asset Type) instead.
                var mdmAssetType = MongoObjectId.IsValid(model.AssetType.Id)
                    ? await mdmAssetTypes.GetByIdAsync(model.AssetType.Id!, cancellationToken)
                    : null;

                if (mdmAssetType is null)
                {
                    return Results.BadRequest(
                        new { message = $"Asset type '{model.AssetType.Id}' was not found." });
                }

                model.AssetType.Name = mdmAssetType.AssetTypeName;
                return await ResolveMdmCategoryAsync(model, mdmAssetType.Category, database, mdmCategories, cancellationToken);
            }

            model.AssetType.Name = assetType.Name;
            typeCategory = await AssetCatalogLookup.FindCategoryAsync(database, assetType.CategoryId, cancellationToken);

            // A type under a sub-category belongs to that sub-category's parent category
            if (typeCategory?.ParentId is not null)
            {
                typeSubCategory = typeCategory;
                typeCategory = await AssetCatalogLookup.FindCategoryAsync(database, typeCategory.ParentId, cancellationToken) ?? typeCategory;
            }
        }

        if (model.Category is null && typeCategory is not null)
        {
            model.Category = new MasterDataReference { Id = typeCategory.Id, Name = typeCategory.Name };
        }

        if (model.SubCategory is null && typeSubCategory is not null)
        {
            model.SubCategory = new MasterDataReference { Id = typeSubCategory.Id, Name = typeSubCategory.Name };
        }

        if (model.Category is null)
        {
            return model.SubCategory is null
                ? null
                : Results.BadRequest(new { message = "Select a category for the sub category." });
        }

        var category = await AssetCatalogLookup.FindCategoryAsync(database, model.Category.Id, cancellationToken);

        if (category is null)
        {
            return typeCategory is null
                ? await ResolveMdmCategoryAsync(model, null, database, mdmCategories, cancellationToken)
                : Results.BadRequest(new { message = $"Asset category '{model.Category.Id}' was not found." });
        }

        model.Category.Name = category.Name;

        if (typeCategory is not null && typeCategory.Id != category.Id)
        {
            return Results.BadRequest(
                new { message = $"Asset type '{model.AssetType!.Name}' belongs to category '{typeCategory.Name}', not '{category.Name}'." });
        }

        if (model.SubCategory is not null)
        {
            var subCategory = await AssetCatalogLookup.FindCategoryAsync(database, model.SubCategory.Id, cancellationToken);

            if (subCategory is null || subCategory.ParentId != category.Id)
            {
                return Results.BadRequest(
                    new { message = $"Sub category '{model.SubCategory.Id}' was not found under category '{category.Name}'." });
            }

            model.SubCategory.Name = subCategory.Name;

            if (typeSubCategory is not null && typeSubCategory.Id != subCategory.Id)
            {
                return Results.BadRequest(
                    new { message = $"Asset type '{model.AssetType!.Name}' belongs to sub category '{typeSubCategory.Name}', not '{subCategory.Name}'." });
            }
        }

        return null;
    }

    /// <summary>
    /// For a model whose asset type is one of this service's asset types: the category is the Asset service's or this
    /// service's, and must be the asset type's own category when it has one (taken from it when none is given).
    /// </summary>
    private static async Task<IResult?> ResolveMdmCategoryAsync(
        AssetModelEntity model,
        MasterDataReference? assetTypeCategory,
        IMongoDatabase database,
        IAssetCategoryRepository mdmCategories,
        CancellationToken cancellationToken)
    {
        if (model.Category is null && assetTypeCategory?.Id is not null)
        {
            model.Category = Copy(assetTypeCategory);
        }

        if (assetTypeCategory?.Id is not null && model.Category?.Id is not null && model.Category.Id != assetTypeCategory.Id)
        {
            return Results.BadRequest(
                new { message = $"Asset type '{model.AssetType?.Name}' belongs to category '{assetTypeCategory.Name}', not '{model.Category.Name}'." });
        }

        var categoryError = await AssetMasterReferences.ResolveCategoryAsync(model.Category, database, mdmCategories, cancellationToken);

        if (categoryError is not null || model.SubCategory?.Id is null)
        {
            return categoryError;
        }

        if (model.Category?.Id is null)
        {
            return Results.BadRequest(new { message = "Select a category for the sub category." });
        }

        var subCategory = await AssetCatalogLookup.FindCategoryAsync(database, model.SubCategory.Id, cancellationToken);

        if (subCategory is null || subCategory.ParentId != model.Category.Id)
        {
            return Results.BadRequest(
                new { message = $"Sub category '{model.SubCategory.Id}' was not found under category '{model.Category.Name}'." });
        }

        model.SubCategory.Name = subCategory.Name;
        return null;
    }
}
