namespace HighSaber.Server.Maps;

/// <summary>
/// Keeps map downloads used by replay viewers for a week after their most recent view.
/// Only cached BeatSaver map folders are removed; score rows and BSRP/BSOR replay files are untouched.
/// </summary>
public sealed class MapCacheCleaner(IMapSource maps, TimeProvider time, ILogger<MapCacheCleaner> log) : BackgroundService
{
    static readonly TimeSpan Keep = TimeSpan.FromDays(7);
    static readonly TimeSpan CheckEvery = TimeSpan.FromHours(6);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                int removed = await maps.PruneWatchedBeforeAsync(time.GetUtcNow() - Keep, stoppingToken);
                if (removed > 0) log.LogInformation("Removed {Count} map cache folders not watched for at least seven days", removed);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception e) { log.LogWarning(e, "Map cache cleanup failed; it will be tried again"); }

            try { await Task.Delay(CheckEvery, time, stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
        }
    }
}
