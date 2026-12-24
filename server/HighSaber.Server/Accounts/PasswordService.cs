using System.Collections.Concurrent;
using System.Security.Cryptography;
using HighSaber.Server.Data;

namespace HighSaber.Server.Accounts;

/// <summary>What a new account may do until it has played enough. Accounts with Steam or BeatLeader have none of these limits.</summary>
public sealed class NewAccountOptions
{
    /// <summary>With more pp than this, an account made here is like any other.</summary>
    public double FreeAbovePp { get; set; } = 1700;
    public int ScoresPerHour { get; set; } = 20;
    public int AttemptsPerHour { get; set; } = 20;
    public int RequestsPerDay { get; set; } = 3;
    /// <summary>How many accounts can be made from one internet address in a day, and from everywhere in an hour.</summary>
    public int PerAddress { get; set; } = 3;
    public int PerHour { get; set; } = 60;
}

/// <summary>Counts what somebody did in the last while. Only in memory: nothing about addresses is stored.</summary>
public sealed class RateLimits(TimeProvider time)
{
    readonly ConcurrentDictionary<string, Queue<DateTimeOffset>> seen = new();
    DateTimeOffset cleaned;

    /// <summary>Counts one more, unless that is too many. Then: how long until the next.</summary>
    public TimeSpan? Take(string what, int most, TimeSpan within)
    {
        var now = time.GetUtcNow();
        lock (seen)
        {
            if (now - cleaned > TimeSpan.FromHours(1))
            {
                cleaned = now;
                foreach (var old in seen.Where(s => s.Value.Count == 0 || now - s.Value.Last() > TimeSpan.FromDays(1)).ToList()) seen.TryRemove(old.Key, out _);
            }
            var times = seen.GetOrAdd(what, _ => new());
            while (times.TryPeek(out var first) && now - first >= within) times.Dequeue();
            if (times.Count >= most) return times.TryPeek(out var next) ? next + within - now : within;
            times.Enqueue(now);
            return null;
        }
    }
}

/// <summary>Accounts of HighSaber's own, with a name and a password.</summary>
public sealed class PasswordService(Store store, RateLimits limits, NewAccountOptions options, ILogger<PasswordService> log)
{
    public const int Shortest = 10, Longest = 200, ShortestName = 3;
    const int Rounds = 600_000, SaltBytes = 16, HashBytes = 32;
    static readonly byte[] NoSalt = new byte[SaltBytes];
    // Hashing is slow on purpose, so only a few at once
    readonly SemaphoreSlim busy = new(2);

    async Task<byte[]> HashAsync(string password, byte[] salt)
    {
        await busy.WaitAsync();
        try { return await Task.Run(() => Rfc2898DeriveBytes.Pbkdf2(password, salt, Rounds, HashAlgorithmName.SHA256, HashBytes)); }
        finally { busy.Release(); }
    }

    internal static string? Wrong(string password) => password.Length is < Shortest or > Longest ? $"Choose a password of {Shortest} to {Longest} characters." : null;
    static string In(TimeSpan wait) => wait.TotalMinutes < 1.5 ? "in a minute" : wait.TotalMinutes < 90 ? $"in {Math.Ceiling(wait.TotalMinutes):F0} minutes" : $"in {Math.Ceiling(wait.TotalHours):F0} hours";

    public async Task<(long? Player, int Status, string? Problem)> SignUpAsync(string? name, string? password, string address)
    {
        name = (name ?? "").Trim();
        password ??= "";
        if (name.Length is < ShortestName or > Profiles.LongestName || !Profiles.IsPlain(name)) return (null, 400, $"Choose a name of {ShortestName} to {Profiles.LongestName} characters.");
        if (Wrong(password) is { } wrong) return (null, 400, wrong);
        if (password.Equals(name, StringComparison.OrdinalIgnoreCase)) return (null, 400, "Choose a password that isn't your name.");
        if (store.IsTaken(name)) return (null, 409, "Someone else already has this name.");
        if ((limits.Take("signup:" + address, options.PerAddress, TimeSpan.FromDays(1)) ?? limits.Take("signup", options.PerHour, TimeSpan.FromHours(1))) is { } wait) return (null, 429, $"Too many accounts were made. Try again {In(wait)}.");
        byte[] salt = RandomNumberGenerator.GetBytes(SaltBytes);
        if (store.AddPasswordPlayer(name, salt, await HashAsync(password, salt)) is not { } player) return (null, 409, "Someone else already has this name.");
        log.LogInformation("Player {Player} made an account here", player);
        return (player, 200, null);
    }

    public async Task<(long? Player, int Status, string? Problem)> SignInAsync(string? name, string? password, string address, bool byEmail = false)
    {
        name = (name ?? "").Trim();
        if (name.Length > 100 || password is not { Length: > 0 and <= Longest }) return (null, 403, "The name or the password is wrong.");
        if ((limits.Take("signin:" + address, 20, TimeSpan.FromMinutes(15)) ?? limits.Take("signin:" + address + ":" + name.ToLowerInvariant(), 8, TimeSpan.FromMinutes(15))) is { } wait) return (null, 429, $"That was tried too often. Try again {In(wait)}.");
        // An address first: somebody could have it as their name
        var known = byEmail && name.Contains('@') && store.PlayerOfEmail(name) is { } mailed ? store.PasswordOf(mailed) : store.PasswordOf(name);
        // As slow for a name that doesn't exist, so that nobody finds out which do
        bool right = CryptographicOperations.FixedTimeEquals(await HashAsync(password, known?.Salt ?? NoSalt), known?.Hash ?? new byte[HashBytes]);
        return known is { } found && right ? (found.Player, 200, null) : (null, 403, "The name or the password is wrong.");
    }

    /// <summary>Whether this is the player's password.</summary>
    public async Task<(int Status, string? Problem)> CheckAsync(long player, string? password)
    {
        var (_, status, problem) = store.HasPassword(player) ? await SignInAsync(store.NameOf(player), password, "change:" + player) : (null, 400, "This account has no password.");
        return (status, status == 403 ? "The password is wrong." : problem);
    }

    public async Task<(int Status, string? Problem)> ChangeAsync(long player, string? old, string? password)
    {
        var (status, problem) = await CheckAsync(player, old);
        if (problem != null) return (status, status == 403 ? "The old password is wrong." : problem);
        if (Wrong(password ?? "") is { } wrong) return (400, wrong);
        await SetAsync(player, password!);
        return (200, null);
    }

    /// <summary>Gives the player this password and signs them out everywhere. Whoever knew the old one is out.</summary>
    public async Task SetAsync(long player, string password)
    {
        byte[] salt = RandomNumberGenerator.GetBytes(SaltBytes);
        store.SetPassword(player, salt, await HashAsync(password, salt));
        store.ForgetEmailLinks(player);
        store.EndSessions(player);
    }

    /// <summary>Whether this player still has the limits of a new account.</summary>
    public bool IsLimited(long player) => store.HasPassword(player) && !store.HasAccount(player) && store.PpOf(player) <= options.FreeAbovePp;

    /// <summary>What a new account did too often, or null.</summary>
    public string? TooOften(long player, string what)
    {
        if (!IsLimited(player)) return null;
        var (most, within) = what switch { "scores" => (options.ScoresPerHour, TimeSpan.FromHours(1)), "attempts" => (options.AttemptsPerHour, TimeSpan.FromHours(1)), _ => (options.RequestsPerDay, TimeSpan.FromDays(1)) };
        return limits.Take($"{what}:{player}", most, within) is { } wait ? $"New accounts can't send this many {what}. Try again {In(wait)}." : null;
    }
}
