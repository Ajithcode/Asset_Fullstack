using A360.MasterDataManagement.Api.Contracts;
using A360.MasterDataManagement.Api.Validation;
using A360.MasterDataManagement.Domain.Entities;
using A360.MasterDataManagement.Domain.ValueObjects;
using A360.MasterDataManagement.Repository.Repositories;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Repository.Repositories;
using MongoDB.Driver;
using AssetSubTypeEntity = A360.MasterDataManagement.Domain.Entities.AssetSubType;

namespace A360.MasterDataManagement.Api.Endpoints;

public static class AssetSubTypeEndpoints
{
    private const string EntityType = "AssetSubType";

    public static RouteGroupBuilder MapAssetSubTypeEndpoints(
        this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/master-data/asset-sub-types")
            .WithTags("AssetSubTypes");

        group.MapGet("", GetAssetSubTypesAsync)
            .WithName("GetAssetSubTypes");

        group.MapGet("/summary", GetAssetSubTypeSummaryAsync)
            .WithName("GetAssetSubTypeSummary");

        group.MapGet("/tag-sample", GetTagSample)
            .WithName("GetAssetSubTypeTagSample");

        group.MapGet("/subcategory-options", GetSubCategoryOptionsAsync)
            .WithName("GetAssetSubTypeSubCategoryOptions");

        group.MapGet("/{id}", GetAssetSubTypeByIdAsync)
            .WithName("GetAssetSubTypeById");

        group.MapPost("", CreateAssetSubTypeAsync)
            .WithName("CreateAssetSubType");

        group.MapPut("/{id}", UpdateAssetSubTypeAsync)
            .WithName("UpdateAssetSubType");

        group.MapPatch("/{id}/status", UpdateAssetSubTypeStatusAsync)
            .WithName("UpdateAssetSubTypeStatus");

        group.MapPost("/{id}/duplicate", DuplicateAssetSubTypeAsync)
            .WithName("DuplicateAssetSubType");

        group.MapDelete("/{id}", DeleteAssetSubTypeAsync)
            .WithName("DeleteAssetSubType");

        return group;
    }

    private static async Task<IResult> GetAssetSubTypesAsync(
        string? search,
        string? status,
        string? assetTypeId,
        string? categoryId,
        string? clientId,
        IAssetSubTypeRepository repository,
        CancellationToken cancellationToken)
    {
        var subTypes = await repository.SearchAsync(
            new AssetSubTypeFilter(search, status, assetTypeId, categoryId, clientId),
            cancellationToken);

        var assetCounts = await repository.CountRegisteredAssetsAsync(cancellationToken);

        return Results.Ok(subTypes.Select(subType => AssetSubTypeResponse.FromEntity(subType, assetCounts)));
    }

    // The cards above the list: Total Sub Types, Active, Inactive and Parent Asset Types.
    private static async Task<IResult> GetAssetSubTypeSummaryAsync(
        string? clientId,
        IAssetSubTypeRepository repository,
        CancellationToken cancellationToken)
    {
        var summary = await repository.GetSummaryAsync(clientId, cancellationToken);

        return Results.Ok(new AssetSubTypeSummaryResponse(
            summary.Total,
            summary.Active,
            summary.Inactive,
            summary.ParentAssetTypes));
    }

    // The "Sample:" line under Tagging Format, e.g. DGS-{YY}-{0000} -> DGS-26-0001.
    private static IResult GetTagSample(string? format)
    {
        var problem = AssetTagFormat.Problem(format);
        return Results.Ok(new AssetTagSampleResponse(
            format?.Trim() ?? string.Empty,
            AssetTagFormat.Sample(format),
            problem is null,
            problem));
    }

    // The Subcategory list on the form: sub-categories of the picked asset type's category.
    private static async Task<IResult> GetSubCategoryOptionsAsync(
        string? assetTypeId,
        IAssetTypeRepository assetTypes,
        IAssetSubCategoryRepository subCategories,
        IMongoDatabase database,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(assetTypeId))
        {
            return Results.BadRequest(
                new { message = "assetTypeId is required." });
        }

