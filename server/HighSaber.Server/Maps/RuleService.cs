using System.Text.Json;
using HighSaber.Server.Data;
using HighSaber.Server.Ratings;

using HighSaber.Server.Scores;

namespace HighSaber.Server.Maps;

public sealed record Unranked(string Hash, string Mode, string Difficulty);

/// <summary>Checks maps against the ranking rules and remembers what it found.</summary>
public sealed class RuleService(Store store, IMapSource source, RankingOptions options, TimeProvider time)
{
    readonly HashSet<Unranked> removed = [.. JsonSerializer.Deserialize<List<Unranked>>(File.ReadAllText(options.Unranked.Length > 0 ? options.Unranked : Path.Combine(AppContext.BaseDirectory, "unranked.json")), ScoreService.Json)!];

    public IEnumerable<Unranked> Removed => removed;
    /// <summary>Taken off the ranking by the owner, for good.</summary>
    public bool IsRemoved(Difficulty map) => removed.Contains(new(map.Hash, map.Mode, map.Name));

    public DateTimeOffset From => new(options.RulesFrom, time.LocalTimeZone.GetUtcOffset(options.RulesFrom));
    /// <summary>A fixed moment, so that a map gets the same answer on every PC.</summary>
    public DateTimeOffset MadeFrom => new(options.MadeFrom, TimeSpan.Zero);
    public bool InForce => From <= time.GetUtcNow();

    /// <summary>Throws MapUnavailableException when BeatSaver can't be reached.</summary>
    public async Task<RuleReport> CheckAsync(string hash, string mode, string difficulty, CancellationToken cancel)
    {
        var made = await source.GetMadeAsync(hash, cancel);
        RuleReport? report = null;
        if (await source.GetFolderAsync(hash, cancel) is { } folder)
        {
            try { report = await Task.Run(() => RankingRules.Check(folder, mode, difficulty, made, MadeFrom), cancel); }
            // Maps are written by all kinds of programs
            catch (Exception e) when (e is not OperationCanceledException) { }
        }
        if (removed.Contains(new(hash, mode, difficulty))) report = Gone;
        report ??= new(RankingRules.Version, [new("unreadable", "breaks", "The map can't be read.", 0, [])]);
        store.SaveCheck(hash, mode, difficulty, report);
        return report;
    }

    static readonly RuleReport Gone = new(RankingRules.Version, [new("removed", "breaks", "The owner of HighSaber took this difficulty off the ranking.", 0, [])]);

    /// <summary>
    /// Checks a map that is ranked. One that can't be had or read any more stays ranked: nobody can say that it breaks the rules.
    /// Throws MapUnavailableException when BeatSaver can't be reached.
    /// </summary>
    public async Task CheckRankedAsync(Difficulty map, CancellationToken cancel)
    {
        // Most need no download: they are too old
        if (RankingRules.Age(await source.GetMadeAsync(map.Hash, cancel), MadeFrom) is { } old) store.SaveCheck(map.Hash, map.Mode, map.Name, new(RankingRules.Version, [old]));
        else if (await source.GetFolderAsync(map.Hash, cancel) == null || (await CheckAsync(map.Hash, map.Mode, map.Name, cancel)).Findings.Any(f => f.Rule == "unreadable"))
            store.SaveCheck(map.Hash, map.Mode, map.Name, new(RankingRules.Version, [new("missing", "look", "The map couldn't be had or read, so it wasn't checked.", 0, [])]));
    }

    /// <summary>What is known to break the rules of today. Null: nothing, or not checked yet.</summary>
    public RuleReport? Broken(Difficulty map) => map.State == "unranked" && IsRemoved(map) ? Gone
        : InForce && map.State != "ranked" && store.CheckOf(map.Hash, map.Mode, map.Name) is { Breaks: true, Version: RankingRules.Version } report ? report : null;
}
