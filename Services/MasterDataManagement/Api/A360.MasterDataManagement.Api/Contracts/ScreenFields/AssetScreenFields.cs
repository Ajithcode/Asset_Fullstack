using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using A360.MasterDataManagement.Api.Validation;
using A360.MasterDataManagement.Domain.Entities;
using A360.MasterDataManagement.Domain.ValueObjects;

namespace A360.MasterDataManagement.Api.Contracts;

/// <summary>Asset Type screen.</summary>
public abstract record AssetTypeScreenFields : ScreenFields
{
    public string? Image { get => Get<string?>(); set => Set(value); }

    public List<string>? Subcategories { get => Get<List<string>?>(); set => Set(value); }

    public string? TaggingFormat { get => Get<string?>(); set => Set(value); }

    public string? MaintenanceType { get => Get<string?>(); set => Set(value); }

    public string? MaintenancePlan { get => Get<string?>(); set => Set(value); }

    public int? WarrantyMonths { get => Get<int?>(); set => Set(value); }

    public string? ServiceProvider { get => Get<string?>(); set => Set(value); }

    public int? UsefulLifeMonths { get => Get<int?>(); set => Set(value); }

    public double? ResidualPercent { get => Get<double?>(); set => Set(value); }

    public string? CostCenter { get => Get<string?>(); set => Set(value); }

    public string? Currency { get => Get<string?>(); set => Set(value); }

    public decimal? CapitalizationThreshold { get => Get<decimal?>(); set => Set(value); }

    public string? ProcurementType { get => Get<string?>(); set => Set(value); }

    public string? DefaultCondition { get => Get<string?>(); set => Set(value); }

    public string? TrackingMethod { get => Get<string?>(); set => Set(value); }

    public bool? SerialRequired { get => Get<bool?>(); set => Set(value); }

    public bool? Assignable { get => Get<bool?>(); set => Set(value); }

    public bool? InspectionRequired { get => Get<bool?>(); set => Set(value); }

    public bool? AllowTransfers { get => Get<bool?>(); set => Set(value); }

    public bool? IotTracking { get => Get<bool?>(); set => Set(value); }

    public bool? DisposalApproval { get => Get<bool?>(); set => Set(value); }

    protected override void Check(Dictionary<string, string[]> errors)
    {
        AssetMasterSectionValidation.Image(errors, nameof(Image), Image);
        Texts(errors, nameof(Subcategories), Subcategories, "sub-categories");
        Text(errors, nameof(TaggingFormat), TaggingFormat, "Tagging format", 100);
        Text(errors, nameof(MaintenancePlan), MaintenancePlan, "Maintenance plan");
        Text(errors, nameof(ServiceProvider), ServiceProvider, "Service provider");
        Text(errors, nameof(CostCenter), CostCenter, "Cost center");
        NotNegative(errors, nameof(WarrantyMonths), WarrantyMonths, "Warranty");
        NotNegative(errors, nameof(UsefulLifeMonths), UsefulLifeMonths, "Useful life");
        NotNegative(errors, nameof(CapitalizationThreshold), (double?)CapitalizationThreshold, "Capitalization threshold");
        Percent(errors, nameof(ResidualPercent), ResidualPercent, "Residual value");
        InventoryValidation.Currency(errors, nameof(Currency), Currency);
    }

    internal void Apply(AssetType e)
    {
        if (Has(nameof(Image)))
        {
            e.ImageUrl = AssetMasterText.TrimOrNull(Image);
        }

        if (Has(nameof(Subcategories)))
        {
            e.Subcategories = AssetMasterText.CleanOptions(Subcategories);
        }

        if (Has(nameof(TaggingFormat)))
        {
            e.TaggingFormat = AssetMasterText.TrimOrNull(TaggingFormat);
        }

        if (Has(nameof(MaintenanceType)))
        {
            (e.Lifecycle ??= new()).MaintenanceType = ScreenText.Named(MaintenanceType, e.Lifecycle.MaintenanceType);
        }

        if (Has(nameof(MaintenancePlan)))
        {
            e.MaintenancePlan = AssetMasterText.TrimOrNull(MaintenancePlan);
        }

        if (Has(nameof(WarrantyMonths)))
        {
            (e.Lifecycle ??= new()).WarrantyMonths = WarrantyMonths;
        }

        if (Has(nameof(InspectionRequired)))
        {
            (e.Lifecycle ??= new()).InspectionRequired = InspectionRequired ?? false;
        }

        if (Has(nameof(ServiceProvider)))
        {
            e.ServiceProvider = AssetMasterText.TrimOrNull(ServiceProvider);
        }

        if (Has(nameof(UsefulLifeMonths)))
        {
            e.UsefulLifeMonths = UsefulLifeMonths;
        }

        if (Has(nameof(ResidualPercent)))
        {
            (e.Financial ??= new()).SalvageValuePercent = ResidualPercent;
        }

        if (Has(nameof(CostCenter)))
        {
            (e.Financial ??= new()).CostCenter = AssetMasterText.TrimOrNull(CostCenter);
        }

        if (Has(nameof(Currency)))
        {
            (e.Financial ??= new()).Currency = AssetMasterText.TrimOrNull(Currency);
        }

        if (Has(nameof(CapitalizationThreshold)))
        {
            (e.Financial ??= new()).CapitalizationThreshold = CapitalizationThreshold;
        }

        if (Has(nameof(ProcurementType)))
        {
            e.ProcurementType = AssetMasterText.TrimOrNull(ProcurementType);
        }

        if (Has(nameof(DefaultCondition)))
        {
            (e.Defaults ??= new()).DefaultCondition = AssetMasterText.TrimOrNull(DefaultCondition);
        }

        if (Has(nameof(TrackingMethod)))
        {
            (e.Classification ??= new()).TrackingMethod = AssetMasterText.TrimOrNull(TrackingMethod);
        }

        if (Has(nameof(SerialRequired)))
        {
            e.SerialRequired = SerialRequired ?? false;
        }

        if (Has(nameof(Assignable)))
        {
            e.Assignable = Assignable ?? false;
        }

        if (Has(nameof(AllowTransfers)))
        {
            e.AllowTransfers = AllowTransfers ?? false;
        }

        if (Has(nameof(IotTracking)))
        {
            e.IotTracking = IotTracking ?? false;
        }

        if (Has(nameof(DisposalApproval)))
        {
            e.DisposalApproval = DisposalApproval ?? false;
        }
    }

