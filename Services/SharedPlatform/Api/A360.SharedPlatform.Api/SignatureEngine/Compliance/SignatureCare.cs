namespace A360.SharedPlatform.Api.SignatureEngine.Compliance;

/// <summary>Reminds signers and closes requests whose time is up, as each client's Compliance &amp; Settings say (clients that never saved them are left alone).</summary>
public sealed class SignatureCareService(
    SignatureOptionsRepository options, SignatureRequestRepository requests, SignatureRequestService core, ILogger<SignatureCareService> logger)
{
    public async Task<int> ScanAsync(DateTime now, CancellationToken cancellationToken)
    {
        var done = 0;
        foreach (var client in await options.EveryAsync(cancellationToken))
        {
            var days = client.ReminderDays > 0 ? Math.Min(client.ReminderDays, client.ExpiryDays) : client.ExpiryDays;
            foreach (var request in await requests.OpenSinceAsync(client.ClientId, now.AddDays(-days), cancellationToken))
            {
                try
                {
                    if (await core.CareAsync(request.Id, client, now, cancellationToken)) done++;
                }
                catch (PlatformException exception)
                {
                    logger.LogInformation("{Number} is looked at again next time: {Reason}", request.Number, exception.Message);
                }
            }
        }

        return done;
    }
}

public sealed class SignatureCareWorker(IServiceScopeFactory scopes, SignatureEngineSettings settings, ILogger<SignatureCareWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (settings.CareIntervalMinutes > 0 && !stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<SignatureCareService>().ScanAsync(DateTime.UtcNow, stoppingToken);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(exception, "Signature reminders could not be looked at; retrying next run.");
            }

            try
            {
                await Task.Delay(TimeSpan.FromMinutes(settings.CareIntervalMinutes), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }
}
