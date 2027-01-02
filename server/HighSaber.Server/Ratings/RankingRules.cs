using System.Buffers.Binary;
using System.Text.Json.Nodes;
using HighSaber.Server.Maps;

namespace HighSaber.Server.Ratings;

public sealed class RankingOptions
{
    /// <summary>The moment from which new maps must follow the rules, on this PC's clock.</summary>
    public DateTime RulesFrom { get; set; } = new(2026, 12, 22, 22, 52, 0);
    /// <summary>Maps first published before this day are too old.</summary>
    public DateTime MadeFrom { get; set; } = new(2021, 4, 1);
    /// <summary>A map needs more likes on BeatSaver than this before it gets ranked. Negative: any number.</summary>
    public int LikesAbove { get; set; } = 29;
    /// <summary>A list of difficulties that are off the ranking whatever the rules say. Empty: unranked.json beside the server.</summary>
    public string Unranked { get; set; } = "";
    /// <summary>The songs that come with the game. Empty: gamesongs.json beside the server. "none": no such songs.</summary>
    public string GameSongs { get; set; } = "";
}

/// <summary>Level: "breaks" keeps the map from getting ranked, "look" is for a person to judge. At: song seconds of the first places, out of Count.</summary>
public sealed record Finding(string Rule, string Level, string Text, int Count, List<double> At);

/// <summary>What the checker found in one difficulty.</summary>
public sealed record RuleReport(int Version, List<Finding> Findings)
{
    public bool Breaks => Findings.Any(f => f.Level == "breaks");
}

/// <summary>
/// HighSaber's rules for ranked maps, as far as a program can judge them: based on BeatLeader's criteria (beatleader.wiki, December 2026).
/// wwwroot/rules.js explains them to players. The same map always gives the same answer. What takes ears or taste stays with the rank admins.
/// </summary>
public static class RankingRules
{
    /// <summary>Goes up when a rule changes, so that waiting maps are checked again.</summary>
    public const int Version = 3;
    const double Together = 0.002, Depth = 0.5, Tolerance = 0.005;
    const double Shortest = 45, Before = 1.5, After = 0.75, AfterTip = 1.5, ThinWall = 0.0138, TrailLegal = 0.25, TrailAny = 0.1;
    const int FirstNotes = 16, SmallestCover = 256, Places = 5;
    static readonly HashSet<string> Mods = ["Noodle Extensions", "Chroma", "Vivify", "Cinema"];

    /// <summary>Null when the map doesn't have this difficulty. Made: when it was first published, null when nobody knows.</summary>
    public static RuleReport? Check(string folder, string mode, string difficulty, DateTimeOffset? made, DateTimeOffset madeFrom)
    {
        if (MapSceneReader.Find(folder, mode, difficulty) is not { } files || MapSceneReader.Read(folder, mode, difficulty) is not { } scene) return null;
        var found = new List<Finding>();
        void Add(string rule, string level, string text, IEnumerable<double>? at = null)
        {
            var places = at?.Order().ToList() ?? [];
            if (at != null && places.Count == 0) return;
            found.Add(new(rule, level, text, places.Count, [.. places.Select(p => Math.Round(p, 2)).Distinct().Take(Places)]));
        }

        if (made == null) Add("age", "look", "BeatSaver doesn't say when this map was made.");
        else if (made < madeFrom) Add("age", "breaks", "The map is too old.");

        var needs = (files.Entry.Any("_customData", "customData").Any("_requirements", "requirements") as JsonArray ?? []).Select(n => n.Text()).OfType<string>().ToList();
        if (needs.Where(n => !Mods.Contains(n)).ToList() is { Count: > 0 } others) Add("mods", "look", "The map needs " + string.Join(", ", others) + ".");
        // Noodle moves, fakes and removes objects, so only what a player really has to cut is looked at, and not where the file says it is
        bool noodle = needs.Contains("Noodle Extensions");
        var objects = scene.Objects;
        var notes = objects.Notes;
        if (noodle)
        {
            if (NoodleNotes.Load(folder, mode, difficulty) is not { } loaded) return new(Version, [.. found, new("unreadable", "breaks", "The notes can't be read.", 0, [])]);
            notes = [.. loaded.Placed.Select(n => new SceneNote(n.Seconds, n.x, n.y, n.Color, n.CutDirection, n.AngleOffset, null)).OrderBy(n => n.T)];
        }
        if (notes.Count == 0) return new(Version, [.. found, new("length", "breaks", "The map has no notes.", 0, [])]);

        Add("doubles", "breaks", "Two notes of one color are side by side, but one swing can't go through both.", Doubles(notes));

        double first = notes[0].T, last = Math.Max(notes[^1].T, objects.Chains.Select(c => c.Tt).DefaultIfEmpty().Max());
        if (last - first < Shortest) Add("length", "breaks", $"There are {last - first:0.#} seconds from the first to the last note. It takes {Shortest}.");
        if (first < Before - Tolerance) Add("padding", "breaks", $"The first note comes after {first:0.##} seconds. It takes {Before}.");
        double? song = MapSceneReader.Inside(folder, files.Song) is { } audio ? SongLength(audio) : null;
        if (song == null) Add("song", "look", "The song file can't be read.");
        else if (last > song) Add("padding", "breaks", "Notes come after the end of the song.");
        else if (song - last < After - Tolerance) Add("padding", "breaks", $"The song ends {song - last:0.##} seconds after the last note. It takes {After}.");
        else if (song - last < AfterTip - Tolerance) Add("padding", "look", $"The song ends {song - last:0.##} seconds after the last note. {AfterTip} or more is better.");

        if (files.Info["_songTimeOffset"].Num() != 0 || files.Info["_shuffle"].Num() != 0) Add("settings", "breaks", "The song time offset and shuffle must be 0.");
        if (MapSceneReader.Inside(folder, files.Cover) is not { } cover || PictureSize(cover) is not { } size) Add("cover", "look", "The cover can't be read. It should be a PNG or JPEG picture.");
        else if (Math.Min(size.Width, size.Height) < SmallestCover || size.Width != size.Height) Add("cover", "look", $"The cover is {size.Width} by {size.Height} pixels. It should be square, with {SmallestCover} or more.");

        if (!noodle) CheckObjects(objects, song, Add);
        double beats = (song ?? last) * objects.Bpm / 60;
        int lights = scene.Lights.Basic.Count + scene.Lights.Groups.Sum(g => g.Boxes.Sum(b => b.Events.Count));
        // Vivify and Noodle maps bring their own scenery
        if (lights < beats) Add("lights", "look", $"There are {lights} light events for {beats:0} beats.");
        return new(Version, found);
    }