    internal void Fill(AssetType e)
    {
        Image = e.ImageUrl;
        Subcategories = e.Subcategories ?? [];
        TaggingFormat = e.TaggingFormat;
        MaintenanceType = e.Lifecycle?.MaintenanceType?.Name;
        MaintenancePlan = e.MaintenancePlan;
        WarrantyMonths = e.Lifecycle?.WarrantyMonths;
        InspectionRequired = e.Lifecycle?.InspectionRequired ?? false;
        ServiceProvider = e.ServiceProvider;
        UsefulLifeMonths = e.UsefulLifeMonths;
        ResidualPercent = e.Financial?.SalvageValuePercent;
        CostCenter = e.Financial?.CostCenter;
        Currency = e.Financial?.Currency;
        CapitalizationThreshold = e.Financial?.CapitalizationThreshold;
        ProcurementType = e.ProcurementType;
        DefaultCondition = e.Defaults?.DefaultCondition;
        TrackingMethod = e.Classification?.TrackingMethod;
        SerialRequired = e.SerialRequired;
        Assignable = e.Assignable;
        AllowTransfers = e.AllowTransfers;
        IotTracking = e.IotTracking;
        DisposalApproval = e.DisposalApproval;
    }
}

/// <summary>A specification on the Asset Model screen; the name and value of an AssetSpecification.</summary>
public sealed record AssetModelSpecDto(string? Label, string? Value);

/// <summary>Asset Model screen.</summary>
public abstract record AssetModelScreenFields : ScreenFields
{
    public string? Image { get => Get<string?>(); set => Set(value); }

    public List<AssetModelSpecDto>? Specs { get => Get<List<AssetModelSpecDto>?>(); set => Set(value); }

    public int? LifecycleYears { get => Get<int?>(); set => Set(value); }

    public int? WarrantyMonths { get => Get<int?>(); set => Set(value); }

    public string? PmFrequency { get => Get<string?>(); set => Set(value); }

    public string? MaintenanceStrategy { get => Get<string?>(); set => Set(value); }

    public string? Criticality { get => Get<string?>(); set => Set(value); }

    public bool? CalibrationRequired { get => Get<bool?>(); set => Set(value); }

    public string? CostCenter { get => Get<string?>(); set => Set(value); }

    public string? Currency { get => Get<string?>(); set => Set(value); }

    public decimal? PurchasePrice { get => Get<decimal?>(); set => Set(value); }

    public bool? IncludeInDepreciation { get => Get<bool?>(); set => Set(value); }

    public string? DepreciationMethod { get => Get<string?>(); set => Set(value); }

    public double? SalvagePercent { get => Get<double?>(); set => Set(value); }

    public string? ProcurementType { get => Get<string?>(); set => Set(value); }

    public List<string>? Subcategories { get => Get<List<string>?>(); set => Set(value); }

    public string? TaggingFormat { get => Get<string?>(); set => Set(value); }

    public string? TrackingMethod { get => Get<string?>(); set => Set(value); }

    public string? DefaultCondition { get => Get<string?>(); set => Set(value); }

    public bool? SerialRequired { get => Get<bool?>(); set => Set(value); }

    public bool? Assignable { get => Get<bool?>(); set => Set(value); }

    protected override void Check(Dictionary<string, string[]> errors)
    {
        AssetMasterSectionValidation.Image(errors, nameof(Image), Image);
        Texts(errors, nameof(Subcategories), Subcategories, "sub-categories");
        Text(errors, nameof(TaggingFormat), TaggingFormat, "Tagging format", 100);
        Text(errors, nameof(CostCenter), CostCenter, "Cost center");
        AssetMasterSectionValidation.Range(errors, nameof(LifecycleYears), LifecycleYears, 0, 100, "Lifecycle (years)");
        NotNegative(errors, nameof(WarrantyMonths), WarrantyMonths, "Warranty");
        NotNegative(errors, nameof(PurchasePrice), (double?)PurchasePrice, "Purchase price");
        Percent(errors, nameof(SalvagePercent), SalvagePercent, "Salvage value");
        InventoryValidation.Currency(errors, nameof(Currency), Currency);

        if (Specs?.Count > 100)
        {
            errors[nameof(Specs)] = ["At most 100 specifications are allowed"];
        }
    }

