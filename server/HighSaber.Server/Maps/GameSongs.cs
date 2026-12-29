using System.Text.Json.Nodes;
using HighSaber.Server.Ratings;
using RatingAPI.Controllers;
using RatingAPI.Pp;

namespace HighSaber.Server.Maps;

/// <summary>One difficulty of a song that comes with the game. State: "ranked", or "rated" when it gives no pp. Board: its leaderboard at BeatLeader.</summary>
public sealed record GameMap(string Mode, string Difficulty, string State, SongInfo Song, RatedMap Map, string Board, int Bombs, int Walls);

/// <summary>
/// The free songs of Beat Saber, from gamesongs.json: names, counts, ratings and where their covers are, none of the game's own files.
/// The ratings are the ones BeatLeader publishes, with its formula of today where its own are from an older one.
/// Free OST volumes 1–7 give pp; OST 8/9 and paid DLC do not. Songs of the game that are not in the list are treated as bought, see <see cref="ReplayChart"/>.
/// </summary>
public sealed class GameSongs
{
    readonly Dictionary<(string Id, string Mode, string Difficulty), GameMap> maps = [];
    readonly Dictionary<string, (string Name, string Pack)> audioCatalog = [];
    readonly string audioFolder;

    /// <summary>The game's songs have a name where the others have a hash.</summary>
    public static bool Is(string hash) => !BeatSaverSource.IsHash(hash);

    /// <summary>Empty: gamesongs.json beside the server. "none": no songs.</summary>
    public GameSongs(string file, string? audioPath = null)
    {
        audioFolder = ResolveAudioFolder(audioPath);
        if (file == "none") return;
        foreach (var song in JsonNode.Parse(File.ReadAllText(file.Length > 0 ? file : Path.Combine(AppContext.BaseDirectory, "gamesongs.json"))).Items())
        {
            string id = song["id"].Text()!.ToLowerInvariant(), pack = song["pack"].Text() ?? "";
            string name = song["name"].Text()!;
            audioCatalog[id] = (name, pack);
            // The free base-game OST volumes 1–7 award pp. OST 8/9 and paid DLC never do.
            // Keep the catalog's explicit pp decision for the other non-DLC free packs.
            bool pp = pack is "OST 1" or "OST 2" or "OST 3" or "OST 4" or "OST 5" or "OST 6" or "OST 7"
                || (pack is "Camellia" or "Extras") && (bool)song["pp"]!;
            string state = pp ? "ranked" : "rated";
            var info = new SongInfo(id, "", name, song["author"].Text()!, song["mapper"].Text()!, song["cover"].Text() ?? "", song["bpm"].Num(), song["duration"].Num(), pack);
            // [leaderboard, bombs, walls] of each map, in the same order
            var boards = song["boards"] as JsonArray;
            foreach (var (map, at) in song["maps"]!.AsArray().Select((m, i) => (m, i)))
            {
                var board = boards.At(at);
                string mode = map![0].Text()!, difficulty = map[1].Text()!;
                int notes = map[3].Int();
                maps[(id, mode, difficulty)] = new(mode, difficulty, state, info, new(map[4].Int(), notes, map[2].Num(), Ratings(map.AsArray().Skip(5).ToList(), notes, info.Duration)), board.At(0).Text() ?? "", board.At(1).Int(), board.At(2).Int());
            }
        }
    }

    public IEnumerable<GameMap> All => maps.Values;
    /// <summary>For tests: a map as the list could have it.</summary>
    internal void Put(GameMap map) => maps[(map.Song.Hash, map.Mode, map.Difficulty)] = map;
    public GameMap? Find(string hash, string mode, string difficulty) => maps.GetValueOrDefault((hash.ToLowerInvariant(), mode, difficulty));

