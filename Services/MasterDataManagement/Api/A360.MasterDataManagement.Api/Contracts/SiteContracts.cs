using SiteEntity = A360.MasterDataManagement.Domain.Entities.Site;

namespace A360.MasterDataManagement.Api.Contracts;

public sealed record CreateSiteRequest(
    string? SiteName,
    string? Code,
    MasterDataReferenceDto? BusinessUnit,
    MasterDataReferenceDto? Department,
    string? SiteType,
    string? City,
    string? Country,
    MasterDataReferenceDto? Organization,
    MasterDataReferenceDto? ParentSite,
    string? TimeZone,
    string? Description,
    string? ImageUrl,
    List<string>? Images,
    OrganizationAddressDto? Address,
    double? Latitude,
    double? Longitude,
    OrganizationContactDto? Manager,
    OrganizationContactDto? Emergency,
    string? OpenTime,
    string? CloseTime,
    List<string>? WorkingDays,
    bool Open24x7,
    bool AllowAssetAssignment,
    bool EnableTracking,
    string? Status,
    string? CreatedBy,
    string? ClientId,
    string? TenantId)
{
    public SiteEntity ToEntity()
    {
        return new SiteEntity
        {
            SiteName = SiteName!.Trim(),
            Code = Code!.Trim(),
            BusinessUnit = BusinessUnit?.ToReference(),
            Department = Department?.ToReference(),
            SiteType = string.IsNullOrWhiteSpace(SiteType) ? null : SiteType.Trim(),
            City = string.IsNullOrWhiteSpace(City) ? null : City.Trim(),
            Country = string.IsNullOrWhiteSpace(Country) ? null : Country.Trim(),

            Organization = Organization?.ToReference(),
            ParentSite = ParentSite?.ToReference(),
            TimeZone = OrganizationText.Clean(TimeZone),
            Description = OrganizationText.Clean(Description),
            ImageUrl = OrganizationText.Clean(ImageUrl),
            Images = OrganizationText.CleanList(Images),
            Address = Address?.ToEntity(),
            Latitude = Latitude,
            Longitude = Longitude,
            Manager = Manager?.ToEntity(),
            Emergency = Emergency?.ToEntity(),
            OpenTime = OrganizationText.Clean(OpenTime),
            CloseTime = OrganizationText.Clean(CloseTime),
            WorkingDays = OrganizationText.CleanList(WorkingDays),
            Open24x7 = Open24x7,
            AllowAssetAssignment = AllowAssetAssignment,
            EnableTracking = EnableTracking,

            CreatedBy = CreatedBy,
            ClientId = ClientId,
            TenantId = TenantId,
            Status = string.IsNullOrWhiteSpace(Status) ? MasterDataStatuses.Active : Status,

            CreatedAt = DateTime.UtcNow,
            IsDeleted = false
        };
    }
}