    internal void Apply(AssetModel e)
    {
        if (Has(nameof(Image)))
        {
            e.ImageUrl = AssetMasterText.TrimOrNull(Image);
        }

        if (Has(nameof(Specs)))
        {
            e.Specifications = ToSpecifications(e.Specifications);
        }

        if (Has(nameof(LifecycleYears)))
        {
            (e.LifecycleSettings ??= new()).UsefulLifeYears = LifecycleYears;
            e.Lifecycle = LifecycleYears?.ToString();
        }

        if (Has(nameof(WarrantyMonths)))
        {
            (e.LifecycleSettings ??= new()).WarrantyMonths = WarrantyMonths;
        }

        if (Has(nameof(PmFrequency)))
        {
            (e.LifecycleSettings ??= new()).MaintenanceFrequency = AssetMasterText.TrimOrNull(PmFrequency);
        }

        if (Has(nameof(CalibrationRequired)))
        {
            (e.LifecycleSettings ??= new()).CalibrationRequired = CalibrationRequired ?? false;
        }

        if (Has(nameof(MaintenanceStrategy)))
        {
            e.MaintenanceStrategy = AssetMasterText.TrimOrNull(MaintenanceStrategy);
        }

        if (Has(nameof(Criticality)))
        {
            (e.Defaults ??= new()).DefaultCriticality = AssetMasterText.TrimOrNull(Criticality);
        }

        if (Has(nameof(DefaultCondition)))
        {
            (e.Defaults ??= new()).DefaultCondition = AssetMasterText.TrimOrNull(DefaultCondition);
        }

        if (Has(nameof(CostCenter)))
        {
            (e.Financial ??= new()).CostCenter = AssetMasterText.TrimOrNull(CostCenter);
        }

        if (Has(nameof(Currency)))
        {
            (e.Financial ??= new()).Currency = AssetMasterText.TrimOrNull(Currency);
        }

        if (Has(nameof(PurchasePrice)))
        {
            (e.Financial ??= new()).StandardCost = PurchasePrice;
        }

        if (Has(nameof(IncludeInDepreciation)))
        {
            (e.Financial ??= new()).Capitalize = IncludeInDepreciation ?? false;
        }

        if (Has(nameof(DepreciationMethod)))
        {
            (e.Financial ??= new()).DepreciationMethod = AssetMasterText.TrimOrNull(DepreciationMethod);
        }

        if (Has(nameof(SalvagePercent)))
        {
            (e.Financial ??= new()).SalvageValuePercent = SalvagePercent;
        }

        if (Has(nameof(ProcurementType)))
        {
            e.ProcurementType = AssetMasterText.TrimOrNull(ProcurementType);
        }

        if (Has(nameof(Subcategories)))
        {
            e.Subcategories = AssetMasterText.CleanOptions(Subcategories);
        }

        if (Has(nameof(TaggingFormat)))
        {
            e.TaggingFormat = AssetMasterText.TrimOrNull(TaggingFormat);
        }

        if (Has(nameof(TrackingMethod)))
        {
            e.TrackingMethod = AssetMasterText.TrimOrNull(TrackingMethod);
        }

        if (Has(nameof(SerialRequired)))
        {
            e.SerialRequired = SerialRequired ?? false;
        }

        if (Has(nameof(Assignable)))
        {
            e.Assignable = Assignable ?? false;
        }
    }

    internal void Fill(AssetModel e)
    {
        Image = e.ImageUrl;
        Specs = (e.Specifications ?? []).OrderBy(spec => spec.SortOrder).Select(spec => new AssetModelSpecDto(spec.Name, spec.Value)).ToList();
        LifecycleYears = e.LifecycleSettings?.UsefulLifeYears ?? (int.TryParse(e.Lifecycle, out var years) ? years : null);
        WarrantyMonths = e.LifecycleSettings?.WarrantyMonths;
        PmFrequency = e.LifecycleSettings?.MaintenanceFrequency;
        CalibrationRequired = e.LifecycleSettings?.CalibrationRequired ?? false;
        MaintenanceStrategy = e.MaintenanceStrategy;
        Criticality = e.Defaults?.DefaultCriticality;
        DefaultCondition = e.Defaults?.DefaultCondition;
        CostCenter = e.Financial?.CostCenter;
        Currency = e.Financial?.Currency;
        PurchasePrice = e.Financial?.StandardCost;
        IncludeInDepreciation = e.Financial?.Capitalize ?? false;
        DepreciationMethod = e.Financial?.DepreciationMethod;
        SalvagePercent = e.Financial?.SalvageValuePercent;
        ProcurementType = e.ProcurementType;
        Subcategories = e.Subcategories ?? [];
        TaggingFormat = e.TaggingFormat;
        TrackingMethod = e.TrackingMethod;
        SerialRequired = e.SerialRequired;
        Assignable = e.Assignable;
    }

