using HighSaber.Server.Data;

namespace HighSaber.Server.Community;

/// <summary>Writes down what changes among the clans: who joins and leaves, who takes maps from whom, and who passes whom.</summary>
public sealed class ClanNews(Store store, Clans clans, TimeProvider time, ILogger<ClanNews> log) : BackgroundService
{
    static readonly TimeSpan Every = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try { Look(); }
            catch (Exception e) when (e is not OperationCanceledException) { log.LogWarning(e, "The clans' changes couldn't be written down"); }
            await Task.Delay(Every, time, stop);
        }
    }

    /// <summary>Compares the clans with the last time. The first time there is nothing to compare with, so nothing has happened.</summary>
    public List<ClanEvent> Look()
    {
        var now = clans.All().Select(c => new ClanSeen(c.Id, c.Tag, c.Name, c.Color, c.Leader, c.Rank, [.. store.Members(c.Id).Order()])).ToList();
        var songs = clans.Maps().Values;
        var maps = songs.Where(m => m.Holder != null).ToDictionary(m => m.Difficulty, m => m.Holder!.Value);
        // Ranked maps that nobody in a clan has played aren't in there
        var before = store.ClansSeen();
        var events = before is { } old ? Compare(old.Clans, old.Maps, now, maps, time.GetUtcNow().ToUnixTimeSeconds(), id => store.GetDifficulty(id)?.Song.Name ?? "") : [];
        if (before == null || events.Count > 0 || Differs(before.Value.Clans, now) || !Same(before.Value.Maps, maps)) store.SeeClans(now, maps, events);
        return events;
    }

    static bool Same(Dictionary<long, long> a, Dictionary<long, long> b) => a.Count == b.Count && a.All(m => b.TryGetValue(m.Key, out long holder) && holder == m.Value);
    static bool Differs(List<ClanSeen> a, List<ClanSeen> b) => a.Count != b.Count || a.Zip(b).Any(p => p.First with { Players = p.Second.Players } != p.Second || !p.First.Players.SequenceEqual(p.Second.Players));

    /// <summary>What lies between two looks. Maps are told together, one line for each clan that took some from another.</summary>
    public static List<ClanEvent> Compare(List<ClanSeen> before, Dictionary<long, long> heldBefore, List<ClanSeen> now, Dictionary<long, long> held, long at, Func<long, string> songOf)
    {
        var events = new List<ClanEvent>();
        void Add(string kind, ClanSeen c, long player = 0, string other = "", int count = 0, string song = "") => events.Add(new(0, at, kind, c.Id, c.Tag, c.Name, c.Color, player, "", other, count, song));
        var old = before.ToDictionary(c => c.Id);
        var here = now.ToDictionary(c => c.Id);
        foreach (var gone in before.Where(c => !here.ContainsKey(c.Id))) Add("ended", gone);
        foreach (var clan in now)
        {
            if (!old.TryGetValue(clan.Id, out var was)) { Add("started", clan, clan.Leader); continue; }
            foreach (long player in clan.Players.Except(was.Players)) Add("joined", clan, player);
            foreach (long player in was.Players.Except(clan.Players)) Add("left", clan, player);
            if (clan.Leader != was.Leader) Add("leader", clan, clan.Leader);
        }
        // A clan that is gone had its maps taken by nobody in particular
        foreach (var group in held.Where(m => heldBefore.GetValueOrDefault(m.Key) != m.Value && here.ContainsKey(m.Value)).GroupBy(m => (Clan: m.Value, From: heldBefore.GetValueOrDefault(m.Key))).OrderBy(g => g.Key.Clan).ThenBy(g => g.Key.From))
            Add("took", here[group.Key.Clan], other: here.GetValueOrDefault(group.Key.From)?.Tag ?? "", count: group.Count(), song: songOf(group.Min(m => m.Key)));
        foreach (var group in heldBefore.Where(m => !held.ContainsKey(m.Key) && here.ContainsKey(m.Value)).GroupBy(m => m.Value).OrderBy(g => g.Key))
            Add("lost", here[group.Key], count: group.Count(), song: songOf(group.Min(m => m.Key)));
        // Only clans that were there before can have been passed
        foreach (var clan in now.Where(c => old.ContainsKey(c.Id)))
            foreach (var passed in now.Where(c => old.ContainsKey(c.Id) && c.Rank > clan.Rank && old[c.Id].Rank < old[clan.Id].Rank)) Add("overtook", clan, other: passed.Tag, count: clan.Rank);
        return events;
    }

    /// <summary>One event as a sentence, without the clan it is about.</summary>
    public static string Say(ClanEvent e) => e.Kind switch
    {
        "started" => e.Player == "" ? "was started" : $"was started by {e.Player}",
        "ended" => "was closed",
        "joined" => $"{e.Player} joined",
        "left" => $"{e.Player} left",
        "leader" => $"{e.Player} leads it now",
        "took" => (e.Count == 1 ? $"took {(e.Song == "" ? "a map" : e.Song)}" : $"took {e.Count} maps") + (e.Other == "" ? "" : $" from {e.Other}"),
        "lost" => e.Count == 1 ? $"no longer holds {(e.Song == "" ? "a map" : e.Song)} alone" : $"no longer holds {e.Count} maps alone",
        "overtook" => $"passed {e.Other} and is #{e.Count} now",
        _ => e.Kind,
    };
}
