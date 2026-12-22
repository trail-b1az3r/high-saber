using HighSaber.Server.Data;

namespace HighSaber.Server.Scores;

public sealed class StorageOptions
{
    /// <summary>For the replays of one player, in MB. 0: no limit.</summary>
    public int PerPlayerMB { get; set; } = 500;
    /// <summary>For all replays, in GB. 0: as much as the disk has.</summary>
    public double TotalGB { get; set; } = 50;
    /// <summary>What stays free on the disk whatever the total says, in GB.</summary>
    public double KeepFreeGB { get; set; } = 5;
}

/// <summary>In bytes. Limit 0: none.</summary>
public sealed record StorageShare(long Used, long Limit);
public sealed record StorageUser(long Id, string Name, long Bytes);
/// <summary>Copies: replays fetched from BeatLeader, which nobody's share counts. Left: what still fits.</summary>
public sealed record StorageOverview(long Used, long Total, long Left, long Copies, int Users, List<StorageUser> Largest);

/// <summary>Knows how much room replays take, and makes room when a player's share is used up.</summary>
public sealed class StorageService(Store store, ReplayFiles files, StorageOptions options, TimeProvider time, ILogger<StorageService> log)
{
    static readonly TimeSpan Fresh = TimeSpan.FromSeconds(20);
    readonly Lock reading = new(), clearing = new();
    (DateTimeOffset At, Dictionary<long, long> Players, long Copies)? known;

    long Limit => options.PerPlayerMB * 1024L * 1024;

    (Dictionary<long, long> Players, long Copies) Read()
    {
        lock (reading)
        {
            if (known is { } old && time.GetUtcNow() - old.At < Fresh) return (old.Players, old.Copies);
            var owners = store.Owners();
            var players = new Dictionary<long, long>();
            long copies = 0;
            foreach (var (score, bytes) in files.Sizes())
            {
                if (!owners.TryGetValue(score, out var owner)) continue;
                if (owner.Imported) copies += bytes;
                else players[owner.Player] = players.GetValueOrDefault(owner.Player) + bytes;
            }
            known = (time.GetUtcNow(), players, copies);
            return (players, copies);
        }
    }

    void Forget() { lock (reading) known = null; }

    public StorageShare ShareOf(long player) => new(Read().Players.GetValueOrDefault(player), Limit);

    public StorageOverview Overview(int count)
    {
        var (players, copies) = Read();
        long used = players.Values.Sum() + copies, free = Math.Max(0, files.FreeOnDisk() - (long)(options.KeepFreeGB * 1024 * 1024 * 1024));
        long left = options.TotalGB > 0 ? Math.Clamp((long)(options.TotalGB * 1024 * 1024 * 1024) - used, 0, free) : free;
        return new(used, used + left, left, copies, players.Count, [.. players.OrderByDescending(p => p.Value).Take(count).Select(p => new StorageUser(p.Key, store.NameOf(p.Key) ?? "", p.Value))]);
    }

    /// <summary>
    /// Makes room for a new recording: first the player's oldest attempts go, then the recordings of runs they have beaten. Scores always stay.
    /// False when only best scores are left and it still doesn't fit.
    /// </summary>
    public bool MakeRoom(long player, long bytes, long keep)
    {
        if (Limit == 0) return true;
        lock (clearing)
        {
            long used = files.SizeOf(store.Owners().Where(o => o.Value.Player == player && !o.Value.Imported && o.Key != keep).Select(o => o.Key));
            if (used + bytes <= Limit) return true;
            int gone = 0;
            foreach (long score in store.Spare(player))
            {
                if (used + bytes <= Limit) break;
                if (score == keep || files.SizeOf([score]) is not (> 0 and var size)) continue;
                files.Delete(score);
                used -= size;
                gone++;
            }
            Forget();
            if (gone > 0) log.LogInformation("Removed {Count} old recordings of player {Player} to make room", gone, player);
            return used + bytes <= Limit;
        }
    }
}