    // A specification that is still there keeps its unit, type and options, which the screen does not show.
    private List<AssetSpecification> ToSpecifications(List<AssetSpecification>? stored)
    {
        var left = (stored ?? []).ToList();

        return (Specs ?? [])
            .Where(spec => !string.IsNullOrWhiteSpace(spec?.Label))
            .Select((spec, index) =>
            {
                var known = ScreenText.Take(left, spec.Label, item => item.Name);

                return new AssetSpecification
                {
                    Id = known?.Id ?? AssetMasterText.KeepOrNewId(null, []),
                    Name = spec.Label!.Trim(),
                    Value = AssetMasterText.TrimOrNull(spec.Value),
                    Unit = known?.Unit,
                    DataType = known?.DataType,
                    Required = known?.Required ?? false,
                    Options = known?.Options ?? [],
                    SortOrder = index
                };
            })
            .ToList();
    }
}

/// <summary>
/// Asset Sub Type screen. It sends everything outside Basic Information as one JSON text. Values that have a
/// place in the record (image, tagging format, lifecycle, specifications, ...) are stored there; the rest is
/// kept as JSON. Reading puts the two back together, so records made without the screen open in it as well.
/// </summary>
public abstract record AssetSubTypeScreenFields : ScreenFields
{
    public string? SettingsJson { get => Get<string?>(); set => Set(value); }

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private sealed record Spec(string? Name, string? Unit, bool? Required);

    protected override void Check(Dictionary<string, string[]> errors)
    {
        if (string.IsNullOrWhiteSpace(SettingsJson))
        {
            return;
        }

        // The tagging format is inside the settings, and the screen allows it to be empty.
        errors.Remove("TaggingFormat");

        if (Parse(SettingsJson) is not { } settings)
        {
            errors[nameof(SettingsJson)] = ["Settings must be a JSON object"];
            return;
        }

        AssetMasterSectionValidation.Image(errors, "Image", Peek<string>(settings, "image"));
        AssetMasterSectionValidation.Icon(errors, Peek<string>(settings, "icon"));
        Text(errors, "TaggingFormat", Peek<string>(settings, "taggingFormat"), "Tagging format", 100);
        NotNegative(errors, "WarrantyMonths", Peek<int?>(settings, "warrantyMonths"), "Warranty");
        AssetMasterSectionValidation.Range(errors, "LifecycleYears", Peek<int?>(settings, "lifecycleYears"), 0, 100, "Lifecycle (years)");

        if (Peek<List<Spec>>(settings, "specifications")?.Any(spec => string.IsNullOrWhiteSpace(spec?.Name)) == true)
        {
            errors["Specifications"] = ["Every specification needs a name"];
        }

        AssetMasterSectionValidation.CustomFields(errors, Peek<List<AssetCustomFieldDto>>(settings, "customFields"));
    }

    internal void Apply(AssetSubType e)
    {
        if (!Has(nameof(SettingsJson)) || Parse(SettingsJson) is not { } settings)
        {
            return;
        }

        if (Take<string>(settings, "image", out var image))
        {
            e.ImageUrl = AssetMasterText.TrimOrNull(image);
        }

        if (Take<string>(settings, "icon", out var icon))
        {
            e.Icon = AssetMasterText.TrimOrNull(icon);
        }

        if (Take<string>(settings, "taggingFormat", out var format))
        {
            e.TaggingFormat = format?.Trim() ?? string.Empty;
        }

        if (Take<string>(settings, "subcategory", out var subcategory))
        {
            e.SubCategory = ScreenText.Named(subcategory, e.SubCategory);
        }

        if (Take<int?>(settings, "lifecycleYears", out var years))
        {
            (e.Lifecycle ??= new()).UsefulLifeYears = years;
        }

        if (Take<string>(settings, "maintenanceType", out var maintenanceType))
        {
            (e.Lifecycle ??= new()).MaintenanceType = ScreenText.Named(maintenanceType, e.Lifecycle.MaintenanceType);
        }

        if (Take<int?>(settings, "maintenanceFrequencyDays", out var days))
        {
            (e.Lifecycle ??= new()).MaintenanceIntervalDays = days;
        }

        if (Take<int?>(settings, "warrantyMonths", out var months))
        {
            (e.Lifecycle ??= new()).WarrantyMonths = months;
        }

        if (Take<bool?>(settings, "inspectionRequired", out var inspection))
        {
            (e.Lifecycle ??= new()).InspectionRequired = inspection ?? false;
        }

        if (Take<string>(settings, "defaultCondition", out var condition))
        {
            (e.Defaults ??= new()).DefaultCondition = AssetMasterText.TrimOrNull(condition);
        }

        if (Take<List<Spec>>(settings, "specifications", out var specs))
        {
            e.Specifications = ToSpecifications(specs, e.Specifications);
        }

        if (Take<List<AssetCustomFieldDto>>(settings, "customFields", out var fields))
        {
            e.CustomFields = AssetCustomFieldDto.ToEntities(fields, e.CustomFields);
        }

        e.SettingsJson = settings.Count == 0 ? null : settings.ToJsonString();
    }

