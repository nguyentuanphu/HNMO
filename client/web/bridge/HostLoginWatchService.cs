/// <summary>
/// Starts the realms which waited for the host's sign-in once it is there (<see cref="GameLauncher.StartRealmsWaitingForHostLoginAsync"/>).
/// It only ever starts; it stops nothing and reads nothing while no realm waits.
/// </summary>
internal sealed class HostLoginWatchService(GameLauncher launcher, ILogger<HostLoginWatchService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                try
                {
                    await launcher.StartRealmsWaitingForHostLoginAsync(stoppingToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "The realms which waited for the host's sign-in could not be started; tried again.");
                }
            }
        }
        catch (OperationCanceledException)
        {
            // stopping
        }
    }
}
