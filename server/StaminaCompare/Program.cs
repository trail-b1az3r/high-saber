// PPv1.2 against PPv1.2.1 on what a HighSaber server stores, without changing anything: each ranked difficulty's stamina is measured
// again from its map files, then every score's pp and every player's total are worked out both ways. Nothing is written to the database.
// Usage: dotnet run --project StaminaCompare -- <data folder> <output folder> [hash:mode:difficulty to call out]
using System.Text.Json;
using HighSaber.Server.Maps;
using HighSaber.Server.Ratings;
using Microsoft.Data.Sqlite;

string data = args.Length > 0 ? args[0] : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HighSaber");
string output = args.Length > 1 ? args[1] : "stamina-compare";
string? callOut = args.Length > 2 ? args[2] : null;
Directory.CreateDirectory(output);

using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Path.Combine(data, "highsaber.db"), Mode = SqliteOpenMode.ReadOnly }.ToString());
db.Open();
List<T> Query<T>(string sql, Func<SqliteDataReader, T> read)
{
    using var command = db.CreateCommand();
    command.CommandText = sql;
    using var reader = command.ExecuteReader();
    var rows = new List<T>();
    while (reader.Read()) rows.Add(read(reader));
    return rows;
}

var maps = Query("SELECT id, hash, mode, name, songName, ratings FROM difficulties WHERE state = 'ranked'",
    r => (Id: r.GetInt64(0), Hash: r.GetString(1), Mode: r.GetString(2), Name: r.GetString(3), Song: r.GetString(4), Ratings: JsonSerializer.Deserialize<Dictionary<string, SpeedRating>>(r.GetString(5))!));
var before = new Dictionary<long, Dictionary<string, SpeedRating>>();
var after = new Dictionary<long, Dictionary<string, SpeedRating>>();
var lines = new List<string> { "id,hash,mode,difficulty,song,seconds,sustained,streams,stamina_v12,stamina_v121,pp95_v12,pp95_v121,change" };
int missing = 0, measured = 0;
var measuredSwings = new System.Collections.Concurrent.ConcurrentDictionary<long, List<Analyzer.BeatmapScanner.Data.SwingData>?>();
Parallel.ForEach(maps, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) }, map =>
{
    string folder = Path.Combine(data, "maps", map.Hash);
    List<Analyzer.BeatmapScanner.Data.SwingData>? found = null;
    try { found = Directory.Exists(folder) ? MapRater.Swings(folder, map.Mode, map.Name) : null; }
    catch (Exception e) { Console.Error.WriteLine($"{map.Hash} {map.Mode} {map.Name}: {e.GetType().Name} {e.Message}"); }
    measuredSwings[map.Id] = found;
    if (Interlocked.Increment(ref measured) % 250 == 0) Console.Error.WriteLine($"{measured} of {maps.Count} measured");
});
foreach (var map in maps)
{
    if (!map.Ratings.ContainsKey("none")) continue;
    var swings = measuredSwings.GetValueOrDefault(map.Id);
    var made = map.Ratings.ToDictionary(r => r.Key, r =>
    {
        // Measured as the server will measure it, at each speed. Without the files: what is stored, with the guess for the streams
        var effort = swings is { Count: > 0 } ? StaminaAnalyzer.Measure(swings, PpV1.TimescaleOf(r.Key))
            : new Effort(r.Value.Sustained, r.Value.Seconds, r.Value.Seconds > 0 ? StaminaAnalyzer.Guess((int)(r.Value.Sustained * r.Value.Seconds), r.Value.Seconds, 1).Streams : 0);
        return r.Value with { Sustained = effort.Sustained, Seconds = effort.Seconds, Streams = effort.Streams, Stamina = PpV1.StaminaRating(PpV1.Tiring(effort)) };
    });
    // The same measurement the 1.2 way, so the only difference is the new stamina
    var was = made.ToDictionary(r => r.Key, r => r.Value with { Streams = 0, Stamina = PpV1.StaminaRating(r.Value.Sustained) });
    if (swings is not { Count: > 0 }) missing++;
    before[map.Id] = was;
    after[map.Id] = made;
    var (a, b) = (PpV1.Score(0.95, "", was).Total, PpV1.Score(0.95, "", made).Total);
    var n = made["none"];
    lines.Add(string.Join(',', map.Id, map.Hash, map.Mode, map.Name, '"' + map.Song.Replace("\"", "'").Replace(",", " ") + '"', n.Seconds.ToString("0"), n.Sustained.ToString("0.00"), n.Streams.ToString("0.00"),
        was["none"].Stamina.ToString("0.00"), n.Stamina.ToString("0.00"), a.ToString("0.0"), b.ToString("0.0"), (a > 0 ? (b / a - 1) * 100 : 0).ToString("0.00")));
}
File.WriteAllLines(Path.Combine(output, "maps.csv"), lines);