    internal void Fill(AssetSubType e)
    {
        var settings = Parse(e.SettingsJson) ?? new JsonObject();

        // A value the record does not have is left out, so the screen shows its own default for it.
        void Put(string name, object? value)
        {
            if (value is not null)
            {
                settings[name] = JsonSerializer.SerializeToNode(value, value.GetType(), Web);
            }
        }

        settings["image"] = e.ImageUrl;
        Put("icon", e.Icon);
        Put("taggingFormat", e.TaggingFormat ?? string.Empty);
        Put("subcategory", e.SubCategory?.Name);
        Put("lifecycleYears", e.Lifecycle?.UsefulLifeYears);
        Put("maintenanceType", e.Lifecycle?.MaintenanceType?.Name);
        Put("maintenanceFrequencyDays", e.Lifecycle?.MaintenanceIntervalDays);
        Put("warrantyMonths", e.Lifecycle?.WarrantyMonths);
        Put("inspectionRequired", e.Lifecycle?.InspectionRequired);
        Put("defaultCondition", e.Defaults?.DefaultCondition);
        Put("specifications", (e.Specifications ?? []).OrderBy(spec => spec.SortOrder).Select(spec => new Spec(spec.Name, spec.Unit ?? string.Empty, spec.Required)).ToList());
        Put("customFields", AssetCustomFieldDto.FromEntities(e.CustomFields).Select(field => new { field.Name, field.Type, field.Required }).ToList());
        SettingsJson = settings.ToJsonString();
    }

    private static List<AssetSpecification> ToSpecifications(List<Spec>? specs, List<AssetSpecification>? stored)
    {
        var left = (stored ?? []).ToList();

        return (specs ?? [])
            .Where(spec => !string.IsNullOrWhiteSpace(spec?.Name))
            .Select((spec, index) =>
            {
                var known = ScreenText.Take(left, spec.Name, item => item.Name);

                return new AssetSpecification
                {
                    Id = known?.Id ?? AssetMasterText.KeepOrNewId(null, []),
                    Name = spec.Name!.Trim(),
                    Unit = AssetMasterText.TrimOrNull(spec.Unit),
                    Required = spec.Required ?? false,
                    DataType = known?.DataType,
                    Options = known?.Options ?? [],
                    Value = known?.Value,
                    SortOrder = index
                };
            })
            .ToList();
    }

    private static JsonObject? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            return JsonNode.Parse(json) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static T? Peek<T>(JsonObject settings, string name)
    {
        try
        {
            return settings[name] is { } node ? node.Deserialize<T>(Web) : default;
        }
        catch (JsonException)
        {
            return default;
        }
    }

    /// <summary>Moves a value out of the settings; one that is missing or of another type stays where it is.</summary>
    private static bool Take<T>(JsonObject settings, string name, out T? value)
    {
        value = default;

        if (!settings.TryGetPropertyValue(name, out var node))
        {
            return false;
        }

        try
        {
            value = node is null ? default : node.Deserialize<T>(Web);
        }
        catch (JsonException)
        {
            return false;
        }

        settings.Remove(name);
        return true;
    }
}

/// <summary>Manufacturer screen.</summary>
public abstract record ManufacturerScreenFields : ScreenFields
{
    public string? Logo { get => Get<string?>(); set => Set(value); }

    public string? BrandColor { get => Get<string?>(); set => Set(value); }

    public string? Designation { get => Get<string?>(); set => Set(value); }

    public string? SecondaryContact { get => Get<string?>(); set => Set(value); }

    public string? SecondaryEmail { get => Get<string?>(); set => Set(value); }

    public string? SecondaryPhone { get => Get<string?>(); set => Set(value); }

    public string? SupportPortal { get => Get<string?>(); set => Set(value); }

    public string? SupportEmail { get => Get<string?>(); set => Set(value); }

    public string? SupportPhone { get => Get<string?>(); set => Set(value); }

    public int? StandardWarrantyMonths { get => Get<int?>(); set => Set(value); }

    public int? SlaResponseHours { get => Get<int?>(); set => Set(value); }

    public string? DefaultCurrency { get => Get<string?>(); set => Set(value); }

    public string? PaymentTerms { get => Get<string?>(); set => Set(value); }

    public bool? Preferred { get => Get<bool?>(); set => Set(value); }

    public bool? WarrantyRegistration { get => Get<bool?>(); set => Set(value); }

    public bool? AutoCreateWarranty { get => Get<bool?>(); set => Set(value); }

    protected override void Check(Dictionary<string, string[]> errors)
    {
        AssetMasterSectionValidation.Image(errors, nameof(Logo), Logo);
        AssetMasterSectionValidation.HexColor(errors, nameof(BrandColor), BrandColor, "Brand colour");
        AssetMasterSectionValidation.Email(errors, nameof(SecondaryEmail), SecondaryEmail, "Secondary email");
        AssetMasterSectionValidation.Email(errors, nameof(SupportEmail), SupportEmail, "Support email");
        Text(errors, nameof(Designation), Designation, "Designation");
        Text(errors, nameof(SecondaryContact), SecondaryContact, "Secondary contact");
        Text(errors, nameof(SecondaryPhone), SecondaryPhone, "Secondary phone", 40);
        Text(errors, nameof(SupportPhone), SupportPhone, "Support phone", 40);
        Text(errors, nameof(SupportPortal), SupportPortal, "Support portal", 500);
        NotNegative(errors, nameof(StandardWarrantyMonths), StandardWarrantyMonths, "Warranty");
        NotNegative(errors, nameof(SlaResponseHours), SlaResponseHours, "Response time");
        InventoryValidation.Currency(errors, nameof(DefaultCurrency), DefaultCurrency);
    }

