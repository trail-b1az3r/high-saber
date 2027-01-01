using System.Net;

namespace HighSaber.Server.Accounts;

/// <summary>How much somebody may ask of the server in a minute.</summary>
public sealed class RequestLimitOptions
{
    /// <summary>For visitors, by internet address.</summary>
    public int Visitors { get; set; } = 10;
    /// <summary>For whoever is signed in or has a linked headset, by account.</summary>
    public int Players { get; set; } = 35;
    /// <summary>Opening a page asks for several things at once, and that is one request: this many calls at most, within so many seconds. 1 counts every call.</summary>
    public int Calls { get; set; } = 12;
    public double Seconds { get; set; } = 4;
}

/// <summary>Counts the requests of the last minute. Only in memory: nothing about addresses is stored.</summary>
public sealed class RequestLimits(TimeProvider time, RequestLimitOptions options)
{
    static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);
    sealed class Asked { public readonly Queue<DateTimeOffset> Began = new(); public DateTimeOffset Last; public int Calls; }
    readonly Dictionary<string, Asked> seen = [];
    DateTimeOffset cleaned;

    /// <summary>Counts one more call, unless that is too many. Then Wait says how long until the next.</summary>
    public (int Most, int Left, TimeSpan? Wait) Take(string who, bool player)
    {
        var now = time.GetUtcNow();
        int most = player ? options.Players : options.Visitors;
        lock (seen)
        {
            if (now - cleaned > Minute)
            {
                cleaned = now;
                foreach (string old in seen.Where(s => now - s.Value.Last > Minute).Select(s => s.Key).ToList()) seen.Remove(old);
            }
            if (!seen.TryGetValue(who, out var asked)) seen[who] = asked = new();
            while (asked.Began.TryPeek(out var first) && now - first >= Minute) asked.Began.Dequeue();
            if (asked.Calls > 0 && asked.Calls < options.Calls && now - asked.Last < TimeSpan.FromSeconds(options.Seconds)) asked.Calls++;
            else if (asked.Began.Count >= most) return (most, 0, asked.Began.TryPeek(out var next) ? next + Minute - now : Minute);
            else { asked.Began.Enqueue(now); asked.Last = now; asked.Calls = 1; }
            return (most, most - asked.Began.Count, null);
        }
    }

    /// <summary>Pictures come by the dozen and are kept by the browser. Discord asks for everybody there from a few addresses. The rest are the countdown, the servers among themselves, and the waiting while somebody signs in or links a headset.</summary>
    public static bool Counts(string path) => path.StartsWith("/api/", StringComparison.OrdinalIgnoreCase)
        && !(path.EndsWith("/picture", StringComparison.OrdinalIgnoreCase) || path.EndsWith("/banner", StringComparison.OrdinalIgnoreCase) || path.EndsWith("/callback", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("/api/link/", StringComparison.OrdinalIgnoreCase) && !path.EndsWith("/approve", StringComparison.OrdinalIgnoreCase) || path.StartsWith("/api/relay", StringComparison.OrdinalIgnoreCase)
            || path.ToLowerInvariant() is "/api/release" or "/api/ping" or "/api/moving" or "/api/discord/interactions");

    /// <summary>One home has a whole block of the newer addresses, and can take a new one for every call.</summary>
    public static string Home(string address) => IPAddress.TryParse(address, out var ip) && ip is { AddressFamily: System.Net.Sockets.AddressFamily.InterNetworkV6, IsIPv4MappedToIPv6: false }
        ? Convert.ToHexString(ip.GetAddressBytes().AsSpan(0, 8)) : address;
}
