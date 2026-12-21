using MongoDB.Bson.Serialization.Attributes;

namespace A360.MasterDataManagement.Domain.ValueObjects;

// Form tabs shared by the asset masters (Asset Type, Asset Sub Type, Asset Model): each keeps its own copy.

/// <summary>Lifecycle &amp; Maintenance tab.</summary>
public class AssetLifecycleSettings
{
    // Useful life in years (Asset Sub Type / Asset Model; Asset Type keeps it as default_lifetime).
    [BsonElement("useful_life_years")]
    public int? UsefulLifeYears { get; set; }

    // Points at a maintenance type in this service.
    [BsonElement("maintenance_type")]
    public MasterDataReference? MaintenanceType { get; set; }

    // e.g. Weekly, Monthly, Quarterly, Half-Yearly, Yearly.
    [BsonElement("maintenance_frequency")]
    public string? MaintenanceFrequency { get; set; }

    [BsonElement("maintenance_interval_days")]
    public int? MaintenanceIntervalDays { get; set; }

    [BsonElement("inspection_required")]
    public bool InspectionRequired { get; set; }

    [BsonElement("inspection_frequency")]
    public string? InspectionFrequency { get; set; }

    [BsonElement("calibration_required")]
    public bool CalibrationRequired { get; set; }

    [BsonElement("calibration_frequency")]
    public string? CalibrationFrequency { get; set; }

    [BsonElement("warranty_months")]
    public int? WarrantyMonths { get; set; }

    // e.g. Dispose, Replace, Refurbish, Sell.
    [BsonElement("end_of_life_action")]
    public string? EndOfLifeAction { get; set; }
}

/// <summary>Financial tab.</summary>
public class AssetFinancialSettings
{
    // Asset Sub Type / Asset Model; Asset Type keeps it as depreciation_method.
    [BsonElement("depreciation_method")]
    public string? DepreciationMethod { get; set; }

    // Salvage (residual) value as a percentage of cost, 0-100.
    [BsonElement("salvage_value_percent")]
    public double? SalvageValuePercent { get; set; }

    // Annual depreciation rate in percent, 0-100 (for declining balance methods).
    [BsonElement("depreciation_rate_percent")]
    public double? DepreciationRatePercent { get; set; }

    // Typical purchase cost of one asset (Asset Model).
    [BsonElement("standard_cost")]
    public decimal? StandardCost { get; set; }

    [BsonElement("capitalize")]
    public bool Capitalize { get; set; }

    [BsonElement("capitalization_threshold")]
    public decimal? CapitalizationThreshold { get; set; }

    [BsonElement("currency")]
    public string? Currency { get; set; }

    [BsonElement("cost_center")]
    public string? CostCenter { get; set; }

    [BsonElement("asset_gl_account")]
    public string? AssetGlAccount { get; set; }

    [BsonElement("depreciation_gl_account")]
    public string? DepreciationGlAccount { get; set; }

    [BsonElement("accumulated_depreciation_gl_account")]
    public string? AccumulatedDepreciationGlAccount { get; set; }
}

/// <summary>Defaults tab: values pre-filled on assets registered with this master.</summary>
public class AssetDefaultSettings
{
    [BsonElement("default_condition")]
    public string? DefaultCondition { get; set; }

    [BsonElement("default_criticality")]
    public string? DefaultCriticality { get; set; }

    [BsonElement("default_asset_status")]
    public string? DefaultAssetStatus { get; set; }

    [BsonElement("default_lifecycle_stage")]
    public string? DefaultLifecycleStage { get; set; }

    // e.g. Barcode, QR Code, RFID, NFC.
    [BsonElement("default_tagging_method")]
    public string? DefaultTaggingMethod { get; set; }

    [BsonElement("default_uom")]
    public string? DefaultUom { get; set; }

    [BsonElement("default_manufacturer")]
    public MasterDataReference? DefaultManufacturer { get; set; }

    [BsonElement("show_in_mobile")]
    public bool ShowInMobile { get; set; }

    [BsonElement("include_in_reports")]
    public bool IncludeInReports { get; set; }

    [BsonElement("approval_required")]
    public bool ApprovalRequired { get; set; }

    [BsonElement("qr_code_required")]
    public bool QrCodeRequired { get; set; }
}

/// <summary>Specifications tab: a technical attribute, e.g. Power Rating in kVA.</summary>
public class AssetSpecification
{
    [BsonElement("id")]
    public string Id { get; set; } = string.Empty;

    [BsonElement("name")]
    public string Name { get; set; } = string.Empty;

    [BsonElement("unit")]
    public string? Unit { get; set; }

    // Text, Number, Decimal, Date, Dropdown, Checkbox.
    [BsonElement("data_type")]
    public string? DataType { get; set; }

    [BsonElement("required")]
    public bool Required { get; set; }

    [BsonElement("options")]
    public List<string> Options { get; set; } = [];

    // The value (Asset Model) or the value pre-filled on assets (Asset Sub Type).
    [BsonElement("value")]
    public string? Value { get; set; }

    [BsonElement("sort_order")]
    public int SortOrder { get; set; }
}

/// <summary>Custom Fields tab: an extra field asked for on assets.</summary>
public class AssetCustomField
{
    [BsonElement("id")]
    public string Id { get; set; } = string.Empty;

    [BsonElement("field_name")]
    public string FieldName { get; set; } = string.Empty;

    // Text, TextArea, Number, Decimal, Date, Dropdown, Checkbox.
    [BsonElement("field_type")]
    public string FieldType { get; set; } = string.Empty;

    [BsonElement("required")]
    public bool Required { get; set; }

    // Choices for a Dropdown field.
    [BsonElement("options")]
    public List<string> Options { get; set; } = [];

    [BsonElement("default_value")]
    public string? DefaultValue { get; set; }

    [BsonElement("sort_order")]
    public int SortOrder { get; set; }
}
