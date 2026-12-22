using HighSaber.Server.Data;
using HighSaber.Server.Maps;

namespace HighSaber.Server.Scores;

/// <summary>Writes down everybody's rank for the graph, and once a day which maps BeatLeader ranks.</summary>
public sealed class DailyService(Store store, IBatchSource source, ReplayFiles files, TimeProvider time, ILogger<DailyService> log) : BackgroundService
{
    static readonly TimeSpan Look = TimeSpan.FromMinutes(30);

    protected override async Task ExecuteAsync(CancellationToken stopping)
    {
        // Starting is busy enough
        await Task.Delay(TimeSpan.FromMinutes(1), stopping);
        var asked = DateTimeOffset.MinValue;
        foreach (long score in files.Sizes().Keys)
        {
            stopping.ThrowIfCancellationRequested();
            // Sent before HighSaber kept these
            if (store.MetricsOf(score) != null) continue;
            try { if (files.Load(score)?[Bsrp.BsrpFile.Bsor] is { } bsor) store.SaveMetrics(score, ScoreService.MetricsOf(ReplayReader.Read(bsor).Statistic)); }
            catch (Exception e) when (e is RejectedException or Bsrp.BsrpException or IOException) { log.LogInformation("The replay of score {Score} can't be measured: {Reason}", score, e.Message); }
        }
        while (!stopping.IsCancellationRequested)
        {
            try
            {
                store.KeepRanks(time.GetUtcNow().ToUnixTimeSeconds() / 86400);
                if (time.GetUtcNow() - asked > TimeSpan.FromDays(1))
                {
                    var maps = await source.GetAsync(BeatLeaderBatches.Before, int.MaxValue, stopping);
                    if (maps.Count > 0) store.SetBeatLeaderRanked(maps);
                    asked = time.GetUtcNow();
                }
            }
            catch (Exception e) when (!stopping.IsCancellationRequested) { log.LogWarning("The daily work goes on later: {Reason}", e.Message); }
            await Task.Delay(Look, stopping);
        }
    }
}
