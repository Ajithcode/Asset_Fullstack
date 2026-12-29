namespace A360.Dashboard.Repository.AlertsNotifications;

/// <summary>
/// Read-only access to the alerts and notifications only the Alerts &amp; Notifications dashboard needs: the client's records and
/// those shared by every client (no client_id); a null client reads everything. Deleted records are left out.
/// </summary>
public interface IAlertsNotificationsRepository
{
    /// <summary>IoT alerts raised since <paramref name="sinceUtc"/>, plus every older one that is not resolved.</summary>
    Task<IReadOnlyList<RaisedIoTAlert>> GetIoTAlertsAsync(string? clientId, DateTime sinceUtc, CancellationToken cancellationToken = default);

    /// <summary>
    /// What the Notification Engine and the Notifications service sent in [from, to), each notification once: an in-app one the
    /// engine hands to the Notifications service is only counted in the engine's log. Test messages are left out.
    /// </summary>
    Task<IReadOnlyList<SentNotification>> GetNotificationsAsync(string? clientId, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default);
}