    /// <summary>
    /// Notes of one hand at the same moment, all with an arrow, that don't lie along the swing: more than 60° between the arrow and the line from note to note.
    /// Side by side with both arrows down is 90°, and a stack or a window is close to 0°.
    /// </summary>
    internal static List<double> Doubles(List<SceneNote> notes)
    {
        var at = new List<double>();
        foreach (var hand in notes.Where(n => n.D is >= 0 and < 8).GroupBy(n => n.C))
        {
            var all = hand.OrderBy(n => n.T).ToList();
            for (int i = 0; i < all.Count; i++)
                for (int j = i + 1; j < all.Count && all[j].T - all[i].T < Together; j++)
                {
                    double x = all[j].X - all[i].X, y = all[j].Y - all[i].Y;
                    if (x * x + y * y < 0.25) continue;
                    if (Beside(all[i], x, y) && Beside(all[j], x, y)) at.Add(all[i].T);
                }
        }
        return [.. at.Distinct()];
    }

    /// <summary>Up, down, left, right, up left, up right, down left, down right, in degrees against the clock from the right.</summary>
    static readonly double[] Ways = [90, 270, 180, 0, 135, 45, 225, 315];

    static bool Beside(SceneNote note, double x, double y)
    {
        double way = (Ways[note.D] + note.A) * Math.PI / 180;
        return Math.Abs(Math.Cos(way) * x + Math.Sin(way) * y) / Math.Sqrt(x * x + y * y) < 0.5 - 1e-6;
    }

    static void CheckObjects(MapObjects map, double? song, Action<string, string, string, IEnumerable<double>?> add)
    {
        double end = song ?? double.MaxValue;
        add("outside", "breaks", "Objects are before the start or after the end of the song.",
            map.Notes.Concat(map.Bombs).Select(o => (double)o.T).Concat(map.Walls.Select(w => (double)w.T)).Where(t => t < 0 || t > end + Tolerance));

        // As BeatLeader measures it: half a meter on the way to the player
        double close = map.Njs > 0 ? Depth / map.Njs : 0;
        add("overlap", "breaks", "Notes or bombs are inside each other.", map.Notes.Concat(map.Bombs).GroupBy(o => (Math.Round(o.X, 2), Math.Round(o.Y, 2)))
            .SelectMany(cell => { var at = cell.Select(o => (double)o.T).Order().ToList(); return at.Zip(at.Skip(1)).Where(p => p.Second - p.First < close - Tolerance).Select(p => p.First); }));
        var walls = map.Walls.OrderBy(w => w.T).ToList();
        add("overlap", "breaks", "Notes are inside walls.", map.Notes.Where(o => walls.Any(w => o.T > w.T + Tolerance && o.T < w.T + w.Dur - Tolerance
            && o.X > Math.Min(w.X, w.X + w.W) - 0.5 && o.X < Math.Max(w.X, w.X + w.W) - 0.5 && o.Y > w.Y - 0.5 && o.Y < w.Y + w.H - 0.5)).Select(o => (double)o.T));

        // A wall where nothing is there to play is scenery: these two rules only count where notes or chains fall in its time
        var cut = map.Notes.Select(n => (From: (double)n.T, To: (double)n.T)).Concat(map.Chains.Select(c => (From: (double)Math.Min(c.T, c.Tt), To: (double)Math.Max(c.T, c.Tt)))).ToList();
        bool Played(double from, double to) => cut.Any(n => n.To >= from - Tolerance && n.From <= to + Tolerance);
        add("walls", "breaks", "Walls have no width, height or length while there are notes to play.", walls.Where(w => (w.W <= 0 || w.Dur <= 0 || w.H == 0)
            && Played(Math.Min(w.T, w.T + w.Dur), Math.Max(w.T, w.T + w.Dur))).Select(w => (double)w.T));
        add("walls", "breaks", "Walls block both middle lanes while there are notes to play.", walls.Where(w => Tall(w) && Covers(w, 1) && walls.Any(o => Tall(o) && Covers(o, 2)
            && o.T < w.T + w.Dur && w.T < o.T + o.Dur && Played(Math.Max(w.T, o.T), Math.Min(w.T + w.Dur, o.T + o.Dur)))).Select(w => (double)w.T));
        add("walls", "breaks", "Walls are too short to be fair.", Thin(walls));

        var chains = map.Chains.OrderBy(c => c.T).ToList();
        if (chains.Count == 0) return;
        double free = map.Notes.Count > FirstNotes ? map.Notes[FirstNotes - 1].T : double.MaxValue;
        add("chains", "breaks", $"Chains are among the first {FirstNotes} notes.", chains.Where(c => c.T <= free).Select(c => (double)c.T));
        // A chain without links is only its head, and allowed
        add("chains", "breaks", "Chains have no size, run backwards or begin outside the grid.",
            chains.Where(c => c.S <= 0 || c.Tt < c.T || c.X is < 0 or > 3 || c.Y is < 0 or > 2).Select(c => (double)c.T));
        add("chains", "look", "A note follows a chain in less time than the chain takes.", chains.Where(c =>
            map.Notes.Any(n => n.C == c.C && n.T > c.Tt + Together && n.T - c.Tt < c.Tt - c.T - Tolerance)).Select(c => (double)c.T));
    }

