using System.Text.Json.Nodes;
using HighSaber.Server.Ratings;
using RatingAPI.Controllers;
using RatingAPI.Pp;

namespace HighSaber.Server.Maps;

/// <summary>One difficulty of a song that comes with the game. State: "ranked", or "rated" when it gives no pp.</summary>
public sealed record GameMap(string Mode, string Difficulty, string State, SongInfo Song, RatedMap Map);

/// <summary>
/// The free songs of Beat Saber, from gamesongs.json: names, counts and ratings, none of the game's own files.
/// The ratings are the ones BeatLeader publishes, with its formula of today where its own are from an older one.
/// They give pp, except the 8th volume of the soundtrack. The 9th isn't here: no game version with it can run mods yet. A song of the game that isn't in the list is one somebody bought, see <see cref="ReplayChart"/>.
/// </summary>
public sealed class GameSongs
{
    readonly Dictionary<(string Id, string Mode, string Difficulty), GameMap> maps = [];

    /// <summary>The game's songs have a name where the others have a hash.</summary>
    public static bool Is(string hash) => !BeatSaverSource.IsHash(hash);

    /// <summary>Empty: gamesongs.json beside the server. "none": no songs.</summary>
    public GameSongs(string file)
    {
        if (file == "none") return;
        foreach (var song in JsonNode.Parse(File.ReadAllText(file.Length > 0 ? file : Path.Combine(AppContext.BaseDirectory, "gamesongs.json"))).Items())
        {
            string id = song["id"].Text()!.ToLowerInvariant(), state = (bool)song["pp"]! ? "ranked" : "rated";
            var info = new SongInfo(id, "", song["name"].Text()!, song["author"].Text()!, song["mapper"].Text()!, "", song["bpm"].Num(), song["duration"].Num(), song["pack"].Text()!);
            foreach (var map in song["maps"]!.AsArray())
            {
                string mode = map![0].Text()!, difficulty = map[1].Text()!;
                int notes = map[3].Int();
                maps[(id, mode, difficulty)] = new(mode, difficulty, state, info, new(map[4].Int(), notes, map[2].Num(), Ratings(map.AsArray().Skip(5).ToList(), notes, info.Duration)));
            }
        }
    }

    public IEnumerable<GameMap> All => maps.Values;
    public GameMap? Find(string hash, string mode, string difficulty) => maps.GetValueOrDefault((hash, mode, difficulty));

    static readonly string[] Speeds = ["none", "SS", "FS", "SF"];

    /// <summary>Acc, pass, tech and predicted accuracy of each speed, as HighSaber rates them: with patterns that are neither easier nor harder than usual.</summary>
    static Dictionary<string, SpeedRating> Ratings(List<JsonNode?> rows, int notes, double seconds) => rows.Select((row, i) =>
    {
        double timescale = PpV1.TimescaleOf(Speeds[i]), predicted = row![3].Num();
        var curve = new Curve().GetCurve(new LackMapCalculation { NoteCount = notes, NoteSpan = seconds / timescale * .95 }, predicted);
        var rating = PpV1.Adjust(new((float)row[0].Num(), (float)row[1].Num(), (float)row[2].Num(), PpCalculator.ToCurve(curve), (float)predicted), PpV1.Typical, StaminaAnalyzer.Guess(notes, seconds, timescale));
        // A guess isn't stored as a measurement
        return (Speed: Speeds[i], Rating: rating with { Sustained = 0, Seconds = 0 });
    }).ToDictionary(r => r.Speed, r => r.Rating);
}
