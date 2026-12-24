using System.Text.Json;
using System.Text.Json.Nodes;
using HighSaber.Server.Bsrp;
using ReplayDecoder;

namespace HighSaber.Server.Maps;

/// <summary>
/// The notes of a run, written like a map, for songs whose files only the player has. The notes are all there. Bombs and walls are only those that were hit.
/// It is made for a moment and never kept.
/// </summary>
public sealed class ReplayChart : IDisposable
{
    public string Folder { get; } = Path.Combine(Path.GetTempPath(), "highsaber-chart-" + Guid.NewGuid().ToString("N"));
    public double Bpm { get; }
    public double Duration { get; }

    /// <param name="details">The INFO of the file, where the mod says what the replay doesn't.</param>
    public ReplayChart(Replay replay, byte[]? details, string mode, string difficulty, double njs = 0, double bpm = 0)
    {
        JsonNode? told = null;
        try { told = details == null ? null : JsonNode.Parse(details); } catch (JsonException) { }
        double Told(string name, double known, double least, double most, double usual)
        {
            double value = known;
            if (value <= 0) try { value = told is JsonObject ? told[name].Num() : 0; } catch (InvalidOperationException) { }
            return double.IsFinite(value) && value >= least && value <= most ? value : usual;
        }
        Bpm = Told("bpm", bpm, 20, 1000, 120);
        njs = Told("njs", njs, 1, 100, difficulty switch { "Expert" => 12, "ExpertPlus" => 16, _ => 10 });
        Duration = Told("duration", 0, 1, 4 * 60 * 60, 0);

        double Beat(double seconds) => Math.Max(0, Math.Round(seconds * Bpm / 60, 4));
        JsonArray notes = [], bombs = [], chains = [];
        var heads = new (NoteParams Note, double Beat)?[2];
        var open = new JsonObject?[2];
        foreach (var (note, at) in replay.notes.Select(n => (new NoteParams(n.noteID, n.eventType), Beat(n.spawnTime))).OrderBy(n => n.Item2))
        {
            if (note.lineIndex is < 0 or > 3 || note.noteLineLayer is < 0 or > 2) continue;
            if (note.colorType is not (0 or 1)) { bombs.Add(new JsonObject { ["b"] = at, ["x"] = note.lineIndex, ["y"] = note.noteLineLayer }); continue; }
            int hand = note.colorType;
            if (note.scoringType is ScoringType.ChainLink or ScoringType.ChainLinkArcHead)
            {
                if (heads[hand] is not { } head) continue;
                if (open[hand] is not { } chain)
                {
                    open[hand] = chain = new() { ["b"] = head.Beat, ["x"] = head.Note.lineIndex, ["y"] = head.Note.noteLineLayer, ["c"] = hand, ["d"] = Math.Clamp(head.Note.cutDirection, 0, 8), ["sc"] = 1, ["s"] = 1 };
                    chains.Add(chain);
                }
                (chain["tb"], chain["tx"], chain["ty"], chain["sc"]) = (at, note.lineIndex, note.noteLineLayer, (int)chain["sc"]! + 1);
                continue;
            }
            heads[hand] = (note, at);
            open[hand] = null;
            notes.Add(new JsonObject { ["b"] = at, ["x"] = note.lineIndex, ["y"] = note.noteLineLayer, ["c"] = hand, ["d"] = Math.Clamp(note.cutDirection, 0, 8), ["a"] = 0 });
        }
        var map = new JsonObject { ["version"] = "3.3.0", ["bpmEvents"] = new JsonArray(), ["colorNotes"] = notes, ["bombNotes"] = bombs, ["burstSliders"] = chains };
        foreach (string none in (string[])["rotationEvents", "obstacles", "sliders", "waypoints", "basicBeatmapEvents", "colorBoostBeatmapEvents", "lightColorEventBoxGroups", "lightRotationEventBoxGroups", "lightTranslationEventBoxGroups"]) map[none] = new JsonArray();
        var entry = new JsonObject { ["_difficulty"] = difficulty, ["_difficultyRank"] = difficulty switch { "Easy" => 1, "Normal" => 3, "Hard" => 5, "Expert" => 7, _ => 9 }, ["_beatmapFilename"] = "chart.dat", ["_noteJumpMovementSpeed"] = njs, ["_noteJumpStartBeatOffset"] = 0 };
        var info = new JsonObject
        {
            ["_version"] = "2.1.0", ["_songName"] = "", ["_songSubName"] = "", ["_songAuthorName"] = "", ["_levelAuthorName"] = "", ["_beatsPerMinute"] = Bpm, ["_songFilename"] = "", ["_coverImageFilename"] = "",
            ["_environmentName"] = replay.info.environment ?? "", ["_difficultyBeatmapSets"] = new JsonArray(new JsonObject { ["_beatmapCharacteristicName"] = mode, ["_difficultyBeatmaps"] = new JsonArray(entry) }),
        };
        Directory.CreateDirectory(Folder);
        File.WriteAllText(Path.Combine(Folder, "Info.dat"), info.ToJsonString());
        File.WriteAllText(Path.Combine(Folder, "chart.dat"), map.ToJsonString());
    }

    public void Dispose() { try { Directory.Delete(Folder, true); } catch (IOException) { } }
}