    static bool Tall(SceneWall wall) => wall is { Y: <= 1, H: > 0, W: > 0, Dur: > 0 } && wall.Y + wall.H > 2;
    static bool Covers(SceneWall wall, int lane) => wall.X < lane + 0.5 && wall.X + wall.W > lane + 0.5;

    /// <summary>A wall this thin is only fine shortly after another one in its lane.</summary>
    static IEnumerable<double> Thin(List<SceneWall> walls)
    {
        for (int i = 0; i < walls.Count; i++)
        {
            var wall = walls[i];
            if (wall.Dur <= 0 || wall.Dur >= ThinWall - 0.0005) continue;
            bool Trails(SceneWall o) => o.Dur > 0 && o.X < wall.X + wall.W && wall.X < o.X + o.W && wall.T - (o.T + o.Dur) <= (o.Dur >= ThinWall ? TrailLegal : TrailAny) + Tolerance;
            if (!walls.Take(i).Any(Trails)) yield return wall.T;
        }
    }

    // ---- files ----

    /// <summary>Seconds of an Ogg Vorbis file, by its first and last page. Null when it is something else.</summary>
    internal static double? SongLength(string path)
    {
        using var file = File.OpenRead(path);
        var head = new byte[64];
        if (file.ReadAtLeast(head, 64, false) < 64 || !head.AsSpan().StartsWith("OggS"u8) || !head.AsSpan(28).StartsWith("\u0001vorbis"u8)) return null;
        uint rate = BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(40));
        // No page is longer than this
        var tail = new byte[Math.Min(file.Length, 65307 * 2)];
        file.Seek(-tail.Length, SeekOrigin.End);
        file.ReadExactly(tail);
        for (int at = tail.Length; rate > 0 && (at = tail.AsSpan(0, at).LastIndexOf("OggS"u8)) >= 0;)
            if (at + 14 <= tail.Length && BinaryPrimitives.ReadInt64LittleEndian(tail.AsSpan(at + 6)) is > 0 and var samples) return samples / (double)rate;
        return null;
    }

    /// <summary>Pixels of a PNG or JPEG. Null when it is something else.</summary>
    internal static (int Width, int Height)? PictureSize(string path)
    {
        var data = File.ReadAllBytes(path).AsSpan();
        if (data.Length >= 24 && data.StartsWith((ReadOnlySpan<byte>)[0x89, (byte)'P', (byte)'N', (byte)'G'])) return (BinaryPrimitives.ReadInt32BigEndian(data[16..]), BinaryPrimitives.ReadInt32BigEndian(data[20..]));
        if (!data.StartsWith((ReadOnlySpan<byte>)[0xff, 0xd8])) return null;
        for (int at = 2; at + 9 <= data.Length;)
        {
            if (data[at] != 0xff) return null;
            byte kind = data[at + 1];
            if (kind == 0xff) { at++; continue; }
            // The frame headers, without the tables that share their range
            if (kind is >= 0xc0 and <= 0xcf and not (0xc4 or 0xc8 or 0xcc)) return (BinaryPrimitives.ReadUInt16BigEndian(data[(at + 7)..]), BinaryPrimitives.ReadUInt16BigEndian(data[(at + 5)..]));
            at += 2 + BinaryPrimitives.ReadUInt16BigEndian(data[(at + 2)..]);
        }
        return null;
    }
}
