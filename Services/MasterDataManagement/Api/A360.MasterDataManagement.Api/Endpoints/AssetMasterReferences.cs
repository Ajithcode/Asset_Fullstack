using A360.MasterDataManagement.Domain.ValueObjects;
using A360.MasterDataManagement.Repository.Repositories;
using A360.Repository.Repositories;
using MongoDB.Driver;

namespace A360.MasterDataManagement.Api.Endpoints;

/// <summary>
/// Reference checks shared by Asset Type, Asset Sub Type and Asset Model. Each checks the picked record exists and
/// copies its current name onto the reference; each returns an error result, or null when valid (or nothing picked).
/// </summary>
internal static class AssetMasterReferences
{
    /// <summary>
    /// An asset category: one of the Asset service's categories (the list Asset Registration and Asset Model use),
    /// or, for older records, one of this service's own categories.
    /// </summary>
    public static async Task<IResult?> ResolveCategoryAsync(
        MasterDataReference? reference,
        IMongoDatabase database,
        IAssetCategoryRepository mdmCategories,
        CancellationToken cancellationToken)
    {
        if (reference is null || string.IsNullOrWhiteSpace(reference.Id))
        {
            return null;
        }

        var category = await AssetCatalogLookup.FindCategoryAsync(database, reference.Id, cancellationToken);
        if (category is not null)
        {
            reference.Name = category.Name;
            return null;
        }

        var mdmCategory = MongoObjectId.IsValid(reference.Id)
            ? await mdmCategories.GetByIdAsync(reference.Id, cancellationToken)
            : null;

        if (mdmCategory is null)
        {
            return Results.BadRequest(
                new { message = $"Asset category '{reference.Id}' was not found." });
        }

        reference.Name = mdmCategory.CategoryName;
        return null;
    }

    /// <summary>A sub-category of the given category: a child category in the Asset service, or this service's own.</summary>
    public static async Task<IResult?> ResolveSubCategoryAsync(
        MasterDataReference? reference,
        MasterDataReference? category,
        IMongoDatabase database,
        IAssetSubCategoryRepository mdmSubCategories,
        CancellationToken cancellationToken)
    {
        if (reference is null || string.IsNullOrWhiteSpace(reference.Id))
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(category?.Id))
        {
            return Results.BadRequest(
                new { message = "Select a category for the sub category." });
        }

        var catalogSubCategory = await AssetCatalogLookup.FindCategoryAsync(database, reference.Id, cancellationToken);
        if (catalogSubCategory is not null)
        {
            if (catalogSubCategory.ParentId != category.Id)
            {
                return Results.BadRequest(
                    new { message = $"Sub category '{catalogSubCategory.Name}' does not belong to category '{category.Name}'." });
            }

            reference.Name = catalogSubCategory.Name;
            return null;
        }

        var mdmSubCategory = MongoObjectId.IsValid(reference.Id)
            ? await mdmSubCategories.GetByIdAsync(reference.Id, cancellationToken)
            : null;

        if (mdmSubCategory is null)
        {
            return Results.BadRequest(
                new { message = $"Sub category '{reference.Id}' was not found." });
        }

        if (mdmSubCategory.CategoryId != category.Id)
        {
            return Results.BadRequest(
                new { message = $"Sub category '{mdmSubCategory.SubCategoryName}' does not belong to category '{category.Name}'." });
        }

        reference.Name = mdmSubCategory.SubCategoryName;
        return null;
    }

    /// <summary>The maintenance type on the Lifecycle &amp; Maintenance tab and the manufacturer on the Defaults tab.</summary>
    public static async Task<IResult?> ResolveSectionsAsync(
        AssetLifecycleSettings? lifecycle,
        AssetDefaultSettings? defaults,
        IMaintenanceTypeRepository maintenanceTypes,
        IManufacturerRepository manufacturers,
        CancellationToken cancellationToken)
    {
        var maintenanceError = await MasterDataReferenceResolver.ResolveMaintenanceTypeAsync(
            lifecycle?.MaintenanceType,
            maintenanceTypes,
            cancellationToken);

        if (maintenanceError is not null)
        {
            return maintenanceError;
        }

        return await ResolveManufacturerAsync(defaults?.DefaultManufacturer, manufacturers, cancellationToken);
    }

    public static async Task<IResult?> ResolveManufacturerAsync(
        MasterDataReference? reference,
        IManufacturerRepository manufacturers,
        CancellationToken cancellationToken)
    {
        if (reference is null || string.IsNullOrWhiteSpace(reference.Id))
        {
            return null;
        }

        var manufacturer = MongoObjectId.IsValid(reference.Id)
            ? await manufacturers.GetByIdAsync(reference.Id, cancellationToken)
            : null;

        if (manufacturer is null)
        {
            return Results.BadRequest(
                new { message = $"Manufacturer '{reference.Id}' was not found." });
        }

        reference.Name = manufacturer.ManufacturerName;
        return null;
    }
}
