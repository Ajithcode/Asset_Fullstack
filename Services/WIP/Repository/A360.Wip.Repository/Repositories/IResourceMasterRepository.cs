using ResourceMasterEntity = A360.Wip.Domain.Entities.ResourceMaster;
using A360.Repository.Repositories;

namespace A360.Wip.Repository.Repositories;

/// <summary>Filters of the Resource Management list. Null or blank values do not filter.</summary>
public sealed record ResourceMasterQuery(
    string? ClientId,
    string? Search,
    string? ResourceType,
    string? Category,
    string? Availability,
    string? Location,
    string? Status);

/// <summary>The cards: Total / Active / On Leave / On Job / In Maintenance, plus counts per type and availability.</summary>
public sealed record ResourceMasterSummary(
    long Total,
    long Active,
    long Inactive,
    long OnLeave,
    long OnJob,
    long InMaintenance,
    IReadOnlyDictionary<string, long> ByType,
    IReadOnlyDictionary<string, long> ByAvailability);

public sealed record ResourceMasterFilterOptions(
    IReadOnlyDictionary<string, IReadOnlyList<string>> CategoriesByType,
    IReadOnlyList<string> Categories,
    IReadOnlyList<string> Departments,
    IReadOnlyList<string> Locations,
    IReadOnlyList<string> RoleSkills);

public interface IResourceMasterRepository : IMongoRepository<ResourceMasterEntity>
{
    Task<IReadOnlyCollection<ResourceMasterEntity>> GetByAssetIdAsync(string assetId, CancellationToken cancellationToken = default);

    /// <summary>
    /// One page of non-deleted resources. sortBy is resourceId (default), resourceName, resourceType, category,
    /// roleSkill, location, availability, utilization, hourlyRate, status or createdAt.
    /// </summary>
    Task<(IReadOnlyList<ResourceMasterEntity> Items, long Total)> SearchAsync(
        ResourceMasterQuery query,
        string? sortBy,
        bool descending,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default);

    /// <summary>Every filter applies except Status and Availability (the cards count those).</summary>
    Task<ResourceMasterSummary> GetSummaryAsync(ResourceMasterQuery query, CancellationToken cancellationToken = default);

    Task<ResourceMasterFilterOptions> GetFilterOptionsAsync(string? clientId, CancellationToken cancellationToken = default);

    Task<bool> ResourceIdExistsAsync(string? clientId, string resourceId, string? excludeId, CancellationToken cancellationToken = default);

    /// <summary>Another non-deleted resource already linked to the same employee or asset, if any.</summary>
    Task<ResourceMasterEntity?> FindLinkedAsync(string? clientId, string? employeeId, string? assetId, string? excludeId, CancellationToken cancellationToken = default);

    /// <summary>The next free RES-NNN (deleted resources count, so ids are never reused).</summary>
    Task<string> GetNextResourceIdAsync(string? clientId, CancellationToken cancellationToken = default);

    Task<bool> SoftDeleteAsync(string id, string? deletedBy, CancellationToken cancellationToken = default);

    Task<long> SoftDeleteManyAsync(IReadOnlyCollection<string> ids, string? clientId, string? deletedBy, CancellationToken cancellationToken = default);
}
