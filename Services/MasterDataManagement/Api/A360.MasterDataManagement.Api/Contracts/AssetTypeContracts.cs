using A360.MasterDataManagement.Domain.Entities;
using AssetTypeEntity = A360.MasterDataManagement.Domain.Entities.AssetType;

namespace A360.MasterDataManagement.Api.Contracts;

public sealed record CreateAssetTypeRequest(
    string? AssetTypeName,
    string? Code,
    MasterDataReferenceDto? Category,
    string? AssetClass,
    string? Description,
    string? DepreciationMethod,
    int? DefaultLifetime,
    string? Status,
    string? CreatedBy,
    string? ClientId,
    string? TenantId,
    string? ImageUrl = null,
    string? Icon = null,
    AssetTypeClassificationDto? Classification = null,
    AssetLifecycleSettingsDto? Lifecycle = null,
    AssetFinancialSettingsDto? Financial = null,
    AssetDefaultSettingsDto? Defaults = null,
    List<AssetCustomFieldDto>? CustomFields = null) : AssetTypeScreenFields
{
    public AssetTypeEntity ToEntity()
    {
        var assetType = new AssetTypeEntity
        {
            AssetTypeName = AssetTypeName!.Trim(),
            Code = Code!.Trim(),
            Category = Category?.ToReference(),
            AssetClass = AssetMasterText.TrimOrNull(AssetClass),
            Description = AssetMasterText.TrimOrNull(Description),
            DepreciationMethod = AssetMasterText.TrimOrNull(DepreciationMethod),
            DefaultLifetime = DefaultLifetime,
            ImageUrl = AssetMasterText.TrimOrNull(ImageUrl),
            Icon = AssetMasterText.TrimOrNull(Icon),
            Classification = Classification?.ToEntity(),
            Lifecycle = Lifecycle?.ToEntity(),
            Financial = Financial?.ToEntity(),
            Defaults = Defaults?.ToEntity(),
            CustomFields = AssetCustomFieldDto.ToEntities(CustomFields),

            CreatedBy = CreatedBy,
            ClientId = ClientId,
            TenantId = TenantId,
            Status = string.IsNullOrWhiteSpace(Status) ? MasterDataStatuses.Active : Status,

            CreatedAt = DateTime.UtcNow,
            IsDeleted = false
        };

        Apply(assetType);

        return assetType;
    }
}

/// <summary>
/// Replaces the basic fields. The image, icon, tab sections and custom fields are replaced only when sent:
/// leaving one out (null) keeps what is stored, so an older client that does not know them cannot wipe them.
/// To clear the image or icon send an empty string; to clear the custom fields send an empty list.
/// </summary>
public sealed record UpdateAssetTypeRequest(
    string? AssetTypeName,
    string? Code,
    MasterDataReferenceDto? Category,
    string? AssetClass,
    string? Description,
    string? DepreciationMethod,
    int? DefaultLifetime,
    string? Status,
    string? UpdatedBy,
    string? ImageUrl = null,
    string? Icon = null,
    AssetTypeClassificationDto? Classification = null,
    AssetLifecycleSettingsDto? Lifecycle = null,
    AssetFinancialSettingsDto? Financial = null,
    AssetDefaultSettingsDto? Defaults = null,
    List<AssetCustomFieldDto>? CustomFields = null) : AssetTypeScreenFields
{
    public void ApplyTo(AssetTypeEntity assetType)
    {
        assetType.AssetTypeName = AssetTypeName!.Trim();
        assetType.Code = Code!.Trim();
        assetType.Category = Category?.ToReference();
        assetType.AssetClass = AssetMasterText.TrimOrNull(AssetClass);
        assetType.Description = AssetMasterText.TrimOrNull(Description);
        assetType.DepreciationMethod = AssetMasterText.TrimOrNull(DepreciationMethod);
        assetType.DefaultLifetime = DefaultLifetime;

        if (ImageUrl is not null)
        {
            assetType.ImageUrl = AssetMasterText.TrimOrNull(ImageUrl);
        }

        if (Icon is not null)
        {
            assetType.Icon = AssetMasterText.TrimOrNull(Icon);
        }

        if (Classification is not null)
        {
            assetType.Classification = Classification.ToEntity();
        }

        if (Lifecycle is not null)
        {
            assetType.Lifecycle = Lifecycle.ToEntity();
        }

        if (Financial is not null)
        {
            assetType.Financial = Financial.ToEntity();
        }

        if (Defaults is not null)
        {
            assetType.Defaults = Defaults.ToEntity();
        }

        if (CustomFields is not null)
        {
            assetType.CustomFields = AssetCustomFieldDto.ToEntities(CustomFields, assetType.CustomFields);
        }

        assetType.UpdatedBy = UpdatedBy;
        assetType.UpdatedAt = DateTime.UtcNow;

        if (!string.IsNullOrWhiteSpace(Status))
        {
            assetType.Status = Status;
        }

        Apply(assetType);
    }
}

