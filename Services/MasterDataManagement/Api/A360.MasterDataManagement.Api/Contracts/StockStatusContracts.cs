using StockStatusEntity = A360.MasterDataManagement.Domain.Entities.StockStatus;

namespace A360.MasterDataManagement.Api.Contracts;

/// <summary>
/// Type is one of InventoryChoices.StockStatusTypes or typed. SystemDefault: new stock gets this status; only one
/// status per client can be the default. On update, a tab left out (null) is kept as it is.
/// </summary>
public sealed record CreateStockStatusRequest(
    string? StatusName,
    string? Code,
    string? Type,
    string? Color,
    string? Description,
    string? Usage,
    bool? SystemDefault,
    string? Status,
    StockStatusRulesDto? Rules,
    StockStatusSettingsDto? Settings,
    string? CreatedBy,
    string? ClientId,
    string? TenantId) : StockStatusScreenFields
{
    public StockStatusEntity ToEntity()
    {
        var stockStatus = new StockStatusEntity
        {
            StatusName = StatusName!.Trim(),
            Code = Code!.Trim(),
            Type = MaintenanceChoices.MatchOrText(InventoryChoices.StockStatusTypes, Type)!,
            Color = AssetMasterText.TrimOrNull(Color)?.ToUpperInvariant(),
            Description = AssetMasterText.TrimOrNull(Description),
            Usage = AssetMasterText.TrimOrNull(Usage),
            SystemDefault = SystemDefault ?? false,
            Rules = Rules?.ToEntity(),
            Settings = Settings?.ToEntity(),

            CreatedBy = CreatedBy,
            ClientId = ClientId,
            TenantId = TenantId,
            Status = string.IsNullOrWhiteSpace(Status) ? MasterDataStatuses.Active : PeopleContractText.ActiveInactive(Status),

            CreatedAt = DateTime.UtcNow,
            IsDeleted = false
        };

        Apply(stockStatus);

        return stockStatus;
    }
}

public sealed record UpdateStockStatusRequest(
    string? StatusName,
    string? Code,
    string? Type,
    string? Color,
    string? Description,
    string? Usage,
    bool? SystemDefault,
    string? Status,
    StockStatusRulesDto? Rules,
    StockStatusSettingsDto? Settings,
    string? UpdatedBy) : StockStatusScreenFields
{
    public void ApplyTo(StockStatusEntity stockStatus)
    {
        stockStatus.StatusName = StatusName!.Trim();
        stockStatus.Code = Code!.Trim();
        stockStatus.Type = MaintenanceChoices.MatchOrText(InventoryChoices.StockStatusTypes, Type)!;
        stockStatus.Color = AssetMasterText.TrimOrNull(Color)?.ToUpperInvariant();
        stockStatus.Description = AssetMasterText.TrimOrNull(Description);
        stockStatus.Usage = AssetMasterText.TrimOrNull(Usage);

        if (SystemDefault is not null)
        {
            stockStatus.SystemDefault = SystemDefault.Value;
        }

        if (Rules is not null)
        {
            stockStatus.Rules = Rules.ToEntity();
        }

        if (Settings is not null)
        {
            stockStatus.Settings = Settings.ToEntity();
        }

        stockStatus.UpdatedBy = UpdatedBy;
        stockStatus.UpdatedAt = DateTime.UtcNow;

        if (!string.IsNullOrWhiteSpace(Status))
        {
            stockStatus.Status = PeopleContractText.ActiveInactive(Status);
        }

        Apply(stockStatus);
    }
}

public sealed record UpdateStockStatusStatusRequest(
    string? Status,
    string? UpdatedBy);

public sealed record NextStockStatusCodeResponse(string Code);

public sealed record StockStatusOptionsResponse(
    string[] Types,
    string[] Colors,
    string[] AutoApplyRules,
    string[] Statuses);

public sealed record StockStatusResponse(
    string Id,
    string StatusName,
    string Code,
    string Type,
    string? Color,
    string? Description,
    string? Usage,
    bool SystemDefault,
    StockStatusRulesDto? Rules,
    StockStatusSettingsDto? Settings,
    string? CreatedBy,
    DateTime? CreatedAt,
    string? UpdatedBy,
    DateTime? UpdatedAt,
    string? ClientId,
    string? TenantId,
    string? Status,
    bool IsDeleted) : StockStatusScreenFields
{
    public static StockStatusResponse FromEntity(StockStatusEntity stockStatus)
    {
        var response = new StockStatusResponse(
            stockStatus.Id ?? string.Empty,
            stockStatus.StatusName ?? string.Empty,
            stockStatus.Code ?? string.Empty,
            stockStatus.Type ?? string.Empty,
            stockStatus.Color,
            stockStatus.Description,
            stockStatus.Usage,
            stockStatus.SystemDefault,
            StockStatusRulesDto.FromEntity(stockStatus.Rules),
            StockStatusSettingsDto.FromEntity(stockStatus.Settings),
            stockStatus.CreatedBy,
            stockStatus.CreatedAt,
            stockStatus.UpdatedBy,
            stockStatus.UpdatedAt,
            stockStatus.ClientId,
            stockStatus.TenantId,
            stockStatus.Status,
            stockStatus.IsDeleted
        );

        response.Fill(stockStatus);

        return response;
    }
}
