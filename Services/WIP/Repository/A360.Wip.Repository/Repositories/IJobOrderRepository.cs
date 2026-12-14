using A360.Repository.Repositories;
using A360.Wip.Domain.Entities;

namespace A360.Wip.Repository.Repositories;

/// <summary>
/// Filters of the Job Order (Instance) list. Null or blank values do not filter.
/// Status also accepts "Overdue": open orders whose due date has passed.
/// CreatedTo is inclusive of the whole day.
/// </summary>
public sealed record JobOrderQuery(
    string? ClientId,
    string? Search,
    string? Status,
    string? OperationType,
    string? Category,
    string? TemplateId,
    string? AssetId,
    string? Priority,
    DateTime? CreatedFrom,
    DateTime? CreatedTo);

public sealed record JobOrderSummary(long Total, long NotStarted, long InProgress, long OnHold, long Completed, long Cancelled, long Overdue);

public interface IJobOrderRepository : IMongoRepository<JobOrder>
{
    Task<(IReadOnlyList<JobOrder> Items, long Total)> SearchAsync(
        JobOrderQuery query,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default);

    /// <summary>The status cards. Every filter applies except Status.</summary>
    Task<JobOrderSummary> GetSummaryAsync(JobOrderQuery query, DateTime now, CancellationToken cancellationToken = default);

    Task<JobOrderFilterOptions> GetFilterOptionsAsync(string? clientId, CancellationToken cancellationToken = default);

    /// <summary>The next free Job Order No. of the form JO-NNNNNN (deleted orders count, so numbers are never reused).</summary>
    Task<string> GetNextJobOrderNoAsync(string? clientId, CancellationToken cancellationToken = default);

    Task<bool> JobOrderNoExistsAsync(string? clientId, string jobOrderNo, string? excludeId, CancellationToken cancellationToken = default);

    Task<long> CountOpenByTemplateAsync(string templateId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Open orders (Not Started, In Progress, On Hold) per location key, matched on location_id. Keys are compared
    /// case-insensitively; locations with no open order are left out.
    /// </summary>
    Task<IReadOnlyDictionary<string, long>> CountOpenByLocationAsync(string? clientId, CancellationToken cancellationToken = default);

    /// <summary>The order with this Job Order No. (case ignored), or null.</summary>
    Task<JobOrder?> FindByNoAsync(string? clientId, string jobOrderNo, CancellationToken cancellationToken = default);

    /// <summary>Orders made from these templates that were created on or after <paramref name="since"/> or are still open.</summary>
    Task<IReadOnlyList<JobOrder>> GetByTemplateIdsAsync(
        string? clientId, IReadOnlyCollection<string> templateIds, DateTime since, CancellationToken cancellationToken = default);

    Task<bool> SoftDeleteAsync(string id, string? deletedBy, CancellationToken cancellationToken = default);

    Task<long> SoftDeleteManyAsync(IReadOnlyCollection<string> ids, string? clientId, string? deletedBy, CancellationToken cancellationToken = default);
}

public sealed record JobOrderFilterOptions(
    IReadOnlyList<string> Categories,
    IReadOnlyList<string> OperationTypes,
    IReadOnlyList<string> Locations);
