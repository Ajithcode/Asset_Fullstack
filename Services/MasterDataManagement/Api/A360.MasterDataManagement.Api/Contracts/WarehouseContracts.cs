using WarehouseEntity = A360.MasterDataManagement.Domain.Entities.Warehouse;

namespace A360.MasterDataManagement.Api.Contracts;

/// <summary>
/// Address uses the vendor address shape (lines, city, state, postal code, country); Contacts the vendor contact
/// shape. On update, a tab left out (null) is kept as it is; send [] to clear the contacts.
/// </summary>
public sealed record CreateWarehouseRequest(
    string? WarehouseName,
    string? Code,
    string? Location,
    MasterDataReferenceDto? Manager,
    string? Description,
    string? Status,
    VendorAddressDto? Address,
    List<VendorContactDto>? Contacts,
    WarehouseSettingsDto? Settings,
    string? CreatedBy,
    string? ClientId,
    string? TenantId) : WarehouseScreenFields
{
    public WarehouseEntity ToEntity()
    {
        var warehouse = new WarehouseEntity
        {
            WarehouseName = WarehouseName!.Trim(),
            Code = Code!.Trim(),
            Location = AssetMasterText.TrimOrNull(Location),
            Manager = AssetMasterText.ReferenceOrNull(Manager),
            Description = AssetMasterText.TrimOrNull(Description),
            Address = Address?.ToEntity(),
            Contacts = VendorContactDto.ToEntities(Contacts),
            Settings = Settings?.ToEntity(),

            CreatedBy = CreatedBy,
            ClientId = ClientId,
            TenantId = TenantId,
            Status = string.IsNullOrWhiteSpace(Status) ? MasterDataStatuses.Active : PeopleContractText.ActiveInactive(Status),

            CreatedAt = DateTime.UtcNow,
            IsDeleted = false
        };

        Apply(warehouse);

        return warehouse;
    }
}

public sealed record UpdateWarehouseRequest(
    string? WarehouseName,
    string? Code,
    string? Location,
    MasterDataReferenceDto? Manager,
    string? Description,
    string? Status,
    VendorAddressDto? Address,
    List<VendorContactDto>? Contacts,
    WarehouseSettingsDto? Settings,
    string? UpdatedBy) : WarehouseScreenFields
{
    public void ApplyTo(WarehouseEntity warehouse)
    {
        warehouse.WarehouseName = WarehouseName!.Trim();
        warehouse.Code = Code!.Trim();
        warehouse.Location = AssetMasterText.TrimOrNull(Location);
        warehouse.Manager = AssetMasterText.ReferenceOrNull(Manager);
        warehouse.Description = AssetMasterText.TrimOrNull(Description);

        if (Address is not null)
        {
            warehouse.Address = Address.ToEntity();
        }

        if (Contacts is not null)
        {
            warehouse.Contacts = VendorContactDto.ToEntities(Contacts, warehouse.Contacts);
        }

        if (Settings is not null)
        {
            warehouse.Settings = Settings.ToEntity();
        }

        warehouse.UpdatedBy = UpdatedBy;
        warehouse.UpdatedAt = DateTime.UtcNow;

        if (!string.IsNullOrWhiteSpace(Status))
        {
            warehouse.Status = PeopleContractText.ActiveInactive(Status);
        }

        Apply(warehouse);
    }
}

public sealed record UpdateWarehouseStatusRequest(
    string? Status,
    string? UpdatedBy);

public sealed record NextWarehouseCodeResponse(string Code);

public sealed record WarehouseOptionsResponse(string[] WarehouseTypes, string[] Statuses);

/// <summary>StoreCount is the list's "No. of Stores" column.</summary>
public sealed record WarehouseResponse(
    string Id,
    string WarehouseName,
    string Code,
    string? Location,
    MasterDataReferenceDto? Manager,
    string? Description,
    int StoreCount,
    VendorAddressDto? Address,
    List<VendorContactDto> Contacts,
    WarehouseSettingsDto? Settings,
    string? CreatedBy,
    DateTime? CreatedAt,
    string? UpdatedBy,
    DateTime? UpdatedAt,
    string? ClientId,
    string? TenantId,
    string? Status,
    bool IsDeleted) : WarehouseScreenFields
{
    public static WarehouseResponse FromEntity(
        WarehouseEntity warehouse,
        int storeCount)
    {
        var response = new WarehouseResponse(
            warehouse.Id ?? string.Empty,
            warehouse.WarehouseName ?? string.Empty,
            warehouse.Code ?? string.Empty,
            warehouse.Location,
            AssetMasterText.ReferenceDtoOrNull(warehouse.Manager),
            warehouse.Description,
            storeCount,
            VendorAddressDto.FromEntity(warehouse.Address),
            VendorContactDto.FromEntities(warehouse.Contacts),
            WarehouseSettingsDto.FromEntity(warehouse.Settings),
            warehouse.CreatedBy,
            warehouse.CreatedAt,
            warehouse.UpdatedBy,
            warehouse.UpdatedAt,
            warehouse.ClientId,
            warehouse.TenantId,
            warehouse.Status,
            warehouse.IsDeleted
        );

        response.Fill(warehouse);

        return response;
    }
}