    internal void Apply(Manufacturer e)
    {
        if (Has(nameof(Logo)))
        {
            e.LogoUrl = AssetMasterText.TrimOrNull(Logo);
        }

        if (Has(nameof(BrandColor)))
        {
            e.BadgeColor = ScreenText.StoredColour(BrandColor);
        }

        if (Has(nameof(Designation)))
        {
            (e.Address ??= new()).ContactDesignation = AssetMasterText.TrimOrNull(Designation);
        }

        if (Has(nameof(SecondaryContact)))
        {
            e.SecondaryContact = AssetMasterText.TrimOrNull(SecondaryContact);
        }

        if (Has(nameof(SecondaryEmail)))
        {
            e.SecondaryEmail = AssetMasterText.TrimOrNull(SecondaryEmail);
        }

        if (Has(nameof(SecondaryPhone)))
        {
            e.SecondaryPhone = AssetMasterText.TrimOrNull(SecondaryPhone);
        }

        if (Has(nameof(SupportPortal)))
        {
            (e.Support ??= new()).SupportPortalUrl = AssetMasterText.TrimOrNull(SupportPortal);
        }

        if (Has(nameof(SupportEmail)))
        {
            (e.Support ??= new()).SupportEmail = AssetMasterText.TrimOrNull(SupportEmail);
        }

        if (Has(nameof(SupportPhone)))
        {
            (e.Support ??= new()).SupportPhone = AssetMasterText.TrimOrNull(SupportPhone);
        }

        if (Has(nameof(StandardWarrantyMonths)))
        {
            (e.Support ??= new()).DefaultWarrantyMonths = StandardWarrantyMonths;
        }

        if (Has(nameof(SlaResponseHours)))
        {
            (e.Support ??= new()).ServiceResponseHours = SlaResponseHours;
        }

        if (Has(nameof(DefaultCurrency)))
        {
            (e.DefaultSettings ??= new()).DefaultCurrency = AssetMasterText.TrimOrNull(DefaultCurrency);
        }

        if (Has(nameof(PaymentTerms)))
        {
            e.PaymentTerms = AssetMasterText.TrimOrNull(PaymentTerms);
        }

        if (Has(nameof(Preferred)))
        {
            (e.DefaultSettings ??= new()).Preferred = Preferred ?? false;
        }

        if (Has(nameof(WarrantyRegistration)))
        {
            e.WarrantyRegistration = WarrantyRegistration ?? false;
        }

        if (Has(nameof(AutoCreateWarranty)))
        {
            e.AutoCreateWarranty = AutoCreateWarranty ?? false;
        }
    }

    internal void Fill(Manufacturer e)
    {
        Logo = e.LogoUrl;
        BrandColor = ScreenText.Colour(e.BadgeColor);
        Designation = e.Address?.ContactDesignation;
        SecondaryContact = e.SecondaryContact;
        SecondaryEmail = e.SecondaryEmail;
        SecondaryPhone = e.SecondaryPhone;
        SupportPortal = e.Support?.SupportPortalUrl;
        SupportEmail = e.Support?.SupportEmail;
        SupportPhone = e.Support?.SupportPhone;
        StandardWarrantyMonths = e.Support?.DefaultWarrantyMonths;
        SlaResponseHours = e.Support?.ServiceResponseHours;
        DefaultCurrency = e.DefaultSettings?.DefaultCurrency;
        PaymentTerms = e.PaymentTerms;
        Preferred = e.DefaultSettings?.Preferred ?? false;
        WarrantyRegistration = e.WarrantyRegistration;
        AutoCreateWarranty = e.AutoCreateWarranty;
    }
}

/// <summary>What an asset in this condition looks and works like.</summary>
public sealed record ConditionCharacteristicsDto(
    string? PhysicalState,
    string? Functionality,
    string? Appearance,
    string? MaintenanceNeed,
    string? ExpectedRemainingLife);

/// <summary>Condition screen.</summary>
public abstract record ConditionScreenFields : ScreenFields
{
    public string? Image { get => Get<string?>(); set => Set(value); }

    public int? DisplayOrder { get => Get<int?>(); set => Set(value); }

    public bool? ShowInMobile { get => Get<bool?>(); set => Set(value); }

    public bool? ShowInReports { get => Get<bool?>(); set => Set(value); }

    public ConditionCharacteristicsDto? Characteristics { get => Get<ConditionCharacteristicsDto?>(); set => Set(value); }

    public List<string>? CanMoveFrom { get => Get<List<string>?>(); set => Set(value); }

    public List<string>? CanMoveTo { get => Get<List<string>?>(); set => Set(value); }

    public string? TriggerCriteria { get => Get<string?>(); set => Set(value); }