// Each player's best counted score on each ranked map, moved by as much as its map's new stamina moves its pp
var scores = Query("SELECT s.player, p.name, s.difficulty, s.accuracy, s.modifiers, s.pp FROM scores s JOIN players p ON p.id = s.player WHERE s.failed = 0 AND s.rejected = 0 AND s.pp > 0",
    r => (Player: r.GetInt64(0), Name: r.GetString(1), Map: r.GetInt64(2), Accuracy: r.GetDouble(3), Modifiers: r.GetString(4), Pp: r.GetDouble(5)))
    .Where(s => before.ContainsKey(s.Map)).ToList();
var players = scores.GroupBy(s => (s.Player, s.Name)).Select(g =>
{
    var best = g.GroupBy(s => s.Map).Select(m => m.MaxBy(s => s.Pp)).ToList();
    double Moved((long Player, string Name, long Map, double Accuracy, string Modifiers, double Pp) s)
    {
        double a = PpV1.Score(s.Accuracy, s.Modifiers, before[s.Map]).Total, b = PpV1.Score(s.Accuracy, s.Modifiers, after[s.Map]).Total;
        return a > 0 ? s.Pp * b / a : s.Pp;
    }
    return (g.Key.Name, Before: PpV1.PlayerTotal(best.Select(s => s.Pp)), After: PpV1.PlayerTotal(best.Select(Moved)));
}).ToList();
var rankBefore = players.OrderByDescending(p => p.Before).Select((p, i) => (p.Name, Rank: i + 1)).ToDictionary(p => p.Name, p => p.Rank);
var ranked = players.OrderByDescending(p => p.After).Select((p, i) => (p.Name, p.Before, p.After, Was: rankBefore[p.Name], Rank: i + 1)).ToList();
File.WriteAllLines(Path.Combine(output, "players.csv"), ["rank_v121,rank_v12,player,pp_v12,pp_v121",
    .. ranked.Select(p => $"{p.Rank},{p.Was},\"{p.Name.Replace("\"", "'")}\",{p.Before:0.00},{p.After:0.00}")]);

// A short summary for a person
var rows = lines.Skip(1).Select(l => l.Split(',')).ToList();
double Change(string[] row) => double.Parse(row[^1], System.Globalization.CultureInfo.InvariantCulture);
var changes = rows.Select(Change).Order().ToList();
List<string> summary =
[
    $"PPv{PpV1.Release} against PPv{PpV1.Internal}, {DateTime.Now:yyyy-MM-dd HH:mm}",
    $"{rows.Count} ranked difficulties ({missing} without readable map files: stored numbers used), {scores.Count} counted scores, {players.Count} players.",
    $"pp of a 95% run: median +{changes[changes.Count / 2]:0.00}%, most +{changes[^1]:0.00}%, least +{changes[0]:0.00}%.",
    "",
    "Most moved maps (pp of a 95% run):",
    .. rows.OrderByDescending(Change).Take(15).Select(r => $"  +{r[^1]}%  stamina {r[8]} -> {r[9]}  {r[5]} s  {r[4].Trim('"')} {r[2]} {r[3]}"),

];
if (callOut?.Split(':') is [var hash, var mode, var difficulty] && rows.FirstOrDefault(r => r[1] == hash && r[2] == mode && r[3] == difficulty) is { } one)
    summary.AddRange(["", $"{one[4].Trim('"')} {mode} {difficulty}: {one[5]} s, {one[6]} swings/s at its hardest minute, streams {one[7]}. Stamina {one[8]} -> {one[9]}, pp of a 95% run {one[10]} -> {one[11]} (+{one[^1]}%).",
        $"  Place among ranked difficulties by stamina: {rows.Count(r => double.Parse(r[8]) > double.Parse(one[8])) + 1} -> {rows.Count(r => double.Parse(r[9]) > double.Parse(one[9])) + 1} of {rows.Count}."]);
summary.AddRange(["", "Players whose place changes:", .. ranked.Where(p => p.Rank != p.Was).Take(20).Select(p => $"  #{p.Was} -> #{p.Rank}  {p.Name}  {p.Before:0.0} -> {p.After:0.0} pp")]);
if (ranked.All(p => p.Rank == p.Was)) summary.Add("  none");
summary.AddRange(["", "Top 10 after:", .. ranked.Take(10).Select(p => $"  #{p.Rank} (was #{p.Was})  {p.Name}  {p.Before:0.0} -> {p.After:0.0} pp")]);
File.WriteAllLines(Path.Combine(output, "summary.txt"), summary);
Console.WriteLine(string.Join('\n', summary));
