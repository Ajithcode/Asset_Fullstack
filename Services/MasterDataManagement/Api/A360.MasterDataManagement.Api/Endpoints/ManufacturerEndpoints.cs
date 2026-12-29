using MongoDB.Driver;
using ManufacturerEntity = A360.MasterDataManagement.Domain.Entities.Manufacturer;
using A360.MasterDataManagement.Api.Contracts;
using A360.MasterDataManagement.Api.Validation;
using A360.MasterDataManagement.Repository.Repositories;
using A360.Domain.Entities;
using A360.Repository.Activity;
using A360.Repository.Repositories;

namespace A360.MasterDataManagement.Api.Endpoints;

public static class ManufacturerEndpoints
{
    public static RouteGroupBuilder MapManufacturerEndpoints(
        this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/master-data/manufacturers")
            .WithTags("Manufacturers");

        group.MapGet("", GetManufacturersAsync)
            .WithName("GetManufacturers");

        group.MapGet("/summary", GetManufacturerSummaryAsync)
            .WithName("GetManufacturerSummary");

        group.MapGet("/{id}", GetManufacturerByIdAsync)
            .WithName("GetManufacturerById");

        group.MapPost("", CreateManufacturerAsync)
            .WithName("CreateManufacturer");

        group.MapPut("/{id}", UpdateManufacturerAsync)
            .WithName("UpdateManufacturer");

        group.MapPatch("/{id}/status", UpdateManufacturerStatusAsync)
            .WithName("UpdateManufacturerStatus");

        group.MapPost("/{id}/duplicate", DuplicateManufacturerAsync)
            .WithName("DuplicateManufacturer");

        group.MapDelete("/{id}", DeleteManufacturerAsync)
            .WithName("DeleteManufacturer");

        return group;
    }

    private static async Task<IResult> GetManufacturersAsync(
        string? search,
        string? status,
        string? country,
        string? assetTypeId,
        string? clientId,
        IManufacturerRepository repository,
        IAssetModelRepository assetModels,
        CancellationToken cancellationToken)
    {
        IEnumerable<ManufacturerEntity> manufacturers = await repository.SearchAsync(
            new ManufacturerFilter(search, status, country, clientId),
            cancellationToken);

        // Asset Type filter: manufacturers with a model of that type, or listing it on their Default Settings tab.
        if (!string.IsNullOrWhiteSpace(assetTypeId))
        {
            var supplying = (await assetModels.ManufacturerIdsForAssetTypeAsync(assetTypeId, cancellationToken))
                .Concat(await repository.IdsSupplyingAssetTypeAsync(assetTypeId, cancellationToken))
                .ToHashSet();
            manufacturers = manufacturers.Where(x => supplying.Contains(x.Id)).ToList();
        }

        var assetCounts = await repository.CountRegisteredAssetsAsync(cancellationToken);

        // One query for the models of every manufacturer in the page.
        var models = (await assetModels.GetByManufacturersAsync(
                manufacturers.Select(x => x.Id).ToList(),
                cancellationToken))
            .ToLookup(x => x.Manufacturer!.Id);

        return Results.Ok(
            manufacturers.Select(x => ManufacturerResponse.FromEntity(x, ToModelList(models[x.Id]), assetCounts)));
    }

    // The cards above the list: Total Manufacturers, Active, Inactive and Asset Models.
    private static async Task<IResult> GetManufacturerSummaryAsync(
        string? clientId,
        IManufacturerRepository repository,
        IAssetModelRepository assetModels,
        CancellationToken cancellationToken)
    {
        var (total, active) = await repository.CountAsync(clientId, cancellationToken);
        var models = await assetModels.CountWithManufacturerAsync(clientId, cancellationToken);

        return Results.Ok(new ManufacturerSummaryResponse(total, active, total - active, (int)models));
    }

    private static async Task<IResult> GetManufacturerByIdAsync(
        string id,
        IManufacturerRepository repository,
        IAssetModelRepository assetModels,
        IMongoDatabase database,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid manufacturer id." });
        }

        var manufacturer = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (manufacturer is null)
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(
            "Manufacturer",
            manufacturer.Id,
            manufacturer.ManufacturerName,
            EventAction.Viewed,
            cancellationToken);

