using A360.MasterDataManagement.Domain.ValueObjects;
using A360.Repository.Repositories;

namespace A360.MasterDataManagement.Api.Contracts;

// Tabs shared by Asset Type, Asset Sub Type and Asset Model.

public sealed record AssetLifecycleSettingsDto(
    int? UsefulLifeYears,
    MasterDataReferenceDto? MaintenanceType,
    string? MaintenanceFrequency,
    int? MaintenanceIntervalDays,
    bool InspectionRequired,
    string? InspectionFrequency,
    bool CalibrationRequired,
    string? CalibrationFrequency,
    int? WarrantyMonths,
    string? EndOfLifeAction)
{
    public AssetLifecycleSettings ToEntity()
    {
        return new AssetLifecycleSettings
        {
            UsefulLifeYears = UsefulLifeYears,
            MaintenanceType = AssetMasterText.ReferenceOrNull(MaintenanceType),
            MaintenanceFrequency = AssetMasterText.TrimOrNull(MaintenanceFrequency),
            MaintenanceIntervalDays = MaintenanceIntervalDays,
            InspectionRequired = InspectionRequired,
            InspectionFrequency = InspectionRequired ? AssetMasterText.TrimOrNull(InspectionFrequency) : null,
            CalibrationRequired = CalibrationRequired,
            CalibrationFrequency = CalibrationRequired ? AssetMasterText.TrimOrNull(CalibrationFrequency) : null,
            WarrantyMonths = WarrantyMonths,
            EndOfLifeAction = AssetMasterText.TrimOrNull(EndOfLifeAction)
        };
    }

    public static AssetLifecycleSettingsDto? FromEntity(AssetLifecycleSettings? entity)
    {
        return entity is null
            ? null
            : new AssetLifecycleSettingsDto(
                entity.UsefulLifeYears,
                AssetMasterText.ReferenceDtoOrNull(entity.MaintenanceType),
                entity.MaintenanceFrequency,
                entity.MaintenanceIntervalDays,
                entity.InspectionRequired,
                entity.InspectionFrequency,
                entity.CalibrationRequired,
                entity.CalibrationFrequency,
                entity.WarrantyMonths,
                entity.EndOfLifeAction);
    }
}

public sealed record AssetFinancialSettingsDto(
    string? DepreciationMethod,
    double? SalvageValuePercent,
    double? DepreciationRatePercent,
    decimal? StandardCost,
    bool Capitalize,
    decimal? CapitalizationThreshold,
    string? Currency,
    string? CostCenter,
    string? AssetGlAccount,
    string? DepreciationGlAccount,
    string? AccumulatedDepreciationGlAccount)
{
    public AssetFinancialSettings ToEntity()
    {
        return new AssetFinancialSettings
        {
            DepreciationMethod = AssetMasterText.TrimOrNull(DepreciationMethod),
            SalvageValuePercent = SalvageValuePercent,
            DepreciationRatePercent = DepreciationRatePercent,
            StandardCost = StandardCost,
            Capitalize = Capitalize,
            CapitalizationThreshold = CapitalizationThreshold,
            Currency = AssetMasterText.TrimOrNull(Currency)?.ToUpperInvariant(),
            CostCenter = AssetMasterText.TrimOrNull(CostCenter),
            AssetGlAccount = AssetMasterText.TrimOrNull(AssetGlAccount),
            DepreciationGlAccount = AssetMasterText.TrimOrNull(DepreciationGlAccount),
            AccumulatedDepreciationGlAccount = AssetMasterText.TrimOrNull(AccumulatedDepreciationGlAccount)
        };
    }

    public static AssetFinancialSettingsDto? FromEntity(AssetFinancialSettings? entity)
    {
        return entity is null
            ? null
            : new AssetFinancialSettingsDto(
                entity.DepreciationMethod,
                entity.SalvageValuePercent,
                entity.DepreciationRatePercent,
                entity.StandardCost,
                entity.Capitalize,
                entity.CapitalizationThreshold,
                entity.Currency,
                entity.CostCenter,
                entity.AssetGlAccount,
                entity.DepreciationGlAccount,
                entity.AccumulatedDepreciationGlAccount);
    }
}

