// Rates BeatLeader ranked maps with the local engine, compares the stars with BeatLeader's live ones, and prints the
// median and spread of each pattern share (PpV1.Reference).
// Usage: dotnet run --project Calibrate -- <maps folder> [maps]
using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using HighSaber.Server.Maps;
using HighSaber.Server.Ratings;
using Microsoft.Extensions.Logging.Abstractions;

string folder = args.Length > 0 ? args[0] : "maps";
int wanted = args.Length > 1 ? int.Parse(args[1]) : 40;
Directory.CreateDirectory(folder);
using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
http.DefaultRequestHeaders.UserAgent.ParseAdd("HighSaber/0.1");

const string Query = "https://api.beatleader.com/leaderboards?type=ranked&sortBy=stars&order=asc&count=1&page=";
int total = JsonNode.Parse(await http.GetStringAsync(Query + 1))!["metadata"]!["total"]!.GetValue<int>();
var source = new BeatSaverSource(http, folder);
var rater = new MapRater(NullLoggerFactory.Instance);
var rows = new ConcurrentBag<(string Name, double Theirs, SpeedRating Ours, int Notes, double Song)>();

await Parallel.ForEachAsync(Enumerable.Range(0, wanted), new ParallelOptions { MaxDegreeOfParallelism = 4 }, async (i, cancel) =>
{
    // Evenly over the star range
    int page = 1 + (int)((i + 0.5) * total / wanted);
    try
    {
        var entry = JsonNode.Parse(await http.GetStringAsync(Query + page, cancel))!["data"]![0]!;
        var diff = entry["difficulty"]!;
        string hash = entry["song"]!["hash"]!.GetValue<string>(), mode = diff["modeName"]!.GetValue<string>(), difficulty = diff["difficultyName"]!.GetValue<string>();
        if (await source.GetFolderAsync(hash, cancel) is not { } path) return;
        var map = rater.Rate(path, mode, difficulty);
        if (map?.Ratings.GetValueOrDefault("none") is { } rating)
        {
            rows.Add(($"{entry["song"]!["name"]} {mode} {difficulty}", diff["stars"]!.GetValue<double>(), rating, map.Notes, entry["song"]!["duration"]!.GetValue<double>()));
        }
        else Console.WriteLine($"not rated: {hash} {mode} {difficulty}");
    }
    catch (Exception e) { Console.WriteLine($"page {page}: {e.GetType().Name} {e.Message}"); }
});

foreach (var (name, theirs, ours, _, _) in rows.OrderBy(r => r.Theirs))
{
    Console.WriteLine($"{theirs,6:0.00} v4.1 {ours.BaseStars,6:0.00} PPv0.1 {ours.Stars,6:0.00}  [{string.Join(' ', ours.Patterns.Values.Select(v => v.ToString("0.00")))}]  {name}");
}
double Percentile(IEnumerable<double> values, double p)
{
    var sorted = values.Order().ToList();
    return sorted[(int)Math.Round((sorted.Count - 1) * p)];
}
Console.WriteLine($"\n{rows.Count} maps. Off from BeatLeader's stars: median {Percentile(rows.Select(r => Math.Abs(r.Ours.BaseStars - r.Theirs)), 0.5):0.000}, worst {rows.Max(r => Math.Abs(r.Ours.BaseStars - r.Theirs)):0.000}");
for (int i = 0; i < PatternProfile.Names.Length; i++)
{
    var values = rows.Select(r => r.Ours.Patterns.Values[i]).ToList();
    // Half of the 16% to 84% range: a standard deviation, less moved by odd maps
    Console.WriteLine($"{PatternProfile.Names[i],-11} median {Percentile(values, 0.5):0.000}  spread {(Percentile(values, 0.84) - Percentile(values, 0.16)) / 2:0.000}");
}
var moves = rows.Select(r => r.Ours.Stars / r.Ours.BaseStars - 1).ToList();
Console.WriteLine($"PPv0.1 moves stars by {moves.Min():+0.0%;-0.0%} to {moves.Max():+0.0%;-0.0%}, median {Percentile(moves, 0.5):+0.0%;-0.0%}");

// Stamina and length, the split behind the skill star (Skills.Typical), and how far StaminaAnalyzer.Guess is off
void Print(string name, IEnumerable<double> values)
{
    var all = values.ToList();
    Console.WriteLine($"{name,-14} low {Percentile(all, 0.16):0.000}  median {Percentile(all, 0.5):0.000}  high {Percentile(all, 0.84):0.000}  most {all.Max():0.000}");
}
Print("swings/s", rows.Select(r => r.Ours.Sustained));
Print("stamina", rows.Select(r => r.Ours.Stamina));
Print("length", rows.Select(r => r.Ours.Length));
var scores = rows.Select(r => PpV1.Score(0.95, "", new Dictionary<string, SpeedRating> { ["none"] = r.Ours })).ToList();
Print("pass share", scores.Select(s => s.Pass / s.Total));
Print("acc share", scores.Select(s => s.Acc / s.Total));
Print("tech share", scores.Select(s => s.Tech / s.Total));
Print("stamina share", scores.Select(s => s.Stamina / s.Total));
Print("length share", scores.Select(s => s.Length / s.Total));
Print("guess/measured", rows.Select(r => StaminaAnalyzer.Guess(r.Notes, r.Song, 1).Sustained / r.Ours.Sustained));
