using A360.Asset.Domain.Entities;
using A360.Security;

namespace A360.Asset.Api.Contracts;

public sealed record CreateAssetCategoryTypeRequest(
    string? CategoryId,
    string? TypeName,
    string? TypeCode,
    string? Description,
    string? Status,
    string? CreatedBy,
    string? ClientId,
    string? TenantId,
    string? ImageUrl = null)
{
    public AssetCategoryType ToEntity(CurrentUser? currentUser)
    {
        return new AssetCategoryType
        {
            CategoryId = CategoryId!.Trim(),
            TypeName = TypeName!.Trim(),
            TypeCode = TypeCode!.Trim(),
            Description = ContractText.TrimOrNull(Description),
            Status = ActiveInactiveStatuses.Normalize(Status),
            ImageUrl = ContractText.TrimOrNull(ImageUrl),
            CreatedBy = ContractText.FirstNonEmpty(CreatedBy, currentUser?.UserName),
            CreatedAt = DateTime.UtcNow,
            ClientId = ContractText.FirstNonEmpty(ClientId, currentUser?.ClientId),
            TenantId = ContractText.FirstNonEmpty(TenantId, currentUser?.TenantId),
            IsDeleted = false
        };
    }
}

public sealed record UpdateAssetCategoryTypeRequest(
    string? CategoryId,
    string? TypeName,
    string? TypeCode,
    string? Description,
    string? Status,
    string? ImageUrl)
{
    public void ApplyTo(AssetCategoryType type, CurrentUser? currentUser)
    {
        type.CategoryId = CategoryId!.Trim();
        type.TypeName = TypeName!.Trim();
        type.TypeCode = TypeCode!.Trim();
        type.Description = ContractText.TrimOrNull(Description);
        type.Status = ActiveInactiveStatuses.Normalize(Status);
        type.ImageUrl = ContractText.TrimOrNull(ImageUrl);
        type.UpdatedBy = currentUser?.UserName;
        type.UpdatedAt = DateTime.UtcNow;
    }
}

public sealed record AssetCategoryTypeResponse(
    string Id,
    string CategoryId,
    string? CategoryName,
    string TypeName,
    string TypeCode,
    string? Description,
    string? Status,
    string? ImageUrl,
    long ModelCount,
    string? CreatedBy,
    DateTime? CreatedAt,
    string? UpdatedBy,
    DateTime? UpdatedAt,
    string? ClientId,
    string? TenantId,
    long AssetCount = 0)
{
    /// <param name="assetCount">Registered assets of this type.</param>
    public static AssetCategoryTypeResponse FromEntity(AssetCategoryType type, string? categoryName, long modelCount, long assetCount = 0)
    {
        return new AssetCategoryTypeResponse(
            type.Id,
            type.CategoryId,
            categoryName,
            type.TypeName,
            type.TypeCode,
            type.Description,
            type.Status,
            type.ImageUrl,
            modelCount,
            type.CreatedBy,
            type.CreatedAt,
            type.UpdatedBy,
            type.UpdatedAt,
            type.ClientId,
            type.TenantId,
            assetCount);
    }
}

public sealed record AssetModelSpecDto(string? Label, string? Value);

public sealed record AssetModelMeterDto(string? Name, string? Unit);