    /// <summary>
    /// Resolve the manually maintained OST folder. Published binaries often live several
    /// directories below the repository root, so AppContext.BaseDirectory/gamesongs-audio
    /// is not where files placed in the repository's gamesongs-audio folder will be found.
    /// </summary>
    static string ResolveAudioFolder(string? configured)
    {
        if (!string.IsNullOrWhiteSpace(configured))
        {
            // Neither .NET nor systemd's EnvironmentFile expands "~"
            string path = Environment.ExpandEnvironmentVariables(configured.Trim());
            if (path == "~" || path.StartsWith("~/", StringComparison.Ordinal))
                path = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + path[1..];
            return Path.GetFullPath(path);
        }

        // Prefer an existing gamesongs-audio folder in the working directory or any
        // parent of the working/published directory. This supports both dotnet run
        // from the repo and published systemd deployments under the repo tree.
        // A build/publish tree can contain an empty placeholder folder. Do not stop
        // there: prefer the first ancestor folder that actually contains manual OST audio.
        var existing = new List<string>();
        foreach (string start in new[] { Environment.CurrentDirectory, AppContext.BaseDirectory })
        {
            var directory = new DirectoryInfo(Path.GetFullPath(start));
            while (directory != null)
            {
                string candidate = Path.GetFullPath(Path.Combine(directory.FullName, "gamesongs-audio"));
                if (Directory.Exists(candidate) && !existing.Contains(candidate, StringComparer.Ordinal))
                {
                    existing.Add(candidate);
                    try
                    {
                        if (Directory.EnumerateFiles(candidate, "*", SearchOption.TopDirectoryOnly)
                            .Any(file => string.Equals(Path.GetExtension(file), ".ogg", StringComparison.OrdinalIgnoreCase)))
                            return candidate;
                    }
                    catch (UnauthorizedAccessException) { }
                }
                directory = directory.Parent;
            }
        }

        return existing.FirstOrDefault() ?? Path.Combine(AppContext.BaseDirectory, "gamesongs-audio");
    }

    /// <summary>
    /// Returns locally supplied audio for an OST song. Files are named after the song (for example,
    /// Cathedral.ogg), not the internal song ID. Non-OST packs are deliberately excluded.
    /// </summary>
    public string? AudioFile(string hash)
    {
        hash = hash.ToLowerInvariant();
        if (!audioCatalog.TryGetValue(hash, out var song) || !song.Pack.StartsWith("OST ", StringComparison.OrdinalIgnoreCase))
            return null;

        // Keep filenames inside the configured directory, even if catalog data is malformed.
        string name = string.Concat(song.Name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim();
        if (string.IsNullOrWhiteSpace(name)) return null;
        string fileName = name + ".ogg";
        if (Path.GetFileName(fileName) != fileName) return null;
        string root = Path.GetFullPath(audioFolder);
        string path = Path.GetFullPath(Path.Combine(root, fileName));
        string prefix = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!path.StartsWith(prefix, StringComparison.Ordinal)) return null;
        if (File.Exists(path)) return path;
        if (!Directory.Exists(root)) return null;

        // Linux filesystems are case-sensitive; accept the same song filename regardless
        // of capitalization or the extension's capitalization.
        try
        {
            return Directory.EnumerateFiles(root, "*", SearchOption.TopDirectoryOnly)
                .FirstOrDefault(candidate =>
                    string.Equals(Path.GetFileNameWithoutExtension(candidate), name, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(Path.GetExtension(candidate), ".ogg", StringComparison.OrdinalIgnoreCase));
        }
        catch (UnauthorizedAccessException) { return null; }
    }

    static readonly string[] Speeds = ["none", "SS", "FS", "SF"];

    /// <summary>Acc, pass, tech and predicted accuracy of each speed, as HighSaber rates them: with patterns that are neither easier nor harder than usual.</summary>
    static Dictionary<string, SpeedRating> Ratings(List<JsonNode?> rows, int notes, double seconds) => rows.Select((row, i) =>
    {
        double timescale = PpV1.TimescaleOf(Speeds[i]), predicted = row![3].Num();
        var curve = new Curve().GetCurve(new LackMapCalculation { NoteCount = notes, NoteSpan = seconds / timescale * .95 }, predicted);
        var rating = PpV1.Adjust(new((float)row[0].Num(), (float)row[1].Num(), (float)row[2].Num(), PpCalculator.ToCurve(curve), (float)predicted), PpV1.Typical, StaminaAnalyzer.Guess(notes, seconds, timescale), load: ReadingAnalyzer.Guess(notes, seconds, timescale));
        // A guess isn't stored as a measurement
        return (Speed: Speeds[i], Rating: rating with { Sustained = 0, Seconds = 0 });
    }).ToDictionary(r => r.Speed, r => r.Rating);
}