    public bool? AutoUpdate { get => Get<bool?>(); set => Set(value); }

    public bool? PhotoRequired { get => Get<bool?>(); set => Set(value); }

    public bool? CommentRequired { get => Get<bool?>(); set => Set(value); }

    public bool? NotifyOwner { get => Get<bool?>(); set => Set(value); }

    public bool? BlocksAssignment { get => Get<bool?>(); set => Set(value); }

    protected override void Check(Dictionary<string, string[]> errors)
    {
        AssetMasterSectionValidation.Image(errors, nameof(Image), Image);
        Text(errors, nameof(TriggerCriteria), TriggerCriteria, "Trigger criteria", 2000);
        Texts(errors, nameof(CanMoveFrom), CanMoveFrom, "conditions");
        Texts(errors, nameof(CanMoveTo), CanMoveTo, "conditions");
        NotNegative(errors, nameof(DisplayOrder), DisplayOrder, "Display order");
    }

    internal void Apply(Condition e)
    {
        if (Has(nameof(Image)))
        {
            e.ImageUrl = AssetMasterText.TrimOrNull(Image);
        }

        if (Has(nameof(DisplayOrder)))
        {
            (e.Settings ??= new()).SortOrder = DisplayOrder;
        }

        if (Has(nameof(ShowInMobile)))
        {
            (e.Settings ??= new()).ShowInMobile = ShowInMobile ?? false;
        }

        if (Has(nameof(ShowInReports)))
        {
            (e.Settings ??= new()).IncludeInReports = ShowInReports ?? false;
        }

        if (Has(nameof(CanMoveFrom)))
        {
            e.CanMoveFrom = AssetMasterText.CleanOptions(CanMoveFrom);
        }

        if (Has(nameof(CanMoveTo)))
        {
            e.CanMoveTo = AssetMasterText.CleanOptions(CanMoveTo);
        }

        if (Has(nameof(TriggerCriteria)))
        {
            e.TriggerCriteria = AssetMasterText.TrimOrNull(TriggerCriteria);
        }

        if (Has(nameof(AutoUpdate)))
        {
            e.AutoUpdate = AutoUpdate ?? false;
        }

        if (Has(nameof(PhotoRequired)))
        {
            (e.UsageRules ??= new()).RequiresPhoto = PhotoRequired ?? false;
        }

        if (Has(nameof(CommentRequired)))
        {
            (e.UsageRules ??= new()).RequiresRemarks = CommentRequired ?? false;
        }

        if (Has(nameof(BlocksAssignment)))
        {
            (e.UsageRules ??= new()).MarksAssetUnavailable = BlocksAssignment ?? false;
        }

        if (Has(nameof(NotifyOwner)))
        {
            e.NotifyOwner = NotifyOwner ?? false;
        }

        if (Has(nameof(Characteristics)))
        {
            e.Characteristics = Characteristics is null ? null : new ConditionCharacteristics
            {
                PhysicalState = AssetMasterText.TrimOrNull(Characteristics.PhysicalState),
                Functionality = AssetMasterText.TrimOrNull(Characteristics.Functionality),
                Appearance = AssetMasterText.TrimOrNull(Characteristics.Appearance),
                MaintenanceNeed = AssetMasterText.TrimOrNull(Characteristics.MaintenanceNeed),
                ExpectedRemainingLife = AssetMasterText.TrimOrNull(Characteristics.ExpectedRemainingLife)
            };
        }
    }

    internal void Fill(Condition e)
    {
        var settings = e.Settings ?? new ConditionSettings();
        var characteristics = e.Characteristics;

        Image = e.ImageUrl;
        DisplayOrder = settings.SortOrder;
        ShowInMobile = settings.ShowInMobile;
        ShowInReports = settings.IncludeInReports;
        Characteristics = characteristics is null ? null : new(characteristics.PhysicalState, characteristics.Functionality,
            characteristics.Appearance, characteristics.MaintenanceNeed, characteristics.ExpectedRemainingLife);
        CanMoveFrom = e.CanMoveFrom ?? [];
        CanMoveTo = e.CanMoveTo ?? [];
        TriggerCriteria = e.TriggerCriteria;
        AutoUpdate = e.AutoUpdate;
        PhotoRequired = e.UsageRules?.RequiresPhoto ?? false;
        CommentRequired = e.UsageRules?.RequiresRemarks ?? false;
        BlocksAssignment = e.UsageRules?.MarksAssetUnavailable ?? false;
        NotifyOwner = e.NotifyOwner;
    }
}

/// <summary>How hard a failure hits each part of the business.</summary>
public sealed record CriticalityBusinessImpactDto(
    string? Safety,
    string? Operational,
    string? Financial,
    string? Regulatory,
    string? Reputation,
    string? Environmental);

/// <summary>Criticality screen.</summary>
public abstract record CriticalityScreenFields : ScreenFields
{
    public string? Image { get => Get<string?>(); set => Set(value); }

    public string? Likelihood { get => Get<string?>(); set => Set(value); }

    public string? Impact { get => Get<string?>(); set => Set(value); }

    public CriticalityBusinessImpactDto? BusinessImpact { get => Get<CriticalityBusinessImpactDto?>(); set => Set(value); }

