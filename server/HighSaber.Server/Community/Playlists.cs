using System.Text.Json;
using System.Text.Json.Nodes;
using HighSaber.Server.Accounts;
using HighSaber.Server.Data;

namespace HighSaber.Server.Community;

public sealed class PlaylistOptions
{
    /// <summary>The pp a player needs to make playlists.</summary>
    public double FromPp { get; set; } = 2635;
    public int MostOfPlayer { get; set; } = 50;
    public int MostMaps { get; set; } = 500;
}

/// <summary>A map of a playlist or an event, with what is known of it here.</summary>
public sealed record MapRef(string Hash, string Mode, string Difficulty);
public sealed record Playlist(long Id, long Player, string PlayerName, string Name, string About, long Changed, int Maps, string Cover);
/// <summary>A null leaves that part as it is. Maps: all of them, in order.</summary>
public sealed record PlaylistChange(string? Name = null, string? About = null, List<MapRef>? Maps = null);

/// <summary>Lists of maps that players make for others.</summary>
public sealed class Playlists(Store store, PlaylistOptions options)
{
    const int LongestName = 60, LongestAbout = 300;

    public double FromPp => options.FromPp;
    public bool MayMake(long player) => store.PpOf(player) >= options.FromPp;

    /// <summary>Makes one, or changes the one with this id. Gives its id, or what is wrong.</summary>
    public (long Id, int Status, string? Problem) Save(long player, long? id, PlaylistChange change)
    {
        if (id is { } known && store.FindPlaylist(known)?.Player != player) return (0, 404, "This isn't one of your playlists.");
        if (!MayMake(player)) return (0, 403, $"Playlists unlock at {options.FromPp:0}pp.");
        string? name = change.Name?.Trim(), about = change.About == null ? null : string.Join(' ', change.About.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (id == null && name == null || name != null && (name.Length is 0 or > LongestName || !Profiles.IsPlain(name))) return (0, 400, $"Choose a name of 1 to {LongestName} characters.");
        if (about != null && (about.Length > LongestAbout || !Profiles.IsPlain(about))) return (0, 400, $"Keep the description to {LongestAbout} characters.");
        List<long>? maps = null;
        if (change.Maps != null)
        {
            if (change.Maps.Count > options.MostMaps) return (0, 400, $"A playlist holds up to {options.MostMaps} maps.");
            maps = [];
            foreach (var one in change.Maps)
            {
                if (store.FindDifficulty((one.Hash ?? "").ToLowerInvariant(), one.Mode ?? "", one.Difficulty ?? "") is not { } map) return (0, 400, "HighSaber doesn't know one of these maps.");
                if (!maps.Contains(map.Id)) maps.Add(map.Id);
            }
        }
        if (id == null && store.PlaylistsOf(player).Count >= options.MostOfPlayer) return (0, 409, $"You have {options.MostOfPlayer} playlists. Delete one first.");
        return (store.SavePlaylist(player, id, name, about, maps), 200, null);
    }

    /// <summary>The file that Beat Saber's playlist mods read. Cover: a PNG.</summary>
    public static byte[] File(string title, string author, string about, IEnumerable<Difficulty> maps, byte[]? cover = null) => JsonSerializer.SerializeToUtf8Bytes(new JsonObject
    {
        ["playlistTitle"] = title, ["playlistAuthor"] = author, ["playlistDescription"] = about, ["image"] = cover == null ? "" : Convert.ToBase64String(cover),
        // One song with all of its chosen difficulties, in the order of the list
        ["songs"] = new JsonArray([.. maps.GroupBy(m => m.Hash).Select(g => (JsonNode)new JsonObject
        {
            ["hash"] = g.Key.ToUpperInvariant(), ["key"] = g.First().Song.Key, ["songName"] = g.First().Song.Name, ["levelAuthorName"] = g.First().Song.Mapper,
            ["difficulties"] = new JsonArray([.. g.Select(m => (JsonNode)new JsonObject { ["characteristic"] = m.Mode, ["name"] = char.ToLowerInvariant(m.Name[0]) + m.Name[1..] })]),
        })]),
    }, new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
}
