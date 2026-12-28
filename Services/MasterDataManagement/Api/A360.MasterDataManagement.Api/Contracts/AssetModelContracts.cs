using AssetModelEntity = A360.MasterDataManagement.Domain.Entities.AssetModel;

namespace A360.MasterDataManagement.Api.Contracts;

public sealed record CreateAssetModelRequest(
    string? ModelName,
    string? ModelCode,
    MasterDataReferenceDto? Manufacturer,
    MasterDataReferenceDto? AssetType,
    MasterDataReferenceDto? Category,
    string? Description,
    string? Lifecycle,
    string? Status,
    string? CreatedBy,
    string? ClientId,
    string? TenantId,
    MasterDataReferenceDto? SubCategory = null,
    string? ImageUrl = null,
    List<AssetSpecificationDto>? Specifications = null,
    AssetLifecycleSettingsDto? LifecycleSettings = null,
    AssetFinancialSettingsDto? Financial = null,
    AssetDefaultSettingsDto? Defaults = null) : AssetModelScreenFields
{
    public AssetModelEntity ToEntity()
    {
        var assetModel = new AssetModelEntity
        {
            ModelName = ModelName!.Trim(),
            ModelCode = ModelCode!.Trim(),
            Manufacturer = Manufacturer?.ToReference(),
            AssetType = AssetType?.ToReference(),
            Category = Category?.ToReference(),
            SubCategory = SubCategory?.ToReference(),
            Description = string.IsNullOrWhiteSpace(Description) ? null : Description.Trim(),
            Lifecycle = AssetModelLifecycle.Text(Lifecycle, LifecycleSettings),
            ImageUrl = AssetMasterText.TrimOrNull(ImageUrl),
            Specifications = AssetSpecificationDto.ToEntities(Specifications),
            LifecycleSettings = LifecycleSettings?.ToEntity(),
            Financial = Financial?.ToEntity(),
            Defaults = Defaults?.ToEntity(),

            CreatedBy = CreatedBy,
            ClientId = ClientId,
            TenantId = TenantId,
            Status = string.IsNullOrWhiteSpace(Status) ? MasterDataStatuses.Active : Status,

            CreatedAt = DateTime.UtcNow,
            IsDeleted = false
        };

        Apply(assetModel);

        return assetModel;
    }
}

public sealed record UpdateAssetModelRequest(
    string? ModelName,
    string? ModelCode,
    MasterDataReferenceDto? Manufacturer,
    MasterDataReferenceDto? AssetType,
    MasterDataReferenceDto? Category,
    string? Description,
    string? Lifecycle,
    string? Status,
    string? UpdatedBy,
    MasterDataReferenceDto? SubCategory = null,
    string? ImageUrl = null,
    List<AssetSpecificationDto>? Specifications = null,
    AssetLifecycleSettingsDto? LifecycleSettings = null,
    AssetFinancialSettingsDto? Financial = null,
    AssetDefaultSettingsDto? Defaults = null) : AssetModelScreenFields
{
    // The image, specifications and tabs are replaced only when sent (null keeps what is stored).
    public void ApplyTo(AssetModelEntity model)
    {
        model.ModelName = ModelName!.Trim();
        model.ModelCode = ModelCode!.Trim();
        model.Manufacturer = Manufacturer?.ToReference();
        model.AssetType = AssetType?.ToReference();
        model.Category = Category?.ToReference();
        model.SubCategory = SubCategory?.ToReference();
        model.Description = string.IsNullOrWhiteSpace(Description) ? null : Description.Trim();
        model.Lifecycle = AssetModelLifecycle.Text(Lifecycle, LifecycleSettings);

        if (ImageUrl is not null)
        {
            model.ImageUrl = AssetMasterText.TrimOrNull(ImageUrl);
        }

        if (Specifications is not null)
        {
            model.Specifications = AssetSpecificationDto.ToEntities(Specifications, model.Specifications);
        }

        if (LifecycleSettings is not null)
        {
            model.LifecycleSettings = LifecycleSettings.ToEntity();
        }

        if (Financial is not null)
        {
            model.Financial = Financial.ToEntity();
        }

        if (Defaults is not null)
        {
            model.Defaults = Defaults.ToEntity();
        }

        model.UpdatedBy = UpdatedBy;
        model.UpdatedAt = DateTime.UtcNow;

        if (!string.IsNullOrWhiteSpace(Status))
        {
            model.Status = Status;
        }

        Apply(model);
    }
}

public sealed record UpdateAssetModelStatusRequest(
    string? Status,
    string? UpdatedBy);

public sealed record AssetModelResponse(
    string Id,
    string ModelName,
    string ModelCode,
    MasterDataReferenceDto? Manufacturer,
    MasterDataReferenceDto? AssetType,
    MasterDataReferenceDto? Category,
    string? Description,
    string? Lifecycle,
    string? CreatedBy,
    DateTime? CreatedAt,
    string? UpdatedBy,
    DateTime? UpdatedAt,
    string? ClientId,
    string? TenantId,
    string? Status,
    bool IsDeleted,
    MasterDataReferenceDto? SubCategory,
    string? ImageUrl,
    IReadOnlyList<AssetSpecificationDto> Specifications,
    AssetLifecycleSettingsDto? LifecycleSettings,
    AssetFinancialSettingsDto? Financial,
    AssetDefaultSettingsDto? Defaults) : AssetModelScreenFields
{
    public static AssetModelResponse FromEntity(AssetModelEntity model)
    {
        var response = new AssetModelResponse(
            model.Id ?? string.Empty,
            model.ModelName ?? string.Empty,
            model.ModelCode ?? string.Empty,
            model.Manufacturer is null
                ? null
                : MasterDataReferenceDto.FromReference(model.Manufacturer),
            model.AssetType is null
                ? null
                : MasterDataReferenceDto.FromReference(model.AssetType),
            model.Category is null
                ? null
                : MasterDataReferenceDto.FromReference(model.Category),
            model.Description,
            model.Lifecycle,
            model.CreatedBy,
            model.CreatedAt,
            model.UpdatedBy,
            model.UpdatedAt,
            model.ClientId,
            model.TenantId,
            model.Status,
            model.IsDeleted,
            model.SubCategory is null
                ? null
                : MasterDataReferenceDto.FromReference(model.SubCategory),
            model.ImageUrl,
            AssetSpecificationDto.FromEntities(model.Specifications),
            AssetLifecycleSettingsDto.FromEntity(model.LifecycleSettings),
            AssetFinancialSettingsDto.FromEntity(model.Financial),
            AssetDefaultSettingsDto.FromEntity(model.Defaults)
        );

        response.Fill(model);

        return response;
    }
}

/// <summary>Duplicate: the copy's name and code; when left out they become "Copy of …" and "…-COPY" (numbered if taken).</summary>
public sealed record DuplicateAssetModelRequest(
    string? ModelName,
    string? ModelCode,
    string? CreatedBy);

/// <summary>The cards above the Asset Model list.</summary>
public sealed record AssetModelSummaryResponse(
    int TotalModels,
    int Active,
    int Inactive,
    int Manufacturers,
    int AssetTypes);

internal static class AssetModelLifecycle
{
    /// <summary>
    /// The Lifecycle (Years) column text: the useful life on the Lifecycle &amp; Maintenance tab when given,
    /// otherwise the lifecycle sent on Basic Information.
    /// </summary>
    public static string? Text(string? lifecycle, AssetLifecycleSettingsDto? settings) =>
        settings?.UsefulLifeYears is { } years ? years.ToString() : AssetMasterText.TrimOrNull(lifecycle);
}