        var assetType = await assetTypes.GetByIdAsync(assetTypeId!, cancellationToken);
        if (assetType is null)
        {
            return Results.NotFound();
        }

        var categoryId = assetType.Category?.Id;
        if (string.IsNullOrWhiteSpace(categoryId))
        {
            return Results.Ok(Array.Empty<MasterDataReferenceDto>());
        }

        var options = (await AssetCatalogLookup.FindChildCategoriesAsync(database, categoryId, cancellationToken))
            .Select(child => new MasterDataReferenceDto(child.Id, child.Name))
            .ToList();

        if (options.Count == 0)
        {
            options = (await subCategories.SearchAsync(
                    new AssetSubCategoryFilter(null, null, null, categoryId, null, null),
                    cancellationToken))
                .Select(sub => new MasterDataReferenceDto(sub.Id, sub.SubCategoryName))
                .OrderBy(sub => sub.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        return Results.Ok(options);
    }

    private static async Task<IResult> GetAssetSubTypeByIdAsync(
        string id,
        IAssetSubTypeRepository repository,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid asset sub type id." });
        }

        var subType = await repository.GetByIdAsync(id, cancellationToken);
        if (subType is null)
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(EntityType, subType.Id, subType.SubTypeName, EventAction.Viewed, cancellationToken);

        var assetCounts = await repository.CountRegisteredAssetsAsync(cancellationToken);
        return Results.Ok(AssetSubTypeResponse.FromEntity(subType, assetCounts));
    }

    private static async Task<IResult> CreateAssetSubTypeAsync(
        CreateAssetSubTypeRequest request,
        IAssetSubTypeRepository repository,
        IAssetTypeRepository assetTypes,
        IAssetSubCategoryRepository subCategories,
        IMaintenanceTypeRepository maintenanceTypes,
        IManufacturerRepository manufacturers,
        IMongoDatabase database,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var validationErrors = request.Validate();
        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var subType = request.ToEntity();
        subType.Status = AssetMasterSectionValidation.NormalizeStatus(subType.Status ?? MasterDataStatuses.Active);

        var problem = await CheckAsync(subType, null, repository, assetTypes, subCategories, maintenanceTypes, manufacturers, database, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        subType = await repository.CreateAsync(subType, cancellationToken);

        await eventLogger.LogAsync(EntityType, subType.Id, subType.SubTypeName, EventAction.Created, cancellationToken);

        return Results.Created(
            $"/api/master-data/asset-sub-types/{subType.Id}",
            AssetSubTypeResponse.FromEntity(subType));
    }

    private static async Task<IResult> UpdateAssetSubTypeAsync(
        string id,
        UpdateAssetSubTypeRequest request,
        IAssetSubTypeRepository repository,
        IAssetTypeRepository assetTypes,
        IAssetSubCategoryRepository subCategories,
        IMaintenanceTypeRepository maintenanceTypes,
        IManufacturerRepository manufacturers,
        IMongoDatabase database,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid asset sub type id." });
        }

        var validationErrors = request.Validate();
        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var subType = await repository.GetByIdAsync(id, cancellationToken);
        if (subType is null)
        {
            return Results.NotFound();
        }

        request.ApplyTo(subType);
        subType.Status = AssetMasterSectionValidation.NormalizeStatus(subType.Status ?? MasterDataStatuses.Active);

        var problem = await CheckAsync(subType, id, repository, assetTypes, subCategories, maintenanceTypes, manufacturers, database, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        if (!await repository.UpdateAsync(id, subType, cancellationToken))
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(EntityType, subType.Id, subType.SubTypeName, EventAction.Updated, cancellationToken);

        var assetCounts = await repository.CountRegisteredAssetsAsync(cancellationToken);
        return Results.Ok(AssetSubTypeResponse.FromEntity(subType, assetCounts));
    }

    private static async Task<IResult> UpdateAssetSubTypeStatusAsync(
        string id,
        UpdateAssetSubTypeStatusRequest request,
        IAssetSubTypeRepository repository,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid asset sub type id." });
        }

        var validationErrors = request.Validate();
        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var subType = await repository.GetByIdAsync(id, cancellationToken);
        if (subType is null)
        {
            return Results.NotFound();
        }

        subType.Status = AssetMasterSectionValidation.NormalizeStatus(request.Status!);
        subType.UpdatedBy = request.UpdatedBy;
        subType.UpdatedAt = DateTime.UtcNow;

        if (!await repository.UpdateAsync(id, subType, cancellationToken))
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(EntityType, subType.Id, subType.SubTypeName, EventAction.Updated, cancellationToken);

        var assetCounts = await repository.CountRegisteredAssetsAsync(cancellationToken);
        return Results.Ok(AssetSubTypeResponse.FromEntity(subType, assetCounts));
    }

