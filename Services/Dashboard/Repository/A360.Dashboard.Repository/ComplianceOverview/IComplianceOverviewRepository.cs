namespace A360.Dashboard.Repository.ComplianceOverview;

/// <summary>
/// Read-only access to the records behind the Compliance Overview dashboard: the client's records and those shared by every
/// client (no client_id); a null client reads everything. Deleted, cancelled and draft records are left out.
/// </summary>
public interface IComplianceOverviewRepository
{
    /// <summary>Everything assessed since <paramref name="sinceUtc"/>, plus every obligation not met yet.</summary>
    Task<IReadOnlyList<ComplianceItem>> GetItemsAsync(string? clientId, DateTime sinceUtc, CancellationToken cancellationToken = default);

    /// <summary>People's certificates, asset certificates and permits, and work permits in force or lapsed.</summary>
    Task<IReadOnlyList<ComplianceCertificate>> GetCertificatesAsync(string? clientId, DateTime nowUtc, CancellationToken cancellationToken = default);
}
