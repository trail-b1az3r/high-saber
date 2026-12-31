// The maps of an event's playlist: what is in it, and putting those that are missing into the game's custom levels.
// As quest/src/core/playlist.cpp.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace HighSaber.PC.Server {
    /// The hash is in small letters
    public class PlaylistMap { public string Hash = "", Key = "", Name = "", Mapper = ""; }

    /// A map's zip as it came, with the status of the answer: 0 for none
    public struct MapZip { public int Status; public byte[] Body; }

    public class PlaylistResult {
        public int Added, Had;
        public List<string> Failed = new List<string>();
        /// The first reason
        public string Error = "";
    }

    public static class EventPlaylist {
        private const long MaxFile = 256L << 20, MaxMap = 512L << 20;
        private const string Forbidden = "/\\:*?\"<>|";

        private static bool IsHex(string text, int shortest, int longest) =>
            text.Length >= shortest && text.Length <= longest && text.All(c => c >= '0' && c <= '9' || c >= 'a' && c <= 'f');

        /// No storage takes these in a name
        private static bool IsForbidden(char c) => c < 32 || c == 127 || Forbidden.IndexOf(c) >= 0;

        /// The maps of a .bplist, each once. What isn't a map by its hash is left out
        public static List<PlaylistMap> Read(byte[] bplist) {
            var maps = new List<PlaylistMap>();
            JArray songs;
            try { songs = Protocol.Child(JToken.Parse(Encoding.UTF8.GetString(bplist)), "songs") as JArray; } catch (Exception) { return maps; }
            if (songs == null) return maps;
            var seen = new HashSet<string>();
            foreach (var song in songs) {
                var map = new PlaylistMap {
                    Hash = Protocol.Text(song, "hash").ToLowerInvariant(), Key = Protocol.Text(song, "key").ToLowerInvariant(),
                    Name = Protocol.Text(song, "songName"), Mapper = Protocol.Text(song, "levelAuthorName"),
                };
                if (!IsHex(map.Hash, 40, 40) || !seen.Add(map.Hash)) continue;
                if (!IsHex(map.Key, 1, 8)) map.Key = "";
                maps.Add(map);
            }
            return maps;
        }

        private static string Part(string text, int longest) {
            var part = new string(text.Where(c => !IsForbidden(c)).ToArray());
            if (part.Length <= longest) return part;
            // Not in the middle of a letter
            return part.Substring(0, char.IsLowSurrogate(part[longest]) ? longest - 1 : longest);
        }

        /// "2c7d6 (Usseewa - AllPoland)", as other mods name them, safe as the name of a folder whatever the playlist says
        public static string FolderOf(PlaylistMap map) => $"{(map.Key.Length == 0 ? map.Hash : map.Key)} ({Part(map.Name, 60)} - {Part(map.Mapper, 30)})";

        /// Puts a map's zip into `levels`. What went wrong, or nothing. The game never sees half a map
        public static string Unpack(byte[] zip, string levels, string folder) {
            string draft = Path.Combine(levels, folder + ".part");
            try {
                IZipReader reader;
                string info = null;
                var files = new List<string>();
                try {
                    reader = Zips.IsZip(zip) ? Zips.Open?.Invoke(zip) : null;
                    // Maps have their files side by side. A name that leads elsewhere is never followed
                    foreach (var name in reader?.Names() ?? new string[0]) {
                        if (name.Length == 0 || name.Length > 200 || name.Trim(' ', '.').Length == 0 || name.Any(IsForbidden)) continue;
                        if (name.Equals("info.dat", StringComparison.OrdinalIgnoreCase)) info = name;
                        else files.Add(name);
                    }
                } catch (Exception) { return "The download is no map."; }
                if (info == null) return "The download is no map.";
                // It is the last one: without it, the game doesn't take the folder for a map
                files.Add(info);

                if (Directory.Exists(draft)) Directory.Delete(draft, true);
                Directory.CreateDirectory(draft);
                long all = 0;
                foreach (var name in files) {
                    byte[] bytes = null;
                    try { bytes = reader.Read(name, MaxFile); } catch (Exception) { }
                    if (bytes == null) return "The download is damaged.";
                    if ((all += bytes.Length) > MaxMap) return "The map is too large.";
                    File.WriteAllBytes(Path.Combine(draft, name), bytes);
                }
                Directory.Move(draft, Path.Combine(levels, folder));
                return "";
            } catch (Exception e) {
                return "The map could not be stored: " + e.Message;
            } finally {
                try { if (Directory.Exists(draft)) Directory.Delete(draft, true); } catch (Exception) { }
            }
        }

        private static bool IsMap(string folder) =>
            Directory.Exists(folder) && Directory.GetFiles(folder).Any(f => Path.GetFileName(f).Equals("info.dat", StringComparison.OrdinalIgnoreCase));

        /// Gets each of these and unpacks it. `before` is told how many are done
        public static async Task<PlaylistResult> Install(IList<PlaylistMap> maps, string levels, Func<PlaylistMap, Task<MapZip>> fetch, Action<int> before) {
            var result = new PlaylistResult();
            int silent = 0;
            for (int i = 0; i < maps.Count; i++) {
                before(i);
                var map = maps[i];
                var folder = FolderOf(map);
                if (IsMap(Path.Combine(levels, folder))) { result.Had++; continue; }
                var wrong = "BeatSaver can't be reached.";
                // Without internet, there is no use in waiting for each of the others
                if (silent < 2) {
                    var zip = await fetch(map);
                    silent = zip.Status == 0 ? silent + 1 : 0;
                    if (zip.Status == 404) wrong = "The map isn't on BeatSaver anymore.";
                    else if (zip.Status >= 200 && zip.Status < 300) wrong = await Task.Run(() => Unpack(zip.Body, levels, folder));
                    else if (zip.Status != 0) wrong = $"BeatSaver answered with {zip.Status}.";
                }
                if (wrong.Length == 0) { result.Added++; continue; }
                result.Failed.Add(map.Name.Length == 0 ? map.Hash.Substring(0, 8) : map.Name);
                if (result.Error.Length == 0) result.Error = wrong;
            }
            return result;
        }

        /// What the player is told in the end
        public static string Summary(PlaylistResult result) {
            string Maps(int count) => count + (count == 1 ? " map" : " maps");
            var say = "";
            if (result.Added > 0) say = Maps(result.Added) + " downloaded" + (result.Had > 0 ? $", you had the other {result.Had}" : "") + ".";
            else if (result.Had > 0) say = result.Failed.Count == 0 ? "You have all of its maps." : $"You had {Maps(result.Had)}.";
            if (result.Failed.Count == 0) return say;
            if (say.Length > 0) say += " ";
            say += "Missing: " + string.Join(", ", result.Failed.Take(3).Select(f => Part(f, 30)));
            if (result.Failed.Count > 3) say += $" and {result.Failed.Count - 3} more";
            return say + ". " + result.Error;
        }
    }
}
