using PermitMasterEntity = A360.Wip.Domain.Entities.PermitMaster;
using A360.Repository.Repositories;

namespace A360.Wip.Repository.Repositories;

/// <summary>
/// Filters of the permit list; null or blank values do not filter. Status is the shown status: Expired means an open
/// permit past its Valid To, and an open status (e.g. Active) leaves such permits out; Expiring (Expiring Soon) is Active
/// and ending within 7 days. Location matches id or name. From / To bound Valid From (a date-only To includes that day).
/// </summary>
public sealed record PermitQuery(
    string? ClientId,
    string? Search,
    string? PermitType,
    string? Category,
    string? Location,
    string? Status,
    string? JobId,
    DateTime Now,
    DateTime? From = null,
    DateTime? To = null);

public sealed record PermitSummary(long Total, long Active, long Expiring, long Expired, long Pending, long InProgress, long Closed, double? Compliance);

public sealed record PermitFilterOptions(IReadOnlyList<string> PermitTypes, IReadOnlyList<string> Categories, IReadOnlyList<string> Locations);

public interface IPermitMasterRepository : IMongoRepository<PermitMasterEntity>
{
    Task<IReadOnlyCollection<PermitMasterEntity>> GetByAssetIdAsync(string assetId, CancellationToken cancellationToken = default);

    Task<IReadOnlyCollection<PermitMasterEntity>> GetByJobIdAsync(string jobId, CancellationToken cancellationToken = default);

    /// <summary>sortBy: permitNo (default, newest first), permitTitle, permitType, category, jobOrderNo, location, validFrom, validTo, status, compliance, createdAt.</summary>
    Task<(IReadOnlyList<PermitMasterEntity> Items, long Total)> SearchAsync(
        PermitQuery query, string? sortBy, bool? descending, int page, int pageSize, CancellationToken cancellationToken = default);

    /// <summary>The cards; every filter applies except Status. Expiring = Active and ending within 7 days.</summary>
    Task<PermitSummary> GetSummaryAsync(PermitQuery query, CancellationToken cancellationToken = default);

    Task<PermitFilterOptions> GetFilterOptionsAsync(string? clientId, CancellationToken cancellationToken = default);

    /// <summary>PRM-{year}-NNNN, numbered after the highest of that year (deleted permits count).</summary>
    Task<string> GetNextPermitNoAsync(string? clientId, int year, CancellationToken cancellationToken = default);

    Task<bool> PermitNoExistsAsync(string? clientId, string permitNo, string? excludeId, CancellationToken cancellationToken = default);

    Task<bool> SoftDeleteAsync(string id, string? deletedBy, CancellationToken cancellationToken = default);

    Task<long> SoftDeleteManyAsync(IReadOnlyCollection<string> ids, string? clientId, string? deletedBy, CancellationToken cancellationToken = default);
}
