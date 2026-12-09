namespace A360.MovementCustody.Api.Reservations;

/// <summary>
/// Runs <see cref="ReservationOperations.RunAsync"/> every WorkerIntervalSeconds: automatic check-outs at the start of
/// a booked period, automatic check-ins at its end, and closing reservations whose time has passed.
/// </summary>
public sealed class ReservationWorker(
    IServiceScopeFactory scopeFactory,
    ReservationSettings settings,
    ILogger<ReservationWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!settings.WorkerEnabled)
        {
            logger.LogInformation("Reservation worker is disabled (Reservation:WorkerEnabled).");
            return;
        }

        var interval = TimeSpan.FromSeconds(Math.Max(10, settings.WorkerIntervalSeconds));
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopeFactory.CreateScope();
                await scope.ServiceProvider.GetRequiredService<ReservationOperations>().RunAsync(stoppingToken);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(exception, "Reservation update failed; retrying in {Interval}.", interval);
            }

            try
            {
                await Task.Delay(interval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }
}
