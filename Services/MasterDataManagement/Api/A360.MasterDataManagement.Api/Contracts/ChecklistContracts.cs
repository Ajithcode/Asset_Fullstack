using ChecklistEntity = A360.MasterDataManagement.Domain.Entities.Checklist;

namespace A360.MasterDataManagement.Api.Contracts;

/// <summary>
/// ChecklistType and Category are picked from MaintenanceChoices or typed. On update, Items left out (null) are
/// kept; send [] to clear.
/// </summary>
public sealed record CreateChecklistRequest(
    string? ChecklistName,
    string? Code,
    string? ChecklistType,
    string? Category,
    string? Description,
    List<ChecklistItemDto>? Items,
    string? Status,
    string? CreatedBy,
    string? ClientId,
    string? TenantId)
{
    public ChecklistEntity ToEntity()
    {
        return new ChecklistEntity
        {
            ChecklistName = ChecklistName!.Trim(),
            Code = Code!.Trim(),
            ChecklistType = MaintenanceChoices.MatchOrText(MaintenanceChoices.ChecklistTypes, ChecklistType)!,
            Category = MaintenanceChoices.MatchOrText(MaintenanceChoices.ChecklistCategories, Category)!,
            Description = AssetMasterText.TrimOrNull(Description),
            Items = ChecklistItemDto.ToEntities(Items),

            CreatedBy = CreatedBy,
            ClientId = ClientId,
            TenantId = TenantId,
            Status = string.IsNullOrWhiteSpace(Status) ? MasterDataStatuses.Active : PeopleContractText.ActiveInactive(Status),

            CreatedAt = DateTime.UtcNow,
            IsDeleted = false
        };
    }
}

public sealed record UpdateChecklistRequest(
    string? ChecklistName,
    string? Code,
    string? ChecklistType,
    string? Category,
    string? Description,
    List<ChecklistItemDto>? Items,
    string? Status,
    string? UpdatedBy)
{
    public void ApplyTo(ChecklistEntity checklist)
    {
        checklist.ChecklistName = ChecklistName!.Trim();
        checklist.Code = Code!.Trim();
        checklist.ChecklistType = MaintenanceChoices.MatchOrText(MaintenanceChoices.ChecklistTypes, ChecklistType)!;
        checklist.Category = MaintenanceChoices.MatchOrText(MaintenanceChoices.ChecklistCategories, Category)!;
        checklist.Description = AssetMasterText.TrimOrNull(Description);

        if (Items is not null)
        {
            checklist.Items = ChecklistItemDto.ToEntities(Items, checklist.Items);
        }

        checklist.UpdatedBy = UpdatedBy;
        checklist.UpdatedAt = DateTime.UtcNow;

        if (!string.IsNullOrWhiteSpace(Status))
        {
            checklist.Status = PeopleContractText.ActiveInactive(Status);
        }
    }
}

public sealed record UpdateChecklistStatusRequest(
    string? Status,
    string? UpdatedBy);

/// <summary>TypesInUse / CategoriesInUse feed the list filters.</summary>
public sealed record ChecklistOptionsResponse(
    string[] ChecklistTypes,
    string[] Categories,
    string[] ResponseTypes,
    string[] Statuses,
    IReadOnlyCollection<string> TypesInUse,
    IReadOnlyCollection<string> CategoriesInUse);

/// <summary>ItemCount is the list's Items column; Sections lists the item headings in order.</summary>
public sealed record ChecklistResponse(
    string Id,
    string ChecklistName,
    string Code,
    string ChecklistType,
    string Category,
    string? Description,
    IReadOnlyList<ChecklistItemDto> Items,
    int ItemCount,
    int MandatoryItemCount,
    IReadOnlyList<string> Sections,
    string? CreatedBy,
    DateTime? CreatedAt,
    string? UpdatedBy,
    DateTime? UpdatedAt,
    string? ClientId,
    string? TenantId,
    string? Status,
    bool IsDeleted)
{
    public static ChecklistResponse FromEntity(ChecklistEntity checklist)
    {
        var items = ChecklistItemDto.FromEntities(checklist.Items);

        return new ChecklistResponse(
            checklist.Id ?? string.Empty,
            checklist.ChecklistName ?? string.Empty,
            checklist.Code ?? string.Empty,
            checklist.ChecklistType ?? string.Empty,
            checklist.Category ?? string.Empty,
            checklist.Description,
            items,
            items.Count,
            items.Count(item => item.IsMandatory != false),
            items.Select(item => item.Section).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            checklist.CreatedBy,
            checklist.CreatedAt,
            checklist.UpdatedBy,
            checklist.UpdatedAt,
            checklist.ClientId,
            checklist.TenantId,
            checklist.Status,
            checklist.IsDeleted
        );
    }
}