    // Copies the sub type with its specifications, tabs and custom fields (new ids), under the same asset type.
    private static async Task<IResult> DuplicateAssetSubTypeAsync(
        string id,
        DuplicateAssetSubTypeRequest? request,
        IAssetSubTypeRepository repository,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid asset sub type id." });
        }

        request ??= new DuplicateAssetSubTypeRequest(null, null, null);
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

        var name = string.IsNullOrWhiteSpace(request.SubTypeName)
            ? await FreeCopyNameAsync(source, repository, cancellationToken)
            : request.SubTypeName.Trim();
        var code = string.IsNullOrWhiteSpace(request.Code)
            ? await FreeCopyCodeAsync(source, repository, cancellationToken)
            : request.Code.Trim();

        if (await repository.GetByCodeAsync(code, source.ClientId, cancellationToken) is not null)
        {
            return Results.Conflict(
                new { message = $"An asset sub type with code '{code}' already exists." });
        }

        if (await repository.NameExistsUnderAssetTypeAsync(name, source.AssetType.Id!, source.ClientId, null, cancellationToken))
        {
            return Results.Conflict(
                new { message = $"Asset type '{source.AssetType.Name}' already has a sub type named '{name}'." });
        }

        var copy = new AssetSubTypeEntity
        {
            SubTypeName = name,
            Code = code,
            AssetType = Copy(source.AssetType)!,
            Category = Copy(source.Category),
            SubCategory = Copy(source.SubCategory),
            TaggingFormat = source.TaggingFormat,
            Description = source.Description,
            ImageUrl = source.ImageUrl,
            Icon = source.Icon,
            Specifications = AssetSpecificationDto.ToEntities(AssetSpecificationDto.FromEntities(source.Specifications)),
            Lifecycle = AssetLifecycleSettingsDto.FromEntity(source.Lifecycle)?.ToEntity(),
            Defaults = AssetDefaultSettingsDto.FromEntity(source.Defaults)?.ToEntity(),
            CustomFields = AssetCustomFieldDto.ToEntities(AssetCustomFieldDto.FromEntities(source.CustomFields)),
            SettingsJson = source.SettingsJson,
            Status = source.Status,
            CreatedBy = request.CreatedBy,
            ClientId = source.ClientId,
            TenantId = source.TenantId,
            CreatedAt = DateTime.UtcNow,
            IsDeleted = false
        };

        copy = await repository.CreateAsync(copy, cancellationToken);

        await eventLogger.LogAsync(EntityType, copy.Id, copy.SubTypeName, EventAction.Created, cancellationToken);

