namespace A360.Dashboard.Repository.InspectionOverview;

/// <summary>
/// Read-only access to the records behind the Inspection Overview dashboard: the client's records and those shared by every
/// client (no client_id); a null client reads everything. Deleted and cancelled records are left out.
/// </summary>
public interface IInspectionOverviewRepository
{
    /// <summary>Unfinished inspections, plus every one created, due or completed since <paramref name="sinceUtc"/>.</summary>
    Task<IReadOnlyList<OverviewInspection>> GetInspectionsAsync(string? clientId, DateTime sinceUtc, CancellationToken cancellationToken = default);

    /// <summary>Findings raised since <paramref name="sinceUtc"/>, plus every one of the named inspections.</summary>
    Task<IReadOnlyList<OverviewFinding>> GetFindingsAsync(
        string? clientId, DateTime sinceUtc, IReadOnlyCollection<string> inspectionCodes, CancellationToken cancellationToken = default);
}
