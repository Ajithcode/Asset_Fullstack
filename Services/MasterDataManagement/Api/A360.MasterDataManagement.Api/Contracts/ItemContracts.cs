using ItemEntity = A360.MasterDataManagement.Domain.Entities.Item;

namespace A360.MasterDataManagement.Api.Contracts;

/// <summary>
/// CurrentStock and ReorderLevel sit on the Inventory tab of the form but stay top-level here.
/// On update, a tab left out (null) is kept as it is.
/// </summary>
public sealed record CreateItemRequest(
    string? ItemName,
    string? ItemCode,
    string? PartNumber,
    MasterDataReferenceDto? Category,
    MasterDataReferenceDto? Uom,
    string? Description,
    string? ImageUrl,
    double? CurrentStock,
    double? ReorderLevel,
    string? Status,
    ItemInventoryDto? Inventory,
    ItemFinancialDto? Financial,
    ItemAdditionalDto? Additional,
    ItemSettingsDto? Settings,
    string? CreatedBy,
    string? ClientId,
    string? TenantId) : ItemScreenFields
{
    public ItemEntity ToEntity()
    {
        var item = new ItemEntity
        {
            ItemName = ItemName!.Trim(),
            ItemCode = ItemCode!.Trim(),
            PartNumber = AssetMasterText.TrimOrNull(PartNumber),
            Category = AssetMasterText.ReferenceOrNull(Category),
            Uom = AssetMasterText.ReferenceOrNull(Uom),
            Description = AssetMasterText.TrimOrNull(Description),
            ImageUrl = AssetMasterText.TrimOrNull(ImageUrl),
            CurrentStock = CurrentStock,
            ReorderLevel = ReorderLevel,
            Inventory = Inventory?.ToEntity(),
            Financial = Financial?.ToEntity(),
            Additional = Additional?.ToEntity(),
            Settings = (Settings ?? new ItemSettingsDto(true, true, true, false, false, false, false, false, null)).ToEntity(),

            CreatedBy = CreatedBy,
            ClientId = ClientId,
            TenantId = TenantId,
            Status = string.IsNullOrWhiteSpace(Status) ? MasterDataStatuses.Active : PeopleContractText.ActiveInactive(Status),

            CreatedAt = DateTime.UtcNow,
            IsDeleted = false
        };

        Apply(item);

        return item;
    }
}

public sealed record UpdateItemRequest(
    string? ItemName,
    string? ItemCode,
    string? PartNumber,
    MasterDataReferenceDto? Category,
    MasterDataReferenceDto? Uom,
    string? Description,
    string? ImageUrl,
    double? CurrentStock,
    double? ReorderLevel,
    string? Status,
    ItemInventoryDto? Inventory,
    ItemFinancialDto? Financial,
    ItemAdditionalDto? Additional,
    ItemSettingsDto? Settings,
    string? UpdatedBy) : ItemScreenFields
{
    public void ApplyTo(ItemEntity item)
    {
        item.ItemName = ItemName!.Trim();
        item.ItemCode = ItemCode!.Trim();
        item.PartNumber = AssetMasterText.TrimOrNull(PartNumber);
        item.Category = AssetMasterText.ReferenceOrNull(Category);
        item.Uom = AssetMasterText.ReferenceOrNull(Uom);
        item.Description = AssetMasterText.TrimOrNull(Description);
        item.ImageUrl = AssetMasterText.TrimOrNull(ImageUrl);
        item.CurrentStock = CurrentStock;
        item.ReorderLevel = ReorderLevel;

        if (Inventory is not null)
        {
            item.Inventory = Inventory.ToEntity();
        }

        if (Financial is not null)
        {
            item.Financial = Financial.ToEntity();
        }

        if (Additional is not null)
        {
            item.Additional = Additional.ToEntity();
        }

        if (Settings is not null)
        {
            item.Settings = Settings.ToEntity();
        }

        item.UpdatedBy = UpdatedBy;
        item.UpdatedAt = DateTime.UtcNow;

        if (!string.IsNullOrWhiteSpace(Status))
        {
            item.Status = PeopleContractText.ActiveInactive(Status);
        }

        Apply(item);
    }
}

public sealed record UpdateItemStatusRequest(
    string? Status,
    string? UpdatedBy);

public sealed record NextItemCodeResponse(string ItemCode);

public sealed record ItemOptionsResponse(
    string[] Tracking,
    string[] ValuationMethods,
    string[] StockStates,
    string[] Statuses);

/// <summary>
/// StockState is In Stock / Low Stock / Reorder / Out of Stock (null when CurrentStock is not set);
/// StockValue = CurrentStock x Financial.UnitCost.
/// </summary>
public sealed record ItemResponse(
    string Id,
    string ItemName,
    string ItemCode,
    string? PartNumber,
    MasterDataReferenceDto? Category,
    MasterDataReferenceDto? Uom,
    string? Description,
    string? ImageUrl,
    double? CurrentStock,
    double? ReorderLevel,
    string? StockState,
    decimal? StockValue,
    ItemInventoryDto? Inventory,
    ItemFinancialDto? Financial,
    ItemAdditionalDto? Additional,
    ItemSettingsDto? Settings,
    string? CreatedBy,
    DateTime? CreatedAt,
    string? UpdatedBy,
    DateTime? UpdatedAt,
    string? ClientId,
    string? TenantId,
    string? Status,
    bool IsDeleted) : ItemScreenFields
{
    public static ItemResponse FromEntity(ItemEntity item)
    {
        var response = new ItemResponse(
            item.Id ?? string.Empty,
            item.ItemName ?? string.Empty,
            item.ItemCode ?? string.Empty,
            item.PartNumber,
            AssetMasterText.ReferenceDtoOrNull(item.Category),
            AssetMasterText.ReferenceDtoOrNull(item.Uom),
            item.Description,
            item.ImageUrl,
            item.CurrentStock,
            item.ReorderLevel,
            InventoryChoices.StockState(item.CurrentStock, item.ReorderLevel, item.Inventory?.MinimumStock),
            item.CurrentStock is { } stock && item.Financial?.UnitCost is { } cost ? Math.Round((decimal)stock * cost, 2) : null,
            ItemInventoryDto.FromEntity(item.Inventory),
            ItemFinancialDto.FromEntity(item.Financial),
            ItemAdditionalDto.FromEntity(item.Additional),
            ItemSettingsDto.FromEntity(item.Settings),
            item.CreatedBy,
            item.CreatedAt,
            item.UpdatedBy,
            item.UpdatedAt,
            item.ClientId,
            item.TenantId,
            item.Status,
            item.IsDeleted
        );

        response.Fill(item);

        return response;
    }
}
