using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace HighSaber.Server.Bot;

/// <summary>Links that lead from Discord to the website, where whoever is signed in says that the Discord account is theirs. Each works once, for ten minutes.</summary>
public sealed class DiscordLogins(TimeProvider time)
{
    static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);
    const int MostWaiting = 2000;

    public sealed record Waiting(string Discord, string Name, DateTimeOffset Until);
    readonly ConcurrentDictionary<string, Waiting> waiting = new();

    /// <summary>Null when too many are on their way.</summary>
    public string? Start(string discord, string name)
    {
        var now = time.GetUtcNow();
        foreach (var old in waiting.Where(w => w.Value.Until < now || w.Value.Discord == discord)) waiting.TryRemove(old.Key, out _);
        if (waiting.Count >= MostWaiting) return null;
        string code = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(20));
        waiting[code] = new(discord, name, now + Lifetime);
        return code;
    }

    public Waiting? Find(string? code) => code != null && waiting.TryGetValue(code, out var found) && found.Until >= time.GetUtcNow() ? found : null;
    public Waiting? Take(string? code) => Find(code) != null && waiting.TryRemove(code!, out var found) ? found : null;
}