/// <summary>Used for both create and update; models have no image.</summary>
public sealed record SaveAssetModelRequest(
    string? AssetTypeId,
    string? ModelName,
    string? ModelCode,
    string? ManufacturerId,
    string? ManufacturerName,
    string? Status,
    string? CreatedBy,
    string? ClientId,
    string? TenantId,
    List<AssetModelSpecDto>? Specs = null,
    int? WarrantyMonths = null,
    int? UsefulLifeYears = null,
    DateTime? EndOfSupport = null,
    string? ComponentTemplate = null,
    string? MaintenanceTemplate = null,
    string? InspectionTemplate = null,
    List<AssetModelMeterDto>? Meters = null,
    List<string>? Sensors = null)
{
    public AssetModel ToEntity(CurrentUser? currentUser)
    {
        var model = new AssetModel
        {
            CreatedBy = ContractText.FirstNonEmpty(CreatedBy, currentUser?.UserName),
            CreatedAt = DateTime.UtcNow,
            ClientId = ContractText.FirstNonEmpty(ClientId, currentUser?.ClientId),
            TenantId = ContractText.FirstNonEmpty(TenantId, currentUser?.TenantId),
            IsDeleted = false
        };

        CopyFieldsTo(model);
        return model;
    }

    public void ApplyTo(AssetModel model, CurrentUser? currentUser)
    {
        CopyFieldsTo(model);
        model.UpdatedBy = currentUser?.UserName;
        model.UpdatedAt = DateTime.UtcNow;
    }

    private void CopyFieldsTo(AssetModel model)
    {
        model.AssetTypeId = AssetTypeId!.Trim();
        model.ModelName = ModelName!.Trim();
        model.ModelCode = ModelCode!.Trim();
        model.ManufacturerId = ContractText.TrimOrNull(ManufacturerId);
        model.ManufacturerName = ManufacturerName!.Trim();
        model.Status = ActiveInactiveStatuses.Normalize(Status);
        // Rows left without a label / name are blank form rows and are dropped.
        model.Specs = (Specs ?? [])
            .Where(spec => !string.IsNullOrWhiteSpace(spec?.Label))
            .Select(spec => new AssetModelSpec { Label = spec.Label!.Trim(), Value = ContractText.TrimOrNull(spec.Value) })
            .ToList();
        model.WarrantyMonths = WarrantyMonths;
        model.UsefulLifeYears = UsefulLifeYears;
        model.EndOfSupport = ContractText.DateOnly(EndOfSupport);
        model.ComponentTemplate = ContractText.TrimOrNull(ComponentTemplate);
        model.MaintenanceTemplate = ContractText.TrimOrNull(MaintenanceTemplate);
        model.InspectionTemplate = ContractText.TrimOrNull(InspectionTemplate);
        model.Meters = (Meters ?? [])
            .Where(meter => !string.IsNullOrWhiteSpace(meter?.Name))
            .Select(meter => new AssetModelMeter { Name = meter.Name!.Trim(), Unit = ContractText.TrimOrNull(meter.Unit) })
            .ToList();
        model.Sensors = ContractText.CleanList(Sensors, StringComparer.OrdinalIgnoreCase);
    }
}

public sealed record AssetModelResponse(
    string Id,
    string AssetTypeId,
    string? AssetTypeName,
    string ModelName,
    string ModelCode,
    string? ManufacturerId,
    string ManufacturerName,
    string? Status,
    string? CreatedBy,
    DateTime? CreatedAt,
    string? UpdatedBy,
    DateTime? UpdatedAt,
    string? ClientId,
    string? TenantId,
    List<AssetModelSpecDto> Specs,
    int? WarrantyMonths,
    int? UsefulLifeYears,
    DateTime? EndOfSupport,
    string? ComponentTemplate,
    string? MaintenanceTemplate,
    string? InspectionTemplate,
    List<AssetModelMeterDto> Meters,
    List<string> Sensors,
    long AssetCount)
{
    /// <param name="assetCount">Registered assets of this model.</param>
    public static AssetModelResponse FromEntity(AssetModel model, string? assetTypeName, long assetCount = 0)
    {
        return new AssetModelResponse(
            model.Id,
            model.AssetTypeId,
            assetTypeName,
            model.ModelName,
            model.ModelCode,
            model.ManufacturerId,
            model.ManufacturerName,
            model.Status,
            model.CreatedBy,
            model.CreatedAt,
            model.UpdatedBy,
            model.UpdatedAt,
            model.ClientId,
            model.TenantId,
            model.Specs.Select(spec => new AssetModelSpecDto(spec.Label, spec.Value)).ToList(),
            model.WarrantyMonths,
            model.UsefulLifeYears,
            model.EndOfSupport,
            model.ComponentTemplate,
            model.MaintenanceTemplate,
            model.InspectionTemplate,
            model.Meters.Select(meter => new AssetModelMeterDto(meter.Name, meter.Unit)).ToList(),
            model.Sensors,
            assetCount);
    }

    /// <summary>Assets name their model by name or code; both are counted.</summary>
    public static long CountAssets(AssetModel model, IReadOnlyDictionary<string, long> assetCountsByModel)
    {
        var count = assetCountsByModel.GetValueOrDefault(model.ModelName);
        if (!string.Equals(model.ModelCode, model.ModelName, StringComparison.OrdinalIgnoreCase))
        {
            count += assetCountsByModel.GetValueOrDefault(model.ModelCode);
        }

        return count;
    }
}