        return Results.Created(
            $"/api/master-data/asset-sub-types/{copy.Id}",
            AssetSubTypeResponse.FromEntity(copy));
    }

    private static async Task<IResult> DeleteAssetSubTypeAsync(
        string id,
        IAssetSubTypeRepository repository,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid asset sub type id." });
        }

        var subType = await repository.GetByIdAsync(id, cancellationToken);
        if (subType is null)
        {
            return Results.NotFound();
        }

        var assetCounts = await repository.CountRegisteredAssetsAsync(cancellationToken);
        var assets = assetCounts.GetValueOrDefault(subType.SubTypeName);
        if (assets > 0)
        {
            return Results.Conflict(
                new { message = $"{assets} registered asset(s) use this sub type. Change them or set the sub type Inactive instead." });
        }

        if (!await repository.DeleteAsync(id, cancellationToken))
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(EntityType, subType.Id, subType.SubTypeName, EventAction.Deleted, cancellationToken);

        return Results.NoContent();
    }

    /// <summary>
    /// Unique code, unique name under the asset type, the asset type exists (its name and category are copied on),
    /// the sub-category belongs to that category, and the tabs' references exist. Returns an error result, or null.
    /// </summary>
    private static async Task<IResult?> CheckAsync(
        AssetSubTypeEntity subType,
        string? id,
        IAssetSubTypeRepository repository,
        IAssetTypeRepository assetTypes,
        IAssetSubCategoryRepository subCategories,
        IMaintenanceTypeRepository maintenanceTypes,
        IManufacturerRepository manufacturers,
        IMongoDatabase database,
        CancellationToken cancellationToken)
    {
        var sameCode = await repository.GetByCodeAsync(subType.Code, subType.ClientId, cancellationToken);
        if (sameCode is not null && sameCode.Id != id)
        {
            return Results.Conflict(
                new { message = $"An asset sub type with code '{subType.Code}' already exists." });
        }

        var assetType = MongoObjectId.IsValid(subType.AssetType.Id)
            ? await assetTypes.GetByIdAsync(subType.AssetType.Id!, cancellationToken)
            : null;

        if (assetType is null)
        {
            return Results.BadRequest(
                new { message = $"Asset type '{subType.AssetType.Id}' was not found." });
        }

        subType.AssetType.Name = assetType.AssetTypeName;
        subType.Category = Copy(assetType.Category);

        if (await repository.NameExistsUnderAssetTypeAsync(subType.SubTypeName, assetType.Id, subType.ClientId, id, cancellationToken))
        {
            return Results.Conflict(
                new { message = $"Asset type '{assetType.AssetTypeName}' already has a sub type named '{subType.SubTypeName}'." });
        }

        return await AssetMasterReferences.ResolveSubCategoryAsync(subType.SubCategory, subType.Category, database, subCategories, cancellationToken)
            ?? await AssetMasterReferences.ResolveSectionsAsync(subType.Lifecycle, subType.Defaults, maintenanceTypes, manufacturers, cancellationToken);
    }

    private static async Task<string> FreeCopyNameAsync(AssetSubTypeEntity source, IAssetSubTypeRepository repository, CancellationToken cancellationToken)
    {
        var baseName = $"Copy of {source.SubTypeName}";
        var candidate = baseName;
        for (var n = 2; await repository.NameExistsUnderAssetTypeAsync(candidate, source.AssetType.Id!, source.ClientId, null, cancellationToken); n++)
        {
            candidate = $"{baseName} ({n})";
        }

        return candidate;
    }

    private static async Task<string> FreeCopyCodeAsync(AssetSubTypeEntity source, IAssetSubTypeRepository repository, CancellationToken cancellationToken)
    {
        var baseCode = $"{source.Code}-COPY";
        var candidate = baseCode;
        for (var n = 2; await repository.GetByCodeAsync(candidate, source.ClientId, cancellationToken) is not null; n++)
        {
            candidate = $"{baseCode}{n}";
        }

        return candidate;
    }

    private static MasterDataReference? Copy(MasterDataReference? reference) =>
        reference is null ? null : new MasterDataReference { Id = reference.Id, Name = reference.Name };
}
