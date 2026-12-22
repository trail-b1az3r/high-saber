using System.Net;
using System.Text.Json;
using HighSaber.Server.Data;

namespace HighSaber.Server.Accounts;

/// <summary>
/// Finds out which imported plays beat an older one, for the graph on a player's page. BeatLeader's list doesn't say it, only each score by
/// itself does. So this asks once per play, slowly and newest first, and remembers the answer.
/// </summary>
public sealed class ImprovementFinder(Store store, IPlayerSource source, ILogger<ImprovementFinder> log) : BackgroundService
{
    static readonly TimeSpan Between = TimeSpan.FromMilliseconds(400), Idle = TimeSpan.FromSeconds(30), AfterTrouble = TimeSpan.FromMinutes(5);

    protected override async Task ExecuteAsync(CancellationToken stopping)
    {
        await Task.Yield();
        while (!stopping.IsCancellationRequested)
        {
            var wait = Idle;
            try
            {
                foreach (string fingerprint in store.UnknownImprovements(50))
                {
                    bool improved = false;
                    try { improved = await source.IsImprovementAsync(fingerprint["BL:".Length..], stopping); }
                    // Hidden ones would otherwise hold up all the others
                    catch (HttpRequestException e) when (e.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) { }
                    store.SetImproved(fingerprint, improved);
                    wait = TimeSpan.Zero;
                    await Task.Delay(Between, stopping);
                }
            }
            catch (Exception e) when (!stopping.IsCancellationRequested && e is HttpRequestException or TaskCanceledException or JsonException)
            {
                log.LogInformation("BeatLeader is asked about improved scores again in {Minutes} minutes: {Reason}", AfterTrouble.TotalMinutes, e.Message);
                wait = AfterTrouble;
            }
            await Task.Delay(wait, stopping);
        }
    }
}