public sealed record UpdateAssetTypeStatusRequest(
    string? Status,
    string? UpdatedBy);

public sealed record AssetTypeClassificationDto(
    MasterDataReferenceDto? SubCategory,
    string? Criticality,
    string? TrackingMethod,
    bool IsMovable,
    bool IsCriticalAsset,
    string? TagPrefix,
    string? NumberingFormat)
{
    public AssetTypeClassification ToEntity()
    {
        return new AssetTypeClassification
        {
            SubCategory = AssetMasterText.ReferenceOrNull(SubCategory),
            Criticality = AssetMasterText.TrimOrNull(Criticality),
            TrackingMethod = AssetMasterText.TrimOrNull(TrackingMethod),
            IsMovable = IsMovable,
            IsCriticalAsset = IsCriticalAsset,
            TagPrefix = AssetMasterText.TrimOrNull(TagPrefix)?.ToUpperInvariant(),
            NumberingFormat = AssetMasterText.TrimOrNull(NumberingFormat)
        };
    }

    public static AssetTypeClassificationDto? FromEntity(AssetTypeClassification? entity)
    {
        return entity is null
            ? null
            : new AssetTypeClassificationDto(
                AssetMasterText.ReferenceDtoOrNull(entity.SubCategory),
                entity.Criticality,
                entity.TrackingMethod,
                entity.IsMovable,
                entity.IsCriticalAsset,
                entity.TagPrefix,
                entity.NumberingFormat);
    }
}

public sealed record AssetTypeResponse(
    string Id,
    string AssetTypeName,
    string Code,
    MasterDataReferenceDto? Category,
    string? AssetClass,
    string? Description,
    string? DepreciationMethod,
    int? DefaultLifetime,
    string? CreatedBy,
    DateTime? CreatedAt,
    string? UpdatedBy,
    DateTime? UpdatedAt,
    string? ClientId,
    string? TenantId,
    string? Status,
    bool IsDeleted,
    string? ImageUrl,
    string? Icon,
    AssetTypeClassificationDto? Classification,
    AssetLifecycleSettingsDto? Lifecycle,
    AssetFinancialSettingsDto? Financial,
    AssetDefaultSettingsDto? Defaults,
    IReadOnlyList<AssetCustomFieldDto> CustomFields) : AssetTypeScreenFields
{
    public static AssetTypeResponse FromEntity(AssetTypeEntity assetType)
    {
        var response = new AssetTypeResponse(
            assetType.Id ?? string.Empty,
            assetType.AssetTypeName ?? string.Empty,
            assetType.Code ?? string.Empty,
            assetType.Category is null
                ? null
                : MasterDataReferenceDto.FromReference(assetType.Category),
            assetType.AssetClass,
            assetType.Description,
            assetType.DepreciationMethod,
            assetType.DefaultLifetime,
            assetType.CreatedBy,
            assetType.CreatedAt,
            assetType.UpdatedBy,
            assetType.UpdatedAt,
            assetType.ClientId,
            assetType.TenantId,
            assetType.Status,
            assetType.IsDeleted,
            assetType.ImageUrl,
            assetType.Icon,
            AssetTypeClassificationDto.FromEntity(assetType.Classification),
            AssetLifecycleSettingsDto.FromEntity(assetType.Lifecycle),
            AssetFinancialSettingsDto.FromEntity(assetType.Financial),
            AssetDefaultSettingsDto.FromEntity(assetType.Defaults),
            AssetCustomFieldDto.FromEntities(assetType.CustomFields)
        );

        response.Fill(assetType);

        return response;
    }
}

/// <summary>The cards above the Asset Type list.</summary>
public sealed record AssetTypeSummaryResponse(
    int TotalAssetTypes,
    int Active,
    int Inactive,
    int AssetClasses);
