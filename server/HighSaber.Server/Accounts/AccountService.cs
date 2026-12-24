using HighSaber.Server.Data;

namespace HighSaber.Server.Accounts;

/// <summary>Finds or makes the HighSaber player behind a Steam or BeatLeader account.</summary>
public sealed class AccountService(Store store, IPlayerSource source, ILogger<AccountService> log)
{
    readonly SemaphoreSlim one = new(1);

    /// <param name="current">Who is signed in already: a new account is connected to that player.</param>
    public async Task<long> SignInAsync(string provider, string id, long? current, CancellationToken cancel)
    {
        await one.WaitAsync(cancel);
        try
        {
            if (store.PlayerOfAccount(provider, id) is { } known) return Back(known, provider);
            BeatLeaderPlayer? found;
            string? name;
            try
            {
                found = await source.GetPlayerAsync(id, cancel);
                name = found?.Name is { Length: > 0 } theirs ? theirs : provider == SignIn.Steam ? await source.GetSteamNameAsync(id, cancel) : null;
            }
            // Without an answer the same person could end up as two players
            catch (Exception e) when (e is HttpRequestException or System.Text.Json.JsonException or System.Xml.XmlException || e is TaskCanceledException && !cancel.IsCancellationRequested) { throw new SignInException("unreachable", e.Message); }

            string? beatLeader = found?.Id ?? (provider == SignIn.BeatLeader ? id : null);
            // Someone else's Steam or BeatLeader account isn't a second one of the same person
            if (current is { } now && (Differs(now, provider, id) || beatLeader != null && Differs(now, SignIn.BeatLeader, beatLeader))) current = null;
            long player = (beatLeader != null ? store.PlayerOfAccount(SignIn.BeatLeader, beatLeader) : null) ?? current ?? store.AddPlayer(name ?? "Player");
            Back(player, provider);
            store.AddAccount(provider, id, player);
            if (beatLeader != null) store.AddAccount(SignIn.BeatLeader, beatLeader, player);
            log.LogInformation("Player {Player} connected {Provider}{Linked}", player, provider, provider == SignIn.Steam ? found != null ? ", which is linked to BeatLeader" : ", which isn't linked to BeatLeader" : "");
            return player;
        }
        finally { one.Release(); }
    }

    /// <summary>Only Steam brings a deleted account back.</summary>
    long Back(long player, string provider)
    {
        if (!store.IsLeaving(player)) return player;
        if (provider != SignIn.Steam || !store.Return(player)) throw new SignInException("deleted", $"Player {player} deleted their account");
        log.LogInformation("Player {Player} has their account back", player);
        return player;
    }

    bool Differs(long player, string provider, string id) => store.AccountOf(player, provider) is { } other && other != id;
}