        return Results.Ok(await ToResponseAsync(manufacturer, assetModels, database, cancellationToken));
    }

    private static async Task<IResult> CreateManufacturerAsync(
        CreateManufacturerRequest request,
        IManufacturerRepository repository,
        IAssetModelRepository assetModels,
        IMongoDatabase database,
        IAssetTypeRepository assetTypes,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        var validationErrors = request.Validate();

        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var manufacturer = request.ToEntity();
        manufacturer.Status = AssetMasterSectionValidation.NormalizeStatus(manufacturer.Status ?? MasterDataStatuses.Active);

        var existing = await repository.GetByCodeAsync(
            manufacturer.Code,
            manufacturer.ClientId,
            cancellationToken);

        if (existing is not null)
        {
            return Results.Conflict(
                new { message = $"A manufacturer with code '{manufacturer.Code}' already exists." });
        }

        var modelIds = request.Models?.Select(x => x.Id!.Trim()).ToList();

        var modelsError = await CheckModelsExistAsync(
            modelIds,
            assetModels,
            cancellationToken);

        if (modelsError is not null)
        {
            return modelsError;
        }

        var assetTypesError = await ResolveAssetTypesAsync(manufacturer, assetTypes, cancellationToken);

        if (assetTypesError is not null)
        {
            return assetTypesError;
        }

        manufacturer = await repository.CreateAsync(
            manufacturer,
            cancellationToken);

        if (modelIds is not null)
        {
            await assetModels.SetManufacturerModelsAsync(
                manufacturer.Id,
                manufacturer.ManufacturerName,
                modelIds,
                cancellationToken);
        }

        await eventLogger.LogAsync(
            "Manufacturer",
            manufacturer.Id,
            manufacturer.ManufacturerName,
            EventAction.Created,
            cancellationToken);

        return Results.Created(
            $"/api/master-data/manufacturers/{manufacturer.Id}",
            await ToResponseAsync(manufacturer, assetModels, database, cancellationToken));
    }

    private static async Task<IResult> UpdateManufacturerAsync(
        string id,
        UpdateManufacturerRequest request,
        IManufacturerRepository repository,
        [AsParameters] InventoryLookups lookups,
        IAssetModelRepository assetModels,
        IMongoDatabase database,
        IAssetTypeRepository assetTypes,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid manufacturer id." });
        }

        var validationErrors = request.Validate();

        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var manufacturer = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (manufacturer is null)
        {
            return Results.NotFound();
        }

        var previousName = manufacturer.ManufacturerName;

        request.ApplyTo(manufacturer);
        manufacturer.Status = AssetMasterSectionValidation.NormalizeStatus(manufacturer.Status ?? MasterDataStatuses.Active);

        var existing = await repository.GetByCodeAsync(
            manufacturer.Code,
            manufacturer.ClientId,
            cancellationToken);

        if (existing is not null && existing.Id != id)
        {
            return Results.Conflict(
                new { message = $"A manufacturer with code '{manufacturer.Code}' already exists." });
        }

        var modelIds = request.Models?.Select(x => x.Id!.Trim()).ToList();

        var modelsError = await CheckModelsExistAsync(
            modelIds,
            assetModels,
            cancellationToken);

        if (modelsError is not null)
        {
            return modelsError;
        }

        var assetTypesError = await ResolveAssetTypesAsync(manufacturer, assetTypes, cancellationToken);

        if (assetTypesError is not null)
        {
            return assetTypesError;
        }

        var updated = await repository.UpdateAsync(
            id,
            manufacturer,
            cancellationToken);

        if (!updated)
        {
            return Results.NotFound();
        }

        if (previousName != manufacturer.ManufacturerName)
        {
            await InventoryReferences.RenameAsync(lookups.Database, InventoryReferences.ManufacturerUses, id, manufacturer.ManufacturerName, cancellationToken);
        }

        if (modelIds is not null)
        {
            await assetModels.SetManufacturerModelsAsync(
                id,
                manufacturer.ManufacturerName,
                modelIds,
                cancellationToken);
        }
        else if (previousName != manufacturer.ManufacturerName)
        {
            await assetModels.UpdateManufacturerNameAsync(
                id,
                manufacturer.ManufacturerName,
                cancellationToken);
        }

        await eventLogger.LogAsync(
            "Manufacturer",
            manufacturer.Id,
            manufacturer.ManufacturerName,
            EventAction.Updated,
            cancellationToken);

        return Results.Ok(await ToResponseAsync(manufacturer, assetModels, database, cancellationToken));
    }

    private static async Task<IResult> UpdateManufacturerStatusAsync(
        string id,
        UpdateManufacturerStatusRequest request,
        IManufacturerRepository repository,
        IAssetModelRepository assetModels,
        IMongoDatabase database,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid manufacturer id." });
        }

        var validationErrors = request.Validate();

        if (validationErrors.Count > 0)
        {
            return Results.ValidationProblem(validationErrors);
        }

        var manufacturer = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (manufacturer is null)
        {
            return Results.NotFound();
        }

        manufacturer.Status = AssetMasterSectionValidation.NormalizeStatus(request.Status!);
        manufacturer.UpdatedBy = request.UpdatedBy;
        manufacturer.UpdatedAt = DateTime.UtcNow;

        var updated = await repository.UpdateAsync(
            id,
            manufacturer,
            cancellationToken);

        if (!updated)
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(
            "Manufacturer",
            manufacturer.Id,
            manufacturer.ManufacturerName,
            EventAction.Updated,
            cancellationToken);

        return Results.Ok(await ToResponseAsync(manufacturer, assetModels, database, cancellationToken));
    }

    private static async Task<IResult> DeleteManufacturerAsync(
        string id,
        IManufacturerRepository repository,
        [AsParameters] InventoryLookups lookups,
        IAssetModelRepository assetModels,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid manufacturer id." });
        }

        var manufacturer = await repository.GetByIdAsync(
            id,
            cancellationToken);

        if (manufacturer is null)
        {
            return Results.NotFound();
        }

        if (await assetModels.AnyWithManufacturerAsync(id, cancellationToken))
        {
            return Results.Conflict(
                new { message = "Asset models still belong to this manufacturer. Delete or move them first." });
        }

        var assets = (await repository.CountRegisteredAssetsAsync(cancellationToken)).GetValueOrDefault(manufacturer.ManufacturerName);
        if (assets > 0)
        {
            return Results.Conflict(
                new { message = $"{assets} registered asset(s) name this manufacturer. Change them or set the manufacturer Inactive instead." });
        }

        if (await InventoryReferences.InUseAsync(lookups.Database, InventoryReferences.ManufacturerUses, id, cancellationToken))
        {
            return Results.Conflict(
                new { message = "Items still name this manufacturer. Change them first, or set the manufacturer to Inactive." });
        }

        var deleted = await repository.DeleteAsync(
            id,
            cancellationToken);

        if (!deleted)
        {
            return Results.NotFound();
        }

        await eventLogger.LogAsync(
            "Manufacturer",
            manufacturer.Id,
            manufacturer.ManufacturerName,
            EventAction.Deleted,
            cancellationToken);

        return Results.NoContent();
    }

    // Copies the manufacturer with its contact, support and default settings; its models are not moved.
    private static async Task<IResult> DuplicateManufacturerAsync(
        string id,
        DuplicateManufacturerRequest? request,
        IManufacturerRepository repository,
        IAssetModelRepository assetModels,
        IMongoDatabase database,
        IEventLogger eventLogger,
        CancellationToken cancellationToken)
    {
        if (!MongoObjectId.IsValid(id))
        {
            return Results.BadRequest(
                new { message = "Invalid manufacturer id." });
        }

        request ??= new DuplicateManufacturerRequest(null, null, null);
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

        var code = request.Code?.Trim();
        if (string.IsNullOrEmpty(code))
        {
            code = $"{source.Code}-COPY";
            for (var n = 2; await repository.GetByCodeAsync(code, source.ClientId, cancellationToken) is not null; n++)
            {
                code = $"{source.Code}-COPY{n}";
            }
        }
        else if (await repository.GetByCodeAsync(code, source.ClientId, cancellationToken) is not null)
        {
            return Results.Conflict(
                new { message = $"A manufacturer with code '{code}' already exists." });
        }

        var copy = new ManufacturerEntity
        {
            ManufacturerName = string.IsNullOrWhiteSpace(request.ManufacturerName) ? $"Copy of {source.ManufacturerName}" : request.ManufacturerName.Trim(),
            Code = code,
            Country = source.Country,
            Website = source.Website,
            Description = source.Description,
            ContactPerson = source.ContactPerson,
            Email = source.Email,
            PhoneNumber = source.PhoneNumber,
            LogoUrl = source.LogoUrl,
            BadgeColor = source.BadgeColor,
            Address = ManufacturerAddressDto.FromEntity(source.Address)?.ToEntity(),
            Support = ManufacturerSupportDto.FromEntity(source.Support)?.ToEntity(),
            DefaultSettings = ManufacturerDefaultSettingsDto.FromEntity(source.DefaultSettings)?.ToEntity(),
            SecondaryContact = source.SecondaryContact,
            SecondaryEmail = source.SecondaryEmail,
            SecondaryPhone = source.SecondaryPhone,
            PaymentTerms = source.PaymentTerms,
            WarrantyRegistration = source.WarrantyRegistration,
            AutoCreateWarranty = source.AutoCreateWarranty,
            Status = source.Status,
            CreatedBy = request.CreatedBy,
            ClientId = source.ClientId,
            TenantId = source.TenantId,
            CreatedAt = DateTime.UtcNow,
            IsDeleted = false
        };

        copy = await repository.CreateAsync(copy, cancellationToken);

        await eventLogger.LogAsync(
            "Manufacturer",
            copy.Id,
            copy.ManufacturerName,
            EventAction.Created,
            cancellationToken);

        return Results.Created(
            $"/api/master-data/manufacturers/{copy.Id}",
            await ToResponseAsync(copy, assetModels, database, cancellationToken));
    }

    /// <summary>The asset types on the Default Settings tab exist (this service's asset types); copies their names.</summary>
    private static async Task<IResult?> ResolveAssetTypesAsync(
        ManufacturerEntity manufacturer,
        IAssetTypeRepository assetTypes,
        CancellationToken cancellationToken)
    {
        foreach (var reference in manufacturer.DefaultSettings?.AssetTypes ?? [])
        {
            var assetType = MongoObjectId.IsValid(reference.Id)
                ? await assetTypes.GetByIdAsync(reference.Id!, cancellationToken)
                : null;

            if (assetType is null)
            {
                return Results.BadRequest(
                    new { message = $"Asset type '{reference.Id}' was not found." });
            }

            reference.Name = assetType.AssetTypeName;
        }

        return null;
    }

    private static async Task<IResult?> CheckModelsExistAsync(
        IReadOnlyCollection<string>? modelIds,
        IAssetModelRepository assetModels,
        CancellationToken cancellationToken)
    {
        if (modelIds is null || modelIds.Count == 0)
        {
            return null;
        }

        var invalid = modelIds.FirstOrDefault(x => !MongoObjectId.IsValid(x));

        if (invalid is null)
        {
            var found = (await assetModels.GetByIdsAsync(modelIds, cancellationToken))
                .Select(x => x.Id)
                .ToHashSet();

            invalid = modelIds.FirstOrDefault(x => !found.Contains(x));
        }

        return invalid is null
            ? null
            : Results.BadRequest(
                new { message = $"Asset model '{invalid}' was not found." });
    }

    private static async Task<ManufacturerResponse> ToResponseAsync(
        ManufacturerEntity manufacturer,
        IAssetModelRepository assetModels,
        IMongoDatabase database,
        CancellationToken cancellationToken)
    {
        var models = await assetModels.GetByManufacturersAsync(
            [manufacturer.Id],
            cancellationToken);

        var assetCounts = await RegisteredAssetUsage.CountByAsync(database, cancellationToken, RegisteredAssetUsage.ManufacturerField);

        return ManufacturerResponse.FromEntity(manufacturer, ToModelList(models), assetCounts);
    }

    private static IReadOnlyList<MasterDataReferenceDto> ToModelList(
        IEnumerable<A360.MasterDataManagement.Domain.Entities.AssetModel> models)
    {
        return models
            .Select(x => new MasterDataReferenceDto(x.Id, x.ModelName))
            .ToList();
    }
}
