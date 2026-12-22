using System.Text.Json;
using HighSaber.Server.Data;
using HighSaber.Server.Ratings;

namespace HighSaber.Server.Community;

/// <summary>Starts and Ends without an offset are on this PC's clock.</summary>
public sealed record EventPlan(string Id, string Name, string About, DateTime Starts, DateTime Ends, List<MapRef> Maps);
public sealed record EventPlace(int Rank, long Player, string Name, double Pp, int Cleared, double Accuracy);

/// <summary>Contests over a few maps. Only runs set while an event is on count, and each map counts once with the best of them.</summary>
public sealed class Events(Store store, TimeProvider time, List<EventPlan> plans)
{
    public static List<EventPlan> Read(string file) => File.Exists(file) ? JsonSerializer.Deserialize<List<EventPlan>>(File.ReadAllText(file), JsonSerializerOptions.Web) ?? [] : [];

    long Seconds(DateTime local) => new DateTimeOffset(local, time.LocalTimeZone.GetUtcOffset(local)).ToUnixTimeSeconds();
    public (long Starts, long Ends) TimeOf(EventPlan plan) => (Seconds(plan.Starts), Seconds(plan.Ends));

    public string StateOf(EventPlan plan)
    {
        var (starts, ends) = TimeOf(plan);
        long now = time.GetUtcNow().ToUnixTimeSeconds();
        return now < starts ? "soon" : now < ends ? "on" : "over";
    }

    /// <summary>What is on first, then what comes next, then what is over.</summary>
    public List<EventPlan> All => [.. plans.OrderBy(p => StateOf(p) switch { "on" => 0, "soon" => 1, _ => 2 }).ThenBy(p => StateOf(p) == "over" ? -TimeOf(p).Starts : TimeOf(p).Starts)];
    public EventPlan? Find(string id) => plans.FirstOrDefault(p => p.Id == id);
    public List<Difficulty> MapsOf(EventPlan plan) => [.. plan.Maps.Select(m => store.FindDifficulty(m.Hash, m.Mode, m.Difficulty)).OfType<Difficulty>()];

    public List<EventPlace> Ranking(EventPlan plan)
    {
        var (starts, ends) = TimeOf(plan);
        return [.. store.BestBetween([.. MapsOf(plan).Select(m => m.Id)], starts, ends).GroupBy(s => (s.Player, s.Name))
            .Select(g => (g.Key, Pp: PpV1.PlayerTotal(g.Select(s => s.Pp)), Count: g.Count(), Accuracy: g.Average(s => s.Accuracy)))
            .OrderByDescending(p => p.Pp).ThenByDescending(p => p.Accuracy).ThenBy(p => p.Key.Player).Select((p, i) => new EventPlace(i + 1, p.Key.Player, p.Key.Name, p.Pp, p.Count, p.Accuracy))];
    }
}
