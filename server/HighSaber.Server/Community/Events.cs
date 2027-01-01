using System.Text.Json;
using HighSaber.Server.Data;
using HighSaber.Server.Ratings;
using HighSaber.Server.Scores;

namespace HighSaber.Server.Community;

/// <summary>Starts and Ends without an offset are on this PC's clock. Without Ends, an event takes scores for 31 days.</summary>
/// <summary>Picture: the name of a PNG in the folder EventPictures beside events.json. Null for one made of the covers of its maps.</summary>
public sealed record EventPlan(string Id, string Name, string About, DateTime Starts, DateTime? Ends, List<MapRef> Maps, Made? Made = null, string? Picture = null);
/// <summary>For taking part. Rank: 1 to 5 once the event is over, otherwise null.</summary>
public sealed record Award(string Event, string Name, int? Rank);
public sealed record EventPlace(int Rank, long Player, string Name, double Pp, int Cleared, double Accuracy);

/// <summary>Contests over a few maps, each with its own leaderboard. A run in one counts for pp and everywhere else once the event is over. Only runs that began and came here while an event is on count, whatever the map had before, and each map counts once with the best of them.</summary>
public sealed class Events(Store store, TimeProvider time, List<EventPlan> fixedPlans)
{
    /// <summary>Those that come with the server, and those made on the website.</summary>
    List<EventPlan> Plans => [.. fixedPlans, .. store.AllMade(Made.Event).Select(m => new EventPlan(m.Slug, m.Title, m.Text, Local(m.At, time), null, m.Maps, m))];
    public static List<EventPlan> Read(string file) => File.Exists(file) ? JsonSerializer.Deserialize<List<EventPlan>>(File.ReadAllText(file), JsonSerializerOptions.Web) ?? [] : [];

    public const int Days = 31, Winners = 5;