public sealed record UpdateSiteRequest(
    string? SiteName,
    string? Code,
    MasterDataReferenceDto? BusinessUnit,
    MasterDataReferenceDto? Department,
    string? SiteType,
    string? City,
    string? Country,
    MasterDataReferenceDto? Organization,
    MasterDataReferenceDto? ParentSite,
    string? TimeZone,
    string? Description,
    string? ImageUrl,
    List<string>? Images,
    OrganizationAddressDto? Address,
    double? Latitude,
    double? Longitude,
    OrganizationContactDto? Manager,
    OrganizationContactDto? Emergency,
    string? OpenTime,
    string? CloseTime,
    List<string>? WorkingDays,
    bool Open24x7,
    bool AllowAssetAssignment,
    bool EnableTracking,
    string? Status,
    string? UpdatedBy)
{
    public void ApplyTo(SiteEntity site)
    {
        site.SiteName = SiteName!.Trim();
        site.Code = Code!.Trim();
        site.BusinessUnit = BusinessUnit?.ToReference();
        site.Department = Department?.ToReference();
        site.SiteType = string.IsNullOrWhiteSpace(SiteType) ? null : SiteType.Trim();
        site.City = string.IsNullOrWhiteSpace(City) ? null : City.Trim();
        site.Country = string.IsNullOrWhiteSpace(Country) ? null : Country.Trim();

        site.Organization = Organization?.ToReference();
        site.ParentSite = ParentSite?.ToReference();
        site.TimeZone = OrganizationText.Clean(TimeZone);
        site.Description = OrganizationText.Clean(Description);
        site.ImageUrl = OrganizationText.Clean(ImageUrl);
        site.Images = OrganizationText.CleanList(Images);
        site.Address = Address?.ToEntity();
        site.Latitude = Latitude;
        site.Longitude = Longitude;
        site.Manager = Manager?.ToEntity();
        site.Emergency = Emergency?.ToEntity();
        site.OpenTime = OrganizationText.Clean(OpenTime);
        site.CloseTime = OrganizationText.Clean(CloseTime);
        site.WorkingDays = OrganizationText.CleanList(WorkingDays);
        site.Open24x7 = Open24x7;
        site.AllowAssetAssignment = AllowAssetAssignment;
        site.EnableTracking = EnableTracking;

        site.UpdatedBy = UpdatedBy;
        site.UpdatedAt = DateTime.UtcNow;

        if (!string.IsNullOrWhiteSpace(Status))
        {
            site.Status = Status;
        }
    }
}

public sealed record UpdateSiteStatusRequest(
    string? Status,
    string? UpdatedBy);

public sealed record SiteResponse(
    string Id,
    string SiteName,
    string Code,
    MasterDataReferenceDto? BusinessUnit,
    MasterDataReferenceDto? Department,
    string? SiteType,
    string? City,
    string? Country,
    MasterDataReferenceDto? Organization,
    MasterDataReferenceDto? ParentSite,
    string? TimeZone,
    string? Description,
    string? ImageUrl,
    IReadOnlyList<string> Images,
    OrganizationAddressDto? Address,
    double? Latitude,
    double? Longitude,
    OrganizationContactDto? Manager,
    OrganizationContactDto? Emergency,
    string? OpenTime,
    string? CloseTime,
    IReadOnlyList<string> WorkingDays,
    bool Open24x7,
    bool AllowAssetAssignment,
    bool EnableTracking,
    string? CreatedBy,
    DateTime? CreatedAt,
    string? UpdatedBy,
    DateTime? UpdatedAt,
    string? ClientId,
    string? TenantId,
    string? Status,
    bool IsDeleted)
{
    public static SiteResponse FromEntity(SiteEntity site)
    {
        return new SiteResponse(
            site.Id ?? string.Empty,
            site.SiteName ?? string.Empty,
            site.Code ?? string.Empty,
            site.BusinessUnit is null
                ? null
                : MasterDataReferenceDto.FromReference(site.BusinessUnit),
            site.Department is null
                ? null
                : MasterDataReferenceDto.FromReference(site.Department),
            site.SiteType,
            site.City,
            site.Country,
            site.Organization is null ? null : MasterDataReferenceDto.FromReference(site.Organization),
            site.ParentSite is null ? null : MasterDataReferenceDto.FromReference(site.ParentSite),
            site.TimeZone,
            site.Description,
            site.ImageUrl,
            site.Images ?? [],
            OrganizationAddressDto.FromEntity(site.Address),
            site.Latitude,
            site.Longitude,
            OrganizationContactDto.FromEntity(site.Manager),
            OrganizationContactDto.FromEntity(site.Emergency),
            site.OpenTime,
            site.CloseTime,
            site.WorkingDays ?? [],
            site.Open24x7,
            site.AllowAssetAssignment,
            site.EnableTracking,
            site.CreatedBy,
            site.CreatedAt,
            site.UpdatedBy,
            site.UpdatedAt,
            site.ClientId,
            site.TenantId,
            site.Status,
            site.IsDeleted
        );
    }
}

/// <summary>One option of the Country dropdown, taken from the sites' country field.</summary>
public sealed record SiteCountryResponse(string Country, int SiteCount);