    public string? RecommendedStrategy { get => Get<string?>(); set => Set(value); }

    public string? InspectionFrequency { get => Get<string?>(); set => Set(value); }

    public string? ConditionMonitoring { get => Get<string?>(); set => Set(value); }

    public string? SparePartsPriority { get => Get<string?>(); set => Set(value); }

    public int? ResponseTimeHours { get => Get<int?>(); set => Set(value); }

    public bool? EscalateOnFailure { get => Get<bool?>(); set => Set(value); }

    public bool? RootCauseRequired { get => Get<bool?>(); set => Set(value); }

    public bool? ApprovalForDisposal { get => Get<bool?>(); set => Set(value); }

    public bool? ShowInReports { get => Get<bool?>(); set => Set(value); }

    protected override void Check(Dictionary<string, string[]> errors)
    {
        AssetMasterSectionValidation.Image(errors, nameof(Image), Image);
        Text(errors, nameof(ConditionMonitoring), ConditionMonitoring, "Condition monitoring");
        Text(errors, nameof(RecommendedStrategy), RecommendedStrategy, "Recommended strategy");
        NotNegative(errors, nameof(ResponseTimeHours), ResponseTimeHours, "Response time");
    }

    internal void Apply(Criticality e)
    {
        if (Has(nameof(Image)))
        {
            e.ImageUrl = AssetMasterText.TrimOrNull(Image);
        }

        if (Has(nameof(Likelihood)))
        {
            (e.RiskImpact ??= new()).Likelihood = AssetMasterText.TrimOrNull(Likelihood);
        }

        if (Has(nameof(Impact)))
        {
            (e.RiskImpact ??= new()).Consequence = AssetMasterText.TrimOrNull(Impact);
        }

        if (Has(nameof(RecommendedStrategy)))
        {
            (e.Maintenance ??= new()).MaintenanceStrategy = AssetMasterText.TrimOrNull(RecommendedStrategy);
        }

        if (Has(nameof(InspectionFrequency)))
        {
            (e.Maintenance ??= new()).InspectionFrequency = AssetMasterText.TrimOrNull(InspectionFrequency);
        }

        if (Has(nameof(SparePartsPriority)))
        {
            (e.Maintenance ??= new()).SparePartsStrategy = AssetMasterText.TrimOrNull(SparePartsPriority);
        }

        if (Has(nameof(ResponseTimeHours)))
        {
            (e.Maintenance ??= new()).ResponseTimeHours = ResponseTimeHours;
        }

        if (Has(nameof(ConditionMonitoring)))
        {
            e.ConditionMonitoring = AssetMasterText.TrimOrNull(ConditionMonitoring);
        }

        if (Has(nameof(RootCauseRequired)))
        {
            e.RootCauseRequired = RootCauseRequired ?? false;
        }

        if (Has(nameof(EscalateOnFailure)))
        {
            (e.Settings ??= new()).NotifyOnFailure = EscalateOnFailure ?? false;
        }

        if (Has(nameof(ApprovalForDisposal)))
        {
            (e.Settings ??= new()).RequiresApproval = ApprovalForDisposal ?? false;
        }

        if (Has(nameof(ShowInReports)))
        {
            (e.Settings ??= new()).IncludeInReports = ShowInReports ?? false;
        }

        if (Has(nameof(BusinessImpact)))
        {
            var impact = e.RiskImpact ??= new();
            impact.SafetyImpact = AssetMasterText.TrimOrNull(BusinessImpact?.Safety);
            impact.OperationalImpact = AssetMasterText.TrimOrNull(BusinessImpact?.Operational);
            impact.FinancialImpact = AssetMasterText.TrimOrNull(BusinessImpact?.Financial);
            impact.RegulatoryImpact = AssetMasterText.TrimOrNull(BusinessImpact?.Regulatory);
            impact.ReputationImpact = AssetMasterText.TrimOrNull(BusinessImpact?.Reputation);
            impact.EnvironmentalImpact = AssetMasterText.TrimOrNull(BusinessImpact?.Environmental);
        }
    }

    internal void Fill(Criticality e)
    {
        var settings = e.Settings ?? new CriticalitySettings();
        var impact = e.RiskImpact;

        Image = e.ImageUrl;
        Likelihood = impact?.Likelihood;
        Impact = impact?.Consequence;
        BusinessImpact = impact is null ? null : new(impact.SafetyImpact, impact.OperationalImpact, impact.FinancialImpact,
            impact.RegulatoryImpact, impact.ReputationImpact, impact.EnvironmentalImpact);
        RecommendedStrategy = e.Maintenance?.MaintenanceStrategy;
        InspectionFrequency = e.Maintenance?.InspectionFrequency;
        SparePartsPriority = e.Maintenance?.SparePartsStrategy;
        ResponseTimeHours = e.Maintenance?.ResponseTimeHours;
        ConditionMonitoring = e.ConditionMonitoring;
        RootCauseRequired = e.RootCauseRequired;
        EscalateOnFailure = settings.NotifyOnFailure;
        ApprovalForDisposal = settings.RequiresApproval;
        ShowInReports = settings.IncludeInReports;
    }
}
