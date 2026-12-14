namespace A360.SharedPlatform.Api.IntegrationEngine.ThirdPartySystems;

/// <summary>Checks whether systems answer, keeps their health on record and tells people when one goes down.</summary>
public sealed class IntegrationHealthMonitor(
    IntegrationSystemRepository systems, IntegrationHttp http, IntegrationNotifier notifier, IntegrationEngineSettings settings, TimeProvider? clock = null)
{
    private DateTime Now() => (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;

    public async Task<IntegrationResponse> CheckAsync(IntegrationSystem system, string trigger, CancellationToken cancellationToken)
    {
        var response = await http.CheckAsync(system, new IntegrationCall(trigger, system.Code, system.ClientId), cancellationToken);
        var now = Now();
        system.LastCheckAt = now;
        system.LastCheckOk = response.Success;
        system.LastLatencyMs = response.DurationMs;
        system.LastCheckMessage = response.Success ? $"{response.StatusCode} in {response.DurationMs} ms" : IntegrationText.Cut(response.Error, 500);
        if (response.Success)
        {
            system.ConsecutiveFailures = 0;
            system.DownSince = null;
        }
        else
        {
            system.ConsecutiveFailures++;
            system.DownSince ??= now;
        }

        await systems.SaveHealthAsync(system, cancellationToken);
        if (!response.Success && system.ConsecutiveFailures == Math.Max(1, settings.DownAfterFailures))
        {
            await notifier.SystemDownAsync(system, now, cancellationToken);
        }

        return response;
    }

    /// <summary>Checks the systems whose turn it is; returns how many were checked and how many failed.</summary>
    public async Task<(int Checked, int Failed)> CheckDueAsync(CancellationToken cancellationToken)
    {
        var due = await systems.DueForCheckAsync(Now().AddMinutes(-Math.Max(1, settings.HealthCheckMinutes)), 20, cancellationToken);
        var failed = 0;
        foreach (var system in due)
        {
            if (!(await CheckAsync(system, IntegrationTriggers.Health, cancellationToken)).Success) failed++;
        }

        return (due.Count, failed);
    }
}
