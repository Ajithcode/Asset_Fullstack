using UomEntity = A360.MasterDataManagement.Domain.Entities.Uom;

namespace A360.MasterDataManagement.Api.Contracts;

/// <summary>
/// ConversionFactor is how many base units one of this UOM is (1 for the base unit itself).
/// On update, a tab left out (null) is kept as it is.
/// </summary>
public sealed record CreateUomRequest(
    string? UomName,
    string? Code,
    string? Type,
    string? Symbol,
    double? ConversionFactor,
    string? Description,
    string? Status,
    UomConversionSettingsDto? Conversion,
    UomSettingsDto? Settings,
    string? CreatedBy,
    string? ClientId,
    string? TenantId) : UomScreenFields
{
    public UomEntity ToEntity()
    {
        var conversion = Conversion?.ToEntity();

        var uom = new UomEntity
        {
            UomName = UomName!.Trim(),
            Code = Code!.Trim(),
            Type = MaintenanceChoices.MatchOrText(InventoryChoices.UomTypes, Type)!,
            Symbol = Symbol!.Trim(),
            ConversionFactor = conversion?.IsBaseUnit == true ? 1 : ConversionFactor ?? 1,
            Description = AssetMasterText.TrimOrNull(Description),
            Conversion = conversion,
            Settings = Settings?.ToEntity(),

            CreatedBy = CreatedBy,
            ClientId = ClientId,
            TenantId = TenantId,
            Status = string.IsNullOrWhiteSpace(Status) ? MasterDataStatuses.Active : PeopleContractText.ActiveInactive(Status),

            CreatedAt = DateTime.UtcNow,
            IsDeleted = false
        };

        Apply(uom, ConversionFactor);

        return uom;
    }
}

public sealed record UpdateUomRequest(
    string? UomName,
    string? Code,
    string? Type,
    string? Symbol,
    double? ConversionFactor,
    string? Description,
    string? Status,
    UomConversionSettingsDto? Conversion,
    UomSettingsDto? Settings,
    string? UpdatedBy) : UomScreenFields
{
    public void ApplyTo(UomEntity uom)
    {
        uom.UomName = UomName!.Trim();
        uom.Code = Code!.Trim();
        uom.Type = MaintenanceChoices.MatchOrText(InventoryChoices.UomTypes, Type)!;
        uom.Symbol = Symbol!.Trim();
        uom.Description = AssetMasterText.TrimOrNull(Description);

        if (Conversion is not null)
        {
            uom.Conversion = Conversion.ToEntity();
        }

        uom.ConversionFactor = uom.Conversion?.IsBaseUnit == true ? 1 : ConversionFactor ?? 1;

        if (Settings is not null)
        {
            uom.Settings = Settings.ToEntity();
        }

        uom.UpdatedBy = UpdatedBy;
        uom.UpdatedAt = DateTime.UtcNow;

        if (!string.IsNullOrWhiteSpace(Status))
        {
            uom.Status = PeopleContractText.ActiveInactive(Status);
        }

        Apply(uom, ConversionFactor);
    }
}

public sealed record UpdateUomStatusRequest(
    string? Status,
    string? UpdatedBy);

public sealed record UomOptionsResponse(
    string[] Types,
    string[] Rounding,
    string[] Statuses,
    IReadOnlyCollection<string> TypesInUse);

/// <summary>ConversionText reads e.g. "1 BOX = 12 NOS" (null for a base unit or when there is no base UOM).</summary>
public sealed record UomResponse(
    string Id,
    string UomName,
    string Code,
    string Type,
    string Symbol,
    double? ConversionFactor,
    string? Description,
    UomConversionSettingsDto? Conversion,
    UomSettingsDto? Settings,
    string? ConversionText,
    string? CreatedBy,
    DateTime? CreatedAt,
    string? UpdatedBy,
    DateTime? UpdatedAt,
    string? ClientId,
    string? TenantId,
    string? Status,
    bool IsDeleted) : UomScreenFields
{
    public static UomResponse FromEntity(UomEntity uom)
    {
        var baseUom = uom.Conversion?.BaseUom;

        var response = new UomResponse(
            uom.Id ?? string.Empty,
            uom.UomName ?? string.Empty,
            uom.Code ?? string.Empty,
            uom.Type ?? string.Empty,
            uom.Symbol ?? string.Empty,
            uom.ConversionFactor,
            uom.Description,
            UomConversionSettingsDto.FromEntity(uom.Conversion),
            UomSettingsDto.FromEntity(uom.Settings),
            baseUom is null || uom.Conversion?.IsBaseUnit == true ? null : $"1 {uom.Code} = {uom.ConversionFactor ?? 1:0.######} {baseUom.Name}",
            uom.CreatedBy,
            uom.CreatedAt,
            uom.UpdatedBy,
            uom.UpdatedAt,
            uom.ClientId,
            uom.TenantId,
            uom.Status,
            uom.IsDeleted
        );

        response.Fill(uom);

        return response;
    }
}
