using ShiftEntity = A360.MasterDataManagement.Domain.Entities.Shift;
using A360.Repository.Repositories;

namespace A360.MasterDataManagement.Repository.Repositories;

public interface IShiftRepository : IMongoRepository<ShiftEntity>
{
    Task<IReadOnlyCollection<ShiftEntity>> SearchAsync(ShiftFilter filter, CancellationToken cancellationToken = default);

    Task<ShiftEntity?> GetByCodeAsync(string code, string? clientId, CancellationToken cancellationToken = default);

    // Only one shift per client is the default: clears the flag on the others.
    Task ClearDefaultAsync(string? clientId, string exceptShiftId, CancellationToken cancellationToken = default);
}

public sealed record ShiftFilter(
    string? Search,
    string? Status,
    string? ShiftTime,
    // A full day name, e.g. "Monday": only shifts that work that day.
    string? WorkingDay,
    string? ClientId,
    // Regular, Flexible, On Call or Rotational. Shifts saved before types existed count as Regular.
    string? ShiftType = null);
