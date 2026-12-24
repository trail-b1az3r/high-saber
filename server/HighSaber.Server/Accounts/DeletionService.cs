using HighSaber.Server.Community;
using HighSaber.Server.Data;
using HighSaber.Server.Maps;
using HighSaber.Server.Scores;

namespace HighSaber.Server.Accounts;

/// <summary>
/// Deletes accounts. The name goes at once and the player is signed out everywhere; replays, pictures, presets and all else but the scores
/// go when the next monthly batch begins. Until then, signing in with a connected Steam account brings the account back.
/// </summary>
public sealed class DeletionService(Store store, PasswordService passwords, ReplayFiles files, ClipService clips, SaberFiles sabers, AvatarFiles avatars, Profiles profiles, Clans clans, BeatLeaderOptions accounts, TimeProvider time, ILogger<DeletionService> log) : BackgroundService
{
    static readonly TimeSpan Look = TimeSpan.FromMinutes(1);

    /// <param name="typed">The name, a backslash and the password. Only the name for an account without a password.</param>
    public async Task<(int Status, string? Problem)> LeaveAsync(long player, string? typed)
    {
        if (player == accounts.Owner) return (403, "This server belongs to this account, so it can't be deleted.");
        string name = store.NameOf(player) ?? "";
        bool secured = store.HasPassword(player);
        typed ??= "";
        string start = secured ? name + "\\" : name;
        if (secured ? !typed.StartsWith(start, StringComparison.OrdinalIgnoreCase) : !typed.Trim().Equals(name, StringComparison.OrdinalIgnoreCase))
            return (400, secured ? "Type your username, a backslash and your password." : "This isn't your username.");
        if (secured)
        {
            var (_, status, problem) = await passwords.SignInAsync(name, typed[start.Length..], "delete:" + player);
            if (problem != null) return (status, status == 403 ? "The password is wrong." : problem);
        }
        store.Leave(player);
        clans.Forget();
        log.LogInformation("Player {Player} deleted their account", player);
        return (200, null);
    }

    protected override async Task ExecuteAsync(CancellationToken stopping)
    {
        while (!stopping.IsCancellationRequested)
        {
            try { foreach (long player in store.DueDeletions(RequestService.MonthOf(time, 0).ToUnixTimeSeconds())) Erase(player); }
            catch (Exception e) { log.LogError(e, "A deleted account could not be removed"); }
            await Task.Delay(Look, stopping);
        }
    }

    internal void Erase(long player)
    {
        foreach (long score in store.ScoreIdsOf(player))
        {
            files.Delete(score);
            File.Delete(clips.VideoOf(score));
            File.Delete(clips.PosterOf(score));
        }
        sabers.RemoveAll(player);
        avatars.RemoveAll(player);
        foreach (string kind in new[] { Profiles.Picture, Profiles.Banner }) profiles.Erase(player, kind);
        if (store.LedBy(player) is { } clan)
        {
            // The one who is in it the longest leads it from now on
            if (store.NextLeader(clan) is { } next) store.SetLeader(clan, next);
            else { profiles.RemoveClanPicture(clan); store.DeleteClan(clan); }
        }
        // Last, so that all of this is tried again when something fails
        store.Erase(player);
        clans.Forget();
        log.LogInformation("Everything but the scores of player {Player} was removed with the batch", player);
    }
}
