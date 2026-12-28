using ItemCategoryEntity = A360.MasterDataManagement.Domain.Entities.ItemCategory;

namespace A360.MasterDataManagement.Api.Contracts;

/// <summary>The parent category is on Basic Information. On update, a tab left out (null) is kept as it is.</summary>
public sealed record CreateItemCategoryRequest(
    string? CategoryName,
    string? Code,
    MasterDataReferenceDto? ParentCategory,
    string? Description,
    string? Status,
    ItemCategoryHierarchyDto? Hierarchy,
    ItemCategorySettingsDto? Settings,
    string? CreatedBy,
    string? ClientId,
    string? TenantId) : ItemCategoryScreenFields
{
    public ItemCategoryEntity ToEntity()
    {
        var itemCategory = new ItemCategoryEntity
        {
            CategoryName = CategoryName!.Trim(),
            Code = Code!.Trim(),
            ParentCategory = AssetMasterText.ReferenceOrNull(ParentCategory),
            Description = AssetMasterText.TrimOrNull(Description),
            Hierarchy = (Hierarchy ?? new ItemCategoryHierarchyDto(null, true, true)).ToEntity(),
            Settings = Settings?.ToEntity(),

            CreatedBy = CreatedBy,
            ClientId = ClientId,
            TenantId = TenantId,
            Status = string.IsNullOrWhiteSpace(Status) ? MasterDataStatuses.Active : PeopleContractText.ActiveInactive(Status),

            CreatedAt = DateTime.UtcNow,
            IsDeleted = false
        };

        Apply(itemCategory);

        return itemCategory;
    }
}

public sealed record UpdateItemCategoryRequest(
    string? CategoryName,
    string? Code,
    MasterDataReferenceDto? ParentCategory,
    string? Description,
    string? Status,
    ItemCategoryHierarchyDto? Hierarchy,
    ItemCategorySettingsDto? Settings,
    string? UpdatedBy) : ItemCategoryScreenFields
{
    public void ApplyTo(ItemCategoryEntity itemCategory)
    {
        itemCategory.CategoryName = CategoryName!.Trim();
        itemCategory.Code = Code!.Trim();
        itemCategory.ParentCategory = AssetMasterText.ReferenceOrNull(ParentCategory);
        itemCategory.Description = AssetMasterText.TrimOrNull(Description);

        if (Hierarchy is not null)
        {
            itemCategory.Hierarchy = Hierarchy.ToEntity();
        }

        if (Settings is not null)
        {
            itemCategory.Settings = Settings.ToEntity();
        }

        itemCategory.UpdatedBy = UpdatedBy;
        itemCategory.UpdatedAt = DateTime.UtcNow;

        if (!string.IsNullOrWhiteSpace(Status))
        {
            itemCategory.Status = PeopleContractText.ActiveInactive(Status);
        }

        Apply(itemCategory);
    }
}

public sealed record UpdateItemCategoryStatusRequest(
    string? Status,
    string? UpdatedBy);

public sealed record NextItemCategoryCodeResponse(string Code);

/// <summary>
/// Hierarchy numbers, filled in by the endpoints: Level (1 = top), Path ("Mechanical > Filters"),
/// SubCategoryCount and ItemCount (items placed directly in this category).
/// </summary>
public sealed record ItemCategoryResponse(
    string Id,
    string CategoryName,
    string Code,
    MasterDataReferenceDto? ParentCategory,
    string? Description,
    ItemCategoryHierarchyDto? Hierarchy,
    ItemCategorySettingsDto? Settings,
    int Level,
    string Path,
    int SubCategoryCount,
    int ItemCount,
    string? CreatedBy,
    DateTime? CreatedAt,
    string? UpdatedBy,
    DateTime? UpdatedAt,
    string? ClientId,
    string? TenantId,
    string? Status,
    bool IsDeleted) : ItemCategoryScreenFields
{
    public static ItemCategoryResponse FromEntity(ItemCategoryEntity itemCategory) =>
        FromEntity(itemCategory, [], 0, 0);

    /// <param name="ancestors">Names from the top category down to the parent.</param>
    public static ItemCategoryResponse FromEntity(
        ItemCategoryEntity itemCategory,
        IReadOnlyList<string> ancestors,
        int subCategoryCount,
        int itemCount)
    {
        var path = ancestors.Count == 0 && itemCategory.ParentCategory?.Name is { } parentName
            ? [parentName]
            : ancestors;

        var response = new ItemCategoryResponse(
            itemCategory.Id ?? string.Empty,
            itemCategory.CategoryName ?? string.Empty,
            itemCategory.Code ?? string.Empty,
            AssetMasterText.ReferenceDtoOrNull(itemCategory.ParentCategory),
            itemCategory.Description,
            ItemCategoryHierarchyDto.FromEntity(itemCategory.Hierarchy),
            ItemCategorySettingsDto.FromEntity(itemCategory.Settings),
            path.Count + 1,
            string.Join(" > ", path.Append(itemCategory.CategoryName ?? string.Empty)),
            subCategoryCount,
            itemCount,
            itemCategory.CreatedBy,
            itemCategory.CreatedAt,
            itemCategory.UpdatedBy,
            itemCategory.UpdatedAt,
            itemCategory.ClientId,
            itemCategory.TenantId,
            itemCategory.Status,
            itemCategory.IsDeleted
        );

        response.Fill(itemCategory);

        return response;
    }
}
