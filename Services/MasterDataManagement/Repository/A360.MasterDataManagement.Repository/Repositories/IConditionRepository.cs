using ConditionEntity = A360.MasterDataManagement.Domain.Entities.Condition;
using A360.Repository.Repositories;

namespace A360.MasterDataManagement.Repository.Repositories;

public interface IConditionRepository : IMongoRepository<ConditionEntity>
{
    /// <summary>All, active and default records, for the cards above the list.</summary>
    Task<(int Total, int Active, int Defaults)> CountAsync(string? clientId, CancellationToken cancellationToken = default);

    /// <summary>Registered assets (Asset service) per condition name, case ignored.</summary>
    Task<IReadOnlyDictionary<string, long>> CountRegisteredAssetsAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyCollection<ConditionEntity>> SearchAsync(ConditionFilter filter, CancellationToken cancellationToken = default);

    Task<ConditionEntity?> GetByCodeAsync(string code, string? clientId, CancellationToken cancellationToken = default);

    // Unsets the default flag on every other condition of the client.
    Task ClearDefaultAsync(string? clientId, string exceptConditionId, CancellationToken cancellationToken = default);
}

public sealed record ConditionFilter(
    string? Search,
    string? Status,
    string? Type,
    bool? DefaultCondition,
    string? ClientId);
