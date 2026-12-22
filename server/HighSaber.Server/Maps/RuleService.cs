using HighSaber.Server.Data;
using HighSaber.Server.Ratings;

namespace HighSaber.Server.Maps;

/// <summary>Checks maps against the ranking rules and remembers what it found.</summary>
public sealed class RuleService(Store store, IMapSource source, RankingOptions options, TimeProvider time)
{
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
        report ??= new(RankingRules.Version, [new("unreadable", "breaks", "The map can't be read.", 0, [])]);
        store.SaveCheck(hash, mode, difficulty, report);
        return report;
    }

    /// <summary>What is known to break the rules of today. Null: nothing, or not checked yet.</summary>
    public RuleReport? Broken(Difficulty map) => InForce && map.State != "ranked" && store.CheckOf(map.Hash, map.Mode, map.Name) is { Breaks: true, Version: RankingRules.Version } report ? report : null;
}