public sealed record AssetDefaultSettingsDto(
    string? DefaultCondition,
    string? DefaultCriticality,
    string? DefaultAssetStatus,
    string? DefaultLifecycleStage,
    string? DefaultTaggingMethod,
    string? DefaultUom,
    MasterDataReferenceDto? DefaultManufacturer,
    bool ShowInMobile,
    bool IncludeInReports,
    bool ApprovalRequired,
    bool QrCodeRequired)
{
    public AssetDefaultSettings ToEntity()
    {
        return new AssetDefaultSettings
        {
            DefaultCondition = AssetMasterText.TrimOrNull(DefaultCondition),
            DefaultCriticality = AssetMasterText.TrimOrNull(DefaultCriticality),
            DefaultAssetStatus = AssetMasterText.TrimOrNull(DefaultAssetStatus),
            DefaultLifecycleStage = AssetMasterText.TrimOrNull(DefaultLifecycleStage),
            DefaultTaggingMethod = AssetMasterText.TrimOrNull(DefaultTaggingMethod),
            DefaultUom = AssetMasterText.TrimOrNull(DefaultUom),
            DefaultManufacturer = AssetMasterText.ReferenceOrNull(DefaultManufacturer),
            ShowInMobile = ShowInMobile,
            IncludeInReports = IncludeInReports,
            ApprovalRequired = ApprovalRequired,
            QrCodeRequired = QrCodeRequired
        };
    }

    public static AssetDefaultSettingsDto? FromEntity(AssetDefaultSettings? entity)
    {
        return entity is null
            ? null
            : new AssetDefaultSettingsDto(
                entity.DefaultCondition,
                entity.DefaultCriticality,
                entity.DefaultAssetStatus,
                entity.DefaultLifecycleStage,
                entity.DefaultTaggingMethod,
                entity.DefaultUom,
                AssetMasterText.ReferenceDtoOrNull(entity.DefaultManufacturer),
                entity.ShowInMobile,
                entity.IncludeInReports,
                entity.ApprovalRequired,
                entity.QrCodeRequired);
    }
}

/// <summary>A specification. Send its Id to keep an existing one; leave it out for a new one.</summary>
public sealed record AssetSpecificationDto(
    string? Id,
    string? Name,
    string? Unit,
    string? DataType,
    bool Required,
    List<string>? Options,
    string? Value,
    int? SortOrder)
{
    public static List<AssetSpecification> ToEntities(
        IEnumerable<AssetSpecificationDto>? specifications,
        IEnumerable<AssetSpecification>? existing = null)
    {
        var existingIds = existing?.Select(spec => spec.Id).ToHashSet() ?? [];

        return (specifications ?? [])
            .Select((spec, index) => new AssetSpecification
            {
                Id = AssetMasterText.KeepOrNewId(spec.Id, existingIds),
                Name = spec.Name!.Trim(),
                Unit = AssetMasterText.TrimOrNull(spec.Unit),
                DataType = AssetFieldTypes.Normalize(spec.DataType) ?? "Text",
                Required = spec.Required,
                Options = AssetFieldTypes.IsDropdown(spec.DataType) ? AssetMasterText.CleanOptions(spec.Options) : [],
                Value = AssetMasterText.TrimOrNull(spec.Value),
                SortOrder = spec.SortOrder ?? index
            })
            .OrderBy(spec => spec.SortOrder)
            .ToList();
    }

    public static AssetSpecificationDto FromEntity(AssetSpecification spec)
    {
        return new AssetSpecificationDto(spec.Id, spec.Name, spec.Unit, spec.DataType, spec.Required, spec.Options, spec.Value, spec.SortOrder);
    }

    public static List<AssetSpecificationDto> FromEntities(IEnumerable<AssetSpecification>? specifications)
    {
        return (specifications ?? []).OrderBy(spec => spec.SortOrder).Select(FromEntity).ToList();
    }
}

