namespace A360.Repository.Activity;

public interface IEventLogger
{
    /// <summary>Logs an event performed by the user signed in on the current request (if any).</summary>
    Task LogAsync(
        string entityType,
        string entityId,
        string entityName,
        string action,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Logs an event with extra detail, performed by the user signed in on the current request (if any). Used for
    /// imports and exports: <paramref name="entityName"/> is the job number or file, <paramref name="details"/> the
    /// file name and row counts.
    /// </summary>
    Task LogDetailedAsync(
        string entityType,
        string entityId,
        string entityName,
        string action,
        string? details,
        CancellationToken cancellationToken = default);

    /// <summary>Logs an event performed by an explicitly named user, e.g. during login before a token exists.</summary>
    Task LogAsync(
        string entityType,
        string entityId,
        string entityName,
        string action,
        EventActor performedBy,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Logs an event with the reason for it (rejection, cancellation, override). <paramref name="performedBy"/> null
    /// means the signed-in user. Loggers that keep no reason put it in the details.
    /// </summary>
    Task LogWithReasonAsync(
        string entityType,
        string entityId,
        string entityName,
        string action,
        string? reason,
        string? details = null,
        EventActor? performedBy = null,
        CancellationToken cancellationToken = default) =>
        performedBy is null
            ? LogDetailedAsync(entityType, entityId, entityName, action,
                string.Join(" · ", new[] { details, string.IsNullOrWhiteSpace(reason) ? null : $"Reason: {reason}" }.Where(part => !string.IsNullOrWhiteSpace(part))),
                cancellationToken)
            : LogAsync(entityType, entityId, entityName, action, performedBy, cancellationToken);
}

public static class EventReason
{
    /// <summary>Request header a caller may set to say why it makes a change; recorded on the audit event.</summary>
    public const string Header = "X-A360-Reason";

    public const int MaxLength = 500;
}

public sealed record EventActor(string? RefId, string UserName, string? ClientId = null, string? TenantId = null);
