using System.Collections.Concurrent;
using System.Security.Cryptography;
using HighSaber.Server.Data;

namespace HighSaber.Server;

/// <summary>Links a headset to a player: it shows a code, the PC's owner types it on the website.</summary>
public sealed class LinkService(Store store, TimeProvider time)
{
    static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);
    const int MostWaiting = 100;
    // No letters that look like others
    const string Letters = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";

    sealed class Waiting { public required string Code; public DateTimeOffset Until; public string? Token; public string? Name; }

    readonly ConcurrentDictionary<string, Waiting> waiting = new();

    /// <summary>Null when too many headsets wait at once.</summary>
    public (string Code, string Poll)? Start()
    {
        foreach (var old in waiting.Where(w => w.Value.Until < time.GetUtcNow())) waiting.TryRemove(old.Key, out _);
        if (waiting.Count >= MostWaiting) return null;
        string code = RandomNumberGenerator.GetString(Letters, 6), poll = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        waiting[poll] = new() { Code = code, Until = time.GetUtcNow() + Lifetime };
        return (code, poll);
    }

    /// <summary>False when no headset waits with this code.</summary>
    public bool Approve(string code, string name) => Approve(code, () => (store.LinkPlayer(name).Token, name));

    /// <summary>For a player who has signed in on the website.</summary>
    public bool Approve(string code, long player) => Approve(code, () => (store.AddToken(player), store.NameOf(player)!));

    bool Approve(string code, Func<(string Token, string Name)> link)
    {
        code = code.Trim().ToUpperInvariant();
        var found = waiting.Values.FirstOrDefault(w => w.Code == code && w.Until >= time.GetUtcNow());
        if (found == null) return false;
        lock (found)
        {
            if (found.Token != null) return false;
            (found.Token, found.Name) = link();
            return true;
        }
    }

    /// <summary>Known: the code is still valid. The token is handed out once.</summary>
    public (bool Known, string? Token, string? Name) Poll(string poll)
    {
        if (!waiting.TryGetValue(poll, out var found) || found.Until < time.GetUtcNow()) return (false, null, null);
        lock (found)
        {
            if (found.Token != null) waiting.TryRemove(poll, out _);
            return (true, found.Token, found.Name);
        }
    }
}
