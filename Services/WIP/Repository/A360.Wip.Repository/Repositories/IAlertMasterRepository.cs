using A360.Wip.Domain.Entities;

namespace A360.Wip.Repository.Repositories;

/// <summary>A page request of the alerts grid; null / blank parts do not filter.</summary>
public sealed record AlertQuery(
    string? ClientId,
    IReadOnlyCollection<string>? Statuses,
    string? Category,
    string? Severity,
    string? RelatedType,
    string? Location,
    string? Source,
    string? RuleId,
    string? Search,
    DateTime? From,
    DateTime? To,
    string? SortField,
    bool Descending);

public interface IAlertMasterRepository : IWipRepository<AlertMaster>
{
    Task<IReadOnlyCollection<AlertMaster>> GetByAssetIdAsync(string assetId, CancellationToken cancellationToken = default);

    /// <summary>A page of alerts and the total matching.</summary>
    Task<(IReadOnlyList<AlertMaster> Items, long Total)> SearchAsync(AlertQuery query, int page, int pageSize, CancellationToken cancellationToken = default);

    Task<long> CountAsync(AlertQuery query, CancellationToken cancellationToken = default);

    /// <summary>Every alert of the query, unpaged (export, bulk actions).</summary>
    Task<IReadOnlyList<AlertMaster>> FindAllAsync(AlertQuery query, CancellationToken cancellationToken = default);

    /// <summary>For the cards and charts: alerts raised on or after <paramref name="since"/>, plus every unresolved one.</summary>
    Task<IReadOnlyList<AlertMaster>> GetRecentOrOpenAsync(string? clientId, DateTime since, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<string>> GetDistinctLocationsAsync(string? clientId, CancellationToken cancellationToken = default);
}

public interface IAlertRuleRepository : IWipRepository<AlertRule>
{
}

public interface IAlertChannelSettingsRepository
{
    Task<AlertChannelSettings?> GetForClientAsync(string? clientId, CancellationToken cancellationToken = default);

    Task<AlertChannelSettings> SaveAsync(AlertChannelSettings settings, CancellationToken cancellationToken = default);
}