    public long Seconds(DateTime local) => new DateTimeOffset(local, time.LocalTimeZone.GetUtcOffset(local)).ToUnixTimeSeconds();
    static DateTime Local(long at, TimeProvider time) => TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeSeconds(at), time.LocalTimeZone).DateTime;
    public (long Starts, long Ends) TimeOf(EventPlan plan) => plan.Made is { } made ? (made.At, EndOf(made.At, time)) : (Seconds(plan.Starts), Seconds(plan.Ends ?? plan.Starts.AddDays(Days)));
    /// <summary>At the same time of day, also when the clocks change in between.</summary>
    public static long EndOf(long starts, TimeProvider time)
    {
        var end = Local(starts, time).AddDays(Days);
        return new DateTimeOffset(end, time.LocalTimeZone.GetUtcOffset(end)).ToUnixTimeSeconds();
    }

    public string StateOf(EventPlan plan)
    {
        var (starts, ends) = TimeOf(plan);
        long now = time.GetUtcNow().ToUnixTimeSeconds();
        return now < starts ? "soon" : now < ends ? "on" : "over";
    }

    /// <summary>What is on first, then what comes next, then what is over.</summary>
    public List<EventPlan> All => [.. Plans.OrderBy(p => StateOf(p) switch { "on" => 0, "soon" => 1, _ => 2 }).ThenBy(p => StateOf(p) == "over" ? -TimeOf(p).Starts : TimeOf(p).Starts)];
    public EventPlan? Find(string id) => Plans.FirstOrDefault(p => p.Id == id);
    /// <summary>The event a map is in, unless that is over. One that is on goes first.</summary>
    public EventPlan? With(Difficulty map) => All.FirstOrDefault(p => StateOf(p) != "over" && Has(p, map));
    /// <summary>The events that count runs on this map now.</summary>
    public IEnumerable<EventPlan> On(Difficulty map) => Plans.Where(p => StateOf(p) == "on" && Has(p, map));
    static bool Counts((long Starts, long Ends) time, long setAt, long playedAt) => setAt >= time.Starts && setAt < time.Ends && (playedAt == 0 || playedAt >= time.Starts);
    /// <summary>The event a run belongs to that is still on. Of several, the one that ends last.</summary>
    public EventPlan? HolderOf(Difficulty map, long setAt, long playedAt) => On(map).Where(p => Counts(TimeOf(p), setAt, playedAt)).MaxBy(p => TimeOf(p).Ends);
    /// <summary>When a run counts outside of its event. 0: at once.</summary>
    public long HeldUntil(Difficulty map, long setAt, long playedAt) => HolderOf(map, setAt, playedAt) is { } plan ? TimeOf(plan).Ends : 0;
    /// <summary>Lets go of the runs whose event was deleted or has no such map anymore.</summary>
    public void Release()
    {
        foreach (var run in store.Held())
            if (HeldUntil(store.GetDifficulty(run.Difficulty)!, run.SetAt, run.PlayedAt) is var until && until != run.Until) store.Hold(run.Id, until);
    }
    static bool Has(EventPlan plan, Difficulty map) => plan.Maps.Any(m => m.Hash.Equals(map.Hash, StringComparison.OrdinalIgnoreCase) && m.Mode == map.Mode && m.Difficulty == map.Name);
    public List<Difficulty> MapsOf(EventPlan plan) => [.. plan.Maps.Select(m => store.FindDifficulty(m.Hash, m.Mode, m.Difficulty)).OfType<Difficulty>()];

    /// <summary>Once an event is over its places are kept, so that a new pp formula takes nobody's award.</summary>
    public List<EventPlace> Ranking(EventPlan plan)
    {
        if (StateOf(plan) == "over")
        {
            if (!store.HasEnded(plan.Id)) store.EndEvent(plan.Id, Count(plan));
            return InOrder(store.PlacesOf(plan.Id));
        }
        return InOrder(Count(plan));
    }

    static List<EventPlace> InOrder(IEnumerable<EventPlace> places) => [.. places.OrderByDescending(p => p.Pp).ThenByDescending(p => p.Accuracy).ThenBy(p => p.Player).Select((p, i) => p with { Rank = i + 1 })];

    List<EventPlace> Count(EventPlan plan)
    {
        var (starts, ends) = TimeOf(plan);
        var maps = MapsOf(plan);
        var ranked = store.BestBetween([.. maps.Where(m => m.State == "ranked").Select(m => m.Id)], starts, ends);
        return [.. ranked.Concat(maps.Where(m => m.State != "ranked").SelectMany(m => BestOn(m, starts, ends))).GroupBy(s => (s.Player, s.Name))
            .Select(g => new EventPlace(0, g.Key.Player, g.Key.Name, PpV1.PlayerTotal(g.Select(s => s.Pp)), g.Count(), g.Average(s => s.Accuracy)))];
    }

    /// <summary>The best run of each player on a map that isn't ranked, with the pp it would give if it were.</summary>
    IEnumerable<(long Player, string Name, double Pp, double Accuracy)> BestOn(Difficulty map, long starts, long ends)
    {
        var (max, ratings) = store.EventRatingOf(map.Id) ?? (0, []);
        var measured = map with { State = ratings.ContainsKey("none") ? "ranked" : map.State, MaxScore = max, Ratings = ratings };
        return store.ClearsBetween(map.Id, starts, ends).Select(s => (Run: s, Judged: RankingService.Judge(measured, s.BaseScore, s.ReplayMaxScore, s.Modifiers, false))).Where(s => s.Judged.Validity == Validity.Counts)
            .GroupBy(s => s.Run.Player).Select(g => g.OrderByDescending(s => s.Judged.Pp.Total).ThenByDescending(s => s.Judged.Accuracy).First()).Select(s => (s.Run.Player, s.Run.Name, s.Judged.Pp.Total, s.Judged.Accuracy));
    }

    /// <summary>One for each event in which the player cleared a map, the newest first.</summary>
    public List<Award> AwardsOf(long player) => [.. Plans.Where(p => StateOf(p) != "soon").OrderByDescending(p => p.Starts)
        .Select(p => Ranking(p).FirstOrDefault(r => r.Player == player) is { } place ? new Award(p.Id, p.Name, StateOf(p) == "over" && place.Rank <= Winners ? place.Rank : null) : null).OfType<Award>()];
}