/// <summary>A custom field. Send its Id to keep an existing field; leave it out for a new one.</summary>
public sealed record AssetCustomFieldDto(
    string? Id,
    string? FieldName,
    string? FieldType,
    bool Required,
    List<string>? Options,
    string? DefaultValue,
    int? SortOrder)
{
    /// <summary>The screens' names for FieldName and FieldType.</summary>
    public string? Name { get => FieldName; init { FieldName ??= value; FromScreen = true; } }

    public string? Type { get => FieldType; init { FieldType ??= value; FromScreen = true; } }

    // The screens have no box for a dropdown's options, so they may be missing.
    internal bool FromScreen { get; private init; }

    public static List<AssetCustomField> ToEntities(
        IEnumerable<AssetCustomFieldDto>? fields,
        IEnumerable<AssetCustomField>? existing = null)
    {
        var stored = existing?.ToList() ?? [];
        var existingIds = stored.Select(field => field.Id).ToHashSet();

        return (fields ?? [])
            .Select(field =>
            {
                var known = field.FromScreen && string.IsNullOrWhiteSpace(field.Id)
                    ? ScreenText.Take(stored, field.FieldName, entry => entry.FieldName)
                    : null;

                return known is null ? field : field with
                {
                    Id = known.Id,
                    Options = field.Options ?? known.Options,
                    DefaultValue = field.DefaultValue ?? known.DefaultValue
                };
            })
            .Select((field, index) => new AssetCustomField
            {
                // Keep a known id so assets that hold values for this field still match it.
                Id = AssetMasterText.KeepOrNewId(field.Id, existingIds),
                FieldName = field.FieldName!.Trim(),
                FieldType = AssetFieldTypes.Normalize(field.FieldType)!,
                Required = field.Required,
                Options = AssetFieldTypes.IsDropdown(field.FieldType) ? AssetMasterText.CleanOptions(field.Options) : [],
                DefaultValue = AssetMasterText.TrimOrNull(field.DefaultValue),
                SortOrder = field.SortOrder ?? index
            })
            .OrderBy(field => field.SortOrder)
            .ToList();
    }

    public static AssetCustomFieldDto FromEntity(AssetCustomField field)
    {
        return new AssetCustomFieldDto(field.Id, field.FieldName, field.FieldType, field.Required, field.Options, field.DefaultValue, field.SortOrder);
    }

    public static List<AssetCustomFieldDto> FromEntities(IEnumerable<AssetCustomField>? fields)
    {
        return (fields ?? []).OrderBy(field => field.SortOrder).Select(FromEntity).ToList();
    }
}

public static class AssetFieldTypes
{
    public static readonly string[] All = ["Text", "TextArea", "Number", "Decimal", "Date", "Dropdown", "Checkbox", "Yes / No"];

    /// <summary>The canonical spelling of a known type (case ignored; "Select" means Dropdown), or null.</summary>
    public static string? Normalize(string? type)
    {
        if (string.IsNullOrWhiteSpace(type))
        {
            return null;
        }

        var trimmed = type.Trim();
        if (string.Equals(trimmed, "Select", StringComparison.OrdinalIgnoreCase))
        {
            return "Dropdown";
        }

        return All.FirstOrDefault(known => string.Equals(known, trimmed, StringComparison.OrdinalIgnoreCase));
    }

    public static bool IsDropdown(string? type) => Normalize(type) == "Dropdown";
}

internal static class AssetMasterText
{
    public static string? TrimOrNull(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>A reference with neither id nor name means "none picked".</summary>
    public static MasterDataReference? ReferenceOrNull(MasterDataReferenceDto? dto) =>
        dto is null || (string.IsNullOrWhiteSpace(dto.Id) && string.IsNullOrWhiteSpace(dto.Name)) ? null : dto.ToReference();

    public static MasterDataReferenceDto? ReferenceDtoOrNull(MasterDataReference? reference) =>
        reference is null ? null : MasterDataReferenceDto.FromReference(reference);

    public static string KeepOrNewId(string? id, HashSet<string> existingIds) =>
        !string.IsNullOrWhiteSpace(id) && existingIds.Contains(id.Trim()) ? id.Trim() : MongoObjectId.Create();

    public static List<string> CleanOptions(IEnumerable<string>? options) =>
        (options ?? [])
            .Where(option => !string.IsNullOrWhiteSpace(option))
            .Select(option => option.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
}
