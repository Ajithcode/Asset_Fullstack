using MaintenanceTypeEntity = A360.MasterDataManagement.Domain.Entities.MaintenanceType;

namespace A360.MasterDataManagement.Api.Contracts;

/// <summary>On update, Settings left out (null) is kept as it is.</summary>
public sealed record CreateMaintenanceTypeRequest(
    string? MaintenanceTypeName,
    string? Code,
    string? Description,
    string? Color,
    string? Status,
    MaintenanceTypeSettingsDto? Settings,
    string? CreatedBy,
    string? ClientId,
    string? TenantId) : MaintenanceTypeScreenFields
{
    public MaintenanceTypeEntity ToEntity()
    {
        var maintenanceType = new MaintenanceTypeEntity
        {
            MaintenanceTypeName = MaintenanceTypeName!.Trim(),
            Code = Code!.Trim(),
            Description = Description!.Trim(),
            Color = AssetMasterText.TrimOrNull(Color)?.ToUpperInvariant(),
            Settings = Settings?.ToEntity() ?? new(),

            CreatedBy = CreatedBy,
            ClientId = ClientId,
            TenantId = TenantId,
            Status = string.IsNullOrWhiteSpace(Status) ? MasterDataStatuses.Active : PeopleContractText.ActiveInactive(Status),

            CreatedAt = DateTime.UtcNow,
            IsDeleted = false
        };

        Apply(maintenanceType);

        return maintenanceType;
    }
}

public sealed record UpdateMaintenanceTypeRequest(
    string? MaintenanceTypeName,
    string? Code,
    string? Description,
    string? Color,
    string? Status,
    MaintenanceTypeSettingsDto? Settings,
    string? UpdatedBy) : MaintenanceTypeScreenFields
{
    public void ApplyTo(MaintenanceTypeEntity maintenanceType)
    {
        maintenanceType.MaintenanceTypeName = MaintenanceTypeName!.Trim();
        maintenanceType.Code = Code!.Trim();
        maintenanceType.Description = Description!.Trim();
        maintenanceType.Color = AssetMasterText.TrimOrNull(Color)?.ToUpperInvariant();

        if (Settings is not null)
        {
            maintenanceType.Settings = Settings.ToEntity();
        }

        maintenanceType.UpdatedBy = UpdatedBy;
        maintenanceType.UpdatedAt = DateTime.UtcNow;

        if (!string.IsNullOrWhiteSpace(Status))
        {
            maintenanceType.Status = PeopleContractText.ActiveInactive(Status);
        }

        Apply(maintenanceType);
    }
}

public sealed record UpdateMaintenanceTypeStatusRequest(
    string? Status,
    string? UpdatedBy);

public sealed record MaintenanceTypeOptionsResponse(string[] Colors, string[] Planning, string[] Statuses);

public sealed record MaintenanceTypeResponse(
    string Id,
    string MaintenanceTypeName,
    string Code,
    string Description,
    string? Color,
    MaintenanceTypeSettingsDto? Settings,
    string? CreatedBy,
    DateTime? CreatedAt,
    string? UpdatedBy,
    DateTime? UpdatedAt,
    string? ClientId,
    string? TenantId,
    string? Status,
    bool IsDeleted) : MaintenanceTypeScreenFields
{
    public static MaintenanceTypeResponse FromEntity(MaintenanceTypeEntity maintenanceType)
    {
        var response = new MaintenanceTypeResponse(
            maintenanceType.Id ?? string.Empty,
            maintenanceType.MaintenanceTypeName ?? string.Empty,
            maintenanceType.Code ?? string.Empty,
            maintenanceType.Description ?? string.Empty,
            maintenanceType.Color,
            MaintenanceTypeSettingsDto.FromEntity(maintenanceType.Settings),
            maintenanceType.CreatedBy,
            maintenanceType.CreatedAt,
            maintenanceType.UpdatedBy,
            maintenanceType.UpdatedAt,
            maintenanceType.ClientId,
            maintenanceType.TenantId,
            maintenanceType.Status,
            maintenanceType.IsDeleted
        );

        response.Fill(maintenanceType);

        return response;
    }
}
