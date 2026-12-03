namespace Oshpazim.Api.Telegram;

/// <summary>Deletes received update ids older than 7 days (SPEC "Loglar"), at startup and then hourly.</summary>
public sealed class ReceivedUpdateRetention(
    IServiceScopeFactory scopes,
    TimeProvider time,
    ILogger<ReceivedUpdateRetention> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval, time);
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var deleted = await scope.ServiceProvider.GetRequiredService<ReceivedUpdates>()
                    .DeleteOlderThanAsync(time.GetUtcNow() - ReceivedUpdates.Retention, stoppingToken);
                if (deleted > 0)
                {
                    logger.LogInformation("Deleted {Count} received update ids older than 7 days.", deleted);
                }
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(exception, "Received update cleanup failed.");
            }
        }
        while (await WaitAsync(timer, stoppingToken));
    }

    private static async Task<bool> WaitAsync(PeriodicTimer timer, CancellationToken stoppingToken)
    {
        try
        {
            return await timer.WaitForNextTickAsync(stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }
}
