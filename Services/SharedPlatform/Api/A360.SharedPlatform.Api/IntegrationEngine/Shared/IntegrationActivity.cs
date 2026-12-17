namespace A360.SharedPlatform.Api.IntegrationEngine.Shared;

/// <summary>What a system has exchanged lately: when, how many records, and whether its last sync failed.</summary>
public sealed record SystemActivity(DateTime? LastSyncAt, long Records, long Runs, long SucceededRuns, long FailedRuns, long Posted, long PostingFailures, string? FailedJob)
{
    public static readonly SystemActivity None = new(null, 0, 0, 0, 0, 0, 0, null);
}

/// <summary>
/// Gathers, per system, its sync jobs' runs and its ERP connectors' postings over a period, for the screens' "Last Sync",
/// "Data Exchanged" and health figures.
/// </summary>
public sealed class IntegrationActivity(SyncJobRepository jobs, SyncRunRepository runs, ErpConnectorRepository connectors, ErpPostingRepository postings)
{
    public sealed record Snapshot(
        IReadOnlyList<SyncJob> Jobs, IReadOnlyList<ErpConnector> Connectors, IReadOnlyDictionary<string, SyncRunStats> RunsByJob,
        IReadOnlyDictionary<string, ErpPostingStats> PostingsByConnector, IReadOnlyDictionary<string, SystemActivity> BySystem);

    public async Task<Snapshot> LoadAsync(string? clientId, DateTime from, CancellationToken cancellationToken)
    {
        var allJobs = await jobs.SearchAsync(clientId, null, null, null, null, cancellationToken);
        var allConnectors = await connectors.SearchAsync(clientId, null, null, cancellationToken);
        var runStats = (await runs.StatsByJobAsync(clientId, from, null, cancellationToken)).ToDictionary(r => r.JobId);
        var postingStats = (await postings.StatsByConnectorAsync(clientId, from, cancellationToken)).ToDictionary(p => p.ConnectorId);

        var bySystem = new Dictionary<string, SystemActivity>();
        foreach (var systemId in allJobs.Select(j => j.SystemId).Concat(allConnectors.Select(c => c.SystemId)).Distinct())
        {
            var systemJobs = allJobs.Where(j => j.SystemId == systemId).ToList();
            var stats = systemJobs.Select(j => runStats.GetValueOrDefault(j.Id)).OfType<SyncRunStats>().ToList();
            var posts = allConnectors.Where(c => c.SystemId == systemId).Select(c => postingStats.GetValueOrDefault(c.Id)).OfType<ErpPostingStats>().ToList();
            var last = systemJobs.Select(j => j.LastRunAt).Concat(posts.Select(p => p.LastPostedAt)).Max();
            var failedJob = systemJobs.FirstOrDefault(j => j.Status == SyncJobStatus.Active && j.LastRunStatus == SyncRunStatus.Failed);
            bySystem[systemId] = new SystemActivity(
                last, stats.Sum(s => s.Records) + posts.Sum(p => p.Posted), stats.Sum(s => s.Runs), stats.Sum(s => s.Succeeded + s.WithErrors), stats.Sum(s => s.Failed),
                posts.Sum(p => p.Posted), posts.Sum(p => p.Failed), failedJob?.Name);
        }

        return new Snapshot(allJobs, allConnectors, runStats, postingStats, bySystem);
    }

    /// <summary>How a system shows: Inactive, In Progress, Failed (down, or its last sync failed) or Active; with the reason when Failed.</summary>
    public static (string Status, string? Reason) StatusOf(IntegrationSystem system, SystemActivity activity)
    {
        if (system.Status == IntegrationSystemStatus.Inactive) return (IntegrationSystemStatus.Inactive, null);
        if (system.Status == IntegrationSystemStatus.InProgress) return (IntegrationSystemStatus.InProgress, null);
        if (system.DownSince is { } since) return (IntegrationSystemStatus.Failed, $"Unreachable since {since:dd MMM yyyy HH:mm} UTC: {system.LastCheckMessage}");
        if (activity.FailedJob is { } job) return (IntegrationSystemStatus.Failed, $"The last run of {job} failed");
        return (IntegrationSystemStatus.Active, null);
    }
}
