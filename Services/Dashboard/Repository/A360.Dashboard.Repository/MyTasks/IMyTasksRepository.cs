namespace A360.Dashboard.Repository.MyTasks;

// Read-only views of work other services own in the shared database, limited to one person's.

/// <param name="Ids">The person's user ids.</param>
/// <param name="Names">The names work is assigned by: sign-in name, short name and email.</param>
/// <param name="Roles">Role names, in lower case.</param>
public sealed record TaskPerson(string? ClientId, IReadOnlyList<string> Ids, IReadOnlyList<string> Names, IReadOnlyList<string> Roles)
{
    public bool IsNamed(string? name) => name is not null && Names.Contains(name.Trim(), StringComparer.OrdinalIgnoreCase);

    public bool Holds(string? role) => role is not null && Roles.Contains(role.Trim().ToLowerInvariant());

    /// <summary>By user id when the record has one, else by name.</summary>
    public bool Is(string? id, string? name) => id is not null ? Ids.Contains(id) : IsNamed(name);
}

public sealed record PersonalWorkOrder(
    string Id, string? Number, string? Title, string? WorkType, string? AssetId, string? AssetName, string? Site, string? Priority, string? Status, DateTime? Due, DateTime? CompletedAt);

/// <summary>A Task step of the shared workflow engine.</summary>
public sealed record PersonalWorkflowTask(
    string Id, string Number, string Title, string? Module, string? Priority, string? Status, DateTime? Due, DateTime? CompletedAt, string? Link);

public static class ApprovalSources
{
    public const string Disposal = "disposal";
    public const string StatusChange = "status-change";
    public const string Criticality = "criticality";

    /// <summary>Movements, reservations and ownership changes, which the Movement &amp; Custody service keeps in the Workflows list.</summary>
    public const string Movement = "movement";

    /// <summary>An Approval step of the shared workflow engine.</summary>
    public const string Workflow = "workflow";
}

/// <param name="Type">What is asked, e.g. Asset Disposal.</param>
/// <param name="AssetKeys">Registration ids; empty when the record names no asset.</param>
/// <param name="Path">The API path of the record at the service that decides it; null when it cannot be decided there.</param>
public sealed record PersonalApproval(
    string Source, string Id, string? Number, string Type, string? Title, string? Module, IReadOnlyList<string> AssetKeys, string? RequestedBy, DateTime? RequestedAt,
    DateTime? Due, string? Priority, string? Path);

/// <summary>
/// The work and decisions waiting for one person: the client's records and those shared by every client; deleted and
/// cancelled ones are left out.
/// </summary>
public interface IMyTasksRepository
{
    /// <summary>Work orders whose technician is the person: open ones, and those finished since then.</summary>
    Task<IReadOnlyList<PersonalWorkOrder>> GetWorkOrdersAsync(TaskPerson person, DateTime completedSinceUtc, CancellationToken cancellationToken = default);

    /// <summary>Tasks assigned to the person or a role they hold: open ones, and those the person completed since then.</summary>
    Task<IReadOnlyList<PersonalWorkflowTask>> GetWorkflowTasksAsync(TaskPerson person, DateTime completedSinceUtc, CancellationToken cancellationToken = default);

    /// <summary>Requests whose current approval level waits for the person or a role they hold, except those they may not decide themselves.</summary>
    Task<IReadOnlyList<PersonalApproval>> GetApprovalsAsync(TaskPerson person, CancellationToken cancellationToken = default);
}
