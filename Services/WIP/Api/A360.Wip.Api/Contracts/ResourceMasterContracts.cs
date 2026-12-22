using A360.Wip.Domain.Entities;
using ResourceMasterEntity = A360.Wip.Domain.Entities.ResourceMaster;

namespace A360.Wip.Api.Contracts;

// ---------------------------------------------------------------------------------------------
// Resource Management. "Add Resource" opens Add Person / Equipment / Tool / Facility: each sends
// ResourceType with Name, Category, Role / Skill, Department, Location / Site and Hourly Rate (AED).
// ---------------------------------------------------------------------------------------------

/// <summary>
/// Body of create and update. On create a blank ResourceId gets the next RES-NNN, a blank Category the type's
/// default, Status Active and Availability Available. On update, a field left null keeps its value ("" clears it).
/// </summary>
public sealed record SaveResourceMasterRequest(
    string? ResourceId,
    string? ResourceName,
    string? ResourceType,
    string? Category,
    string? RoleSkill,
    List<string>? SkillSet,
    string? DepartmentId,
    string? DepartmentName,
    string? LocationId,
    string? LocationName,
    double? HourlyRate,
    string? Availability,
    double? UtilizationPercent,
    string? EmployeeId,
    string? AssetId,
    string? AssetName,
    string? ContactNumber,
    string? Email,
    string? ShiftId,
    string? CertificationDetails,
    string? Description,
    string? Status,
    string? ClientId,
    string? TenantId,
    string? UserName,
    string? ReportingToId = null,
    string? ReportingToName = null,
    string? CostType = null,
    double? OvertimeRate = null,
    string? CostCenter = null,
    List<ResourceCertificationInput>? Certifications = null)
{
    public void ApplyTo(ResourceMasterEntity resource)
    {
        if (ReportingToId is not null) resource.ReportingToId = Clean(ReportingToId);
        if (ReportingToName is not null) resource.ReportingToName = Clean(ReportingToName);
        if (CostType is not null)
            resource.CostType = ResourceCertification.CostTypes.FirstOrDefault(c => string.Equals(c, CostType.Trim(), StringComparison.OrdinalIgnoreCase)) ?? Clean(CostType);
        if (OvertimeRate is not null) resource.OvertimeRate = OvertimeRate;
        if (CostCenter is not null) resource.CostCenter = Clean(CostCenter);
        if (Certifications is not null)
        {
            resource.Certifications = Certifications.Where(c => !string.IsNullOrWhiteSpace(c.Name))
                .Select(c => new ResourceCertification
                {
                    Name = c.Name!.Trim(), Number = Clean(c.Number),
                    ValidUntil = c.ValidUntil is { } v ? DateTime.SpecifyKind(v, v.Kind == DateTimeKind.Unspecified ? DateTimeKind.Utc : v.Kind).ToUniversalTime() : null
                }).ToList();
            resource.CertificationExpiry = resource.Certifications.Select(c => c.ValidUntil).Where(v => v is not null).Min();
        }

        if (ResourceName is not null) resource.ResourceName = ResourceName.Trim();
        resource.ResourceType = ResourceTypes.Normalize(ResourceType) ?? resource.ResourceType ?? ResourceTypes.Person;
        if (Category is not null) resource.Category = Clean(Category);
        resource.Category ??= ResourceTypes.DefaultCategory(resource.ResourceType);
        if (RoleSkill is not null) resource.RoleSkill = Clean(RoleSkill);
        if (SkillSet is not null) resource.SkillSet = SkillSet.Select(Clean).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (DepartmentId is not null) resource.DepartmentId = Clean(DepartmentId);
        if (DepartmentName is not null) resource.DepartmentName = Clean(DepartmentName);
        if (LocationId is not null) resource.LocationId = Clean(LocationId);
        if (LocationName is not null) resource.LocationName = Clean(LocationName);
        if (HourlyRate is not null) resource.CostPerHour = HourlyRate;
        resource.AvailabilityStatus = ResourceAvailability.Normalize(Availability) ?? resource.AvailabilityStatus ?? ResourceAvailability.Available;
        if (UtilizationPercent is not null) resource.UtilizationPercent = Math.Round(UtilizationPercent.Value, 1);
        if (EmployeeId is not null) resource.EmployeeId = Clean(EmployeeId);
        if (AssetId is not null) resource.AssetId = Clean(AssetId);
        if (AssetName is not null) resource.AssetName = Clean(AssetName);
        if (ContactNumber is not null) resource.ContactNumber = Clean(ContactNumber);
        if (Email is not null) resource.Email = Clean(Email);
        if (ShiftId is not null) resource.ShiftId = Clean(ShiftId);
        if (CertificationDetails is not null) resource.CertificationDetails = Clean(CertificationDetails);
        if (Description is not null) resource.Description = Clean(Description);
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

public sealed record ResourceCertificationInput(string? Name, string? Number, DateTime? ValidUntil);

public sealed record ResourceCertificationResponse(string Name, string? Number, DateTime? ValidUntil, string Status);

public sealed record UpdateResourceStatusRequest(string? Status, string? UserName);

public sealed record UpdateResourceAvailabilityRequest(string? Availability, double? UtilizationPercent, string? UserName);

public sealed record DuplicateResourceRequest(string? ResourceName, string? UserName);

public sealed record BulkDeleteResourcesRequest(List<string>? Ids, string? UserName);

public sealed record ResourceMasterResponse(
    string Id,
    string ResourceId,
    string ResourceName,
    string? ResourceType,
    string? Category,
    string? RoleSkill,
    IReadOnlyList<string> SkillSet,
    string? DepartmentId,
    string? DepartmentName,
    string? LocationId,
    string? LocationName,
    double? HourlyRate,
    string? Availability,
    double UtilizationPercent,
    string? EmployeeId,
    string? AssetId,
    string? AssetName,
    string? ContactNumber,
    string? Email,
    string? ShiftId,
    string? CertificationDetails,
    string? Description,
    string? Status,
    string? ClientId,
    string? TenantId,
    string? CreatedBy,
    DateTime? CreatedAt,
    string? UpdatedBy,
    DateTime? UpdatedAt,
    string? ReportingToId = null,
    string? ReportingToName = null,
    string? CostType = null,
    double? OvertimeRate = null,
    string? CostCenter = null,
    IReadOnlyList<ResourceCertificationResponse>? Certifications = null)
{
    public static ResourceMasterResponse FromEntity(ResourceMasterEntity r) => new(
        r.Id,
        r.ResourceId,
        r.ResourceName,
        r.ResourceType,
        r.Category,
        // Older rows kept the role in skill_set only.
        r.RoleSkill ?? r.SkillSet.FirstOrDefault(),
        r.SkillSet,
        r.DepartmentId,
        r.DepartmentName,
        r.LocationId,
        r.LocationName,
        r.CostPerHour,
        r.AvailabilityStatus,
        r.UtilizationPercent,
        r.EmployeeId,
        r.AssetId,
        r.AssetName,
        r.ContactNumber,
        r.Email,
        r.ShiftId,
        r.CertificationDetails,
        r.Description,
        r.Status,
        r.ClientId,
        r.TenantId,
        r.CreatedBy,
        r.CreatedAt,
        r.UpdatedBy,
        r.UpdatedAt,
        r.ReportingToId,
        r.ReportingToName,
        r.CostType,
        r.OvertimeRate,
        r.CostCenter,
        r.Certifications.Select(c => new ResourceCertificationResponse(c.Name, c.Number, c.ValidUntil, c.StatusAt(DateTime.UtcNow))).ToList());
}

public sealed record ResourceMasterPageResponse(IReadOnlyList<ResourceMasterResponse> Items, long TotalCount, int Page, int PageSize);
