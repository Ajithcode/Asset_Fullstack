namespace A360.Dashboard.Repository.AssetOverview;

/// <summary>
/// Read-only access to the records behind the Asset Overview dashboard: the client's records and those shared by every client
/// (no client_id); a null client reads everything. Deleted records are left out.
/// </summary>
public interface IAssetOverviewRepository
{
    Task<IReadOnlyList<OverviewAsset>> GetAssetsAsync(string? clientId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<OverviewSite>> GetSitesAsync(string? clientId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<OverviewAssetType>> GetAssetTypesAsync(string? clientId, CancellationToken cancellationToken = default);

    /// <summary>Condition assessments dated before <paramref name="beforeUtc"/>, oldest first.</summary>
    Task<IReadOnlyList<OverviewAssessment>> GetAssessmentsAsync(string? clientId, DateTime beforeUtc, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<OverviewWorkOrder>> GetOpenWorkOrdersAsync(string? clientId, CancellationToken cancellationToken = default);

    /// <summary>How many Asset Documents each asset registration id has.</summary>
    Task<IReadOnlyDictionary<string, int>> CountDocumentsAsync(string? clientId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<OverviewDocument>> GetDocumentsAsync(string? clientId, string registrationId, CancellationToken cancellationToken = default);

    /// <summary>The asset's first uploaded picture (Asset Images); null when it has none.</summary>
    Task<string?> GetImageUrlAsync(string? clientId, string registrationId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<OverviewTag>> GetTagsAsync(string? clientId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<OverviewTagReading>> GetTagReadingsAsync(DateTime sinceUtc, CancellationToken cancellationToken = default);
}
