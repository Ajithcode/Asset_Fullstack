
using WorkflowApprovalTaskEntity = A360.Workflows.Domain.Entities.WorkflowApprovalTask;
using A360.Repository.Repositories;

namespace A360.Workflows.Repository.Repositories;

public interface IWorkflowApprovalTaskRepository : IMongoRepository<WorkflowApprovalTaskEntity>
{
    Task<IReadOnlyCollection<WorkflowApprovalTaskEntity>> GetByAssignedToAsync(string assignedTo, CancellationToken cancellationToken = default);

    /// <summary>Applies a module's approval state: one task per level, kept only when <paramref name="sync"/> is newer.</summary>
    Task<int> SyncFromSourceAsync(A360.Domain.Workflows.ApprovalSyncRequest sync, CancellationToken cancellationToken = default);

    /// <summary>Pending tasks for a user: named for them, or for one of their roles (all pending with <paramref name="everything"/>).</summary>
    Task<IReadOnlyCollection<WorkflowApprovalTaskEntity>> GetPendingForAsync(
        string? userName, IReadOnlyCollection<string> roles, bool everything, string? clientId, CancellationToken cancellationToken = default);
}
