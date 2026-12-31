// Downloads an event's playlist and the maps in it, and puts both into the game. As quest/src/eventmaps.cpp. SongCore and the
// playlist library, which know the player's maps and playlists, are no requirement of this mod, so they are found by name.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using HighSaber.PC.Server;
using HighSaber.PC.UI;
using IPA.Utilities;

namespace HighSaber.PC {
    /// For the main thread
    internal static class EventMaps {
        private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
        private static readonly Dictionary<string, string> said = new Dictionary<string, string>();

        /// One at a time
        public static bool Busy { get; private set; }
        /// The event that was asked for last
        public static string Last { get; private set; } = "";
        /// On every step
        public static event Action Changed;

        /// How far this event is, or how it went. Empty when it wasn't asked for
        public static string Said(string ev) => said.TryGetValue(ev, out var text) ? text : "";

        private static void Say(string ev, string text) {
            said[ev] = text;
            try { Changed?.Invoke(); } catch (Exception e) { Plugin.Log.Error(e); }
        }

        private static Type Find(string assembly, string type) =>
            AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == assembly)?.GetType(type, false);

        /// What this needs of SongCore
        private class Songs {
            private readonly PropertyInfo loaded, loading;
            private readonly FieldInfo instance, folder;
            private readonly MethodInfo refresh, present;

            public Songs() {
                Type loader = Find("SongCore", "SongCore.Loader"), collections = Find("SongCore", "SongCore.Collections");
                loaded = loader?.GetProperty("AreSongsLoaded", Any);
                loading = loader?.GetProperty("AreSongsLoading", Any);
                instance = loader?.GetField("Instance", Any);
                folder = loader?.GetField("_customLevelsPath", Any);
                refresh = loader?.GetMethod("RefreshSongs", Any, null, new[] { typeof(bool) }, null);
                present = collections?.GetMethod("songWithHashPresent", Any, null, new[] { typeof(string) }, null);
            }

            public bool There => loaded != null && loading != null && refresh != null && present != null && instance?.GetValue(null) != null;
            public bool Loaded => (bool)loaded.GetValue(null);
            public bool Loading => (bool)loading.GetValue(null);
            public bool Has(string hash) => (bool)present.Invoke(null, new object[] { hash });
            public void Refresh() => refresh.Invoke(instance.GetValue(null), new object[] { false });
            public string Folder => folder?.GetValue(instance.GetValue(null)) as string ?? Path.Combine(UnityGame.InstallPath, "Beat Saber_Data", "CustomLevels");
        }

        /// The playlists are read again, and what shows them is told. False without a mod for it
        private static bool ReloadPlaylists() {
            var type = Find("BeatSaberPlaylistsLib", "BeatSaberPlaylistsLib.PlaylistManager");
            var manager = type?.GetProperty("DefaultManager", Any)?.GetValue(null);
            if (manager == null) return false;
            type.GetMethod("RefreshPlaylists", Any, null, new[] { typeof(bool) }, null)?.Invoke(manager, new object[] { true });
            type.GetMethod("RequestRefresh", Any, null, new[] { typeof(string) }, null)?.Invoke(manager, new object[] { "HighSaber" });
            return true;
        }

        private static async Task<MapZip> Fetch(PlaylistMap map) {
            var answer = new Response(0, null);
            // The second has them all, the first is faster
            foreach (var from in new[] { "https://r2cdn.beatsaver.com/", "https://cdn.beatsaver.com/" }) {
                answer = await Http.Get(from + map.Hash + ".zip", null, 300);
                if (answer.Ok) break;
            }
            return new MapZip { Status = answer.Status, Body = answer.Body };
        }

        /// SongCore ignores this while it is looking already and while a map is played, so it is asked until it begins
        private static async Task Load(Songs songs) {
            for (int i = 0; i < 900; i++) {
                while (songs.Loading) await Task.Delay(250);
                songs.Refresh();
                if (songs.Loading) break;
                await Task.Delay(2000);
            }
            while (songs.Loading) await Task.Delay(250);
        }

        public static async void Start(NewsItem item) {
            if (Busy) return;
            Busy = true;
            Last = item.Id;
            string end;
            try { end = await Get(item.Id); } catch (Exception e) {
                Plugin.Log.Error(e);
                end = $"<color={Style.Red}>{Format.Plain((e.InnerException ?? e).Message, 160)}</color>";
            }
            Busy = false;
            Say(item.Id, end);
        }

        private static async Task<string> Get(string ev) {
            Say(ev, "Downloading the playlist…");
            var answer = await Client.GetEventPlaylist(ServerLink.Current, ev);
            if (!answer.HasValue) return $"<color={Style.Red}>{Format.Plain(answer.Error, 160)}</color>";
            var folder = Path.Combine(UnityGame.InstallPath, "Playlists");
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(Path.Combine(folder, News.PlaylistFile(ev)), answer.Value);

            var songs = new Songs();
            if (!songs.There) return "The playlist is stored. Its maps need the SongCore mod.";
            // Right after the start, SongCore doesn't know yet which maps are there
            while (!songs.Loaded) await Task.Delay(500);
            var maps = EventPlaylist.Read(answer.Value);
            var missing = maps.Where(m => !songs.Has(m.Hash)).ToList();
            int had = maps.Count - missing.Count;
            Plugin.Log.Info($"Event {ev}: {maps.Count} maps, {missing.Count} of them missing");
            var result = await EventPlaylist.Install(missing, songs.Folder, Fetch, done => Say(ev, $"Downloading map {had + done + 1} of {maps.Count}…"));
            result.Had += had;
            foreach (var name in result.Failed) Plugin.Log.Warn("Not installed: " + name);
            if (result.Added > 0) {
                Say(ev, "Adding the maps to the game…");
                await Load(songs);
            }
            // With the maps in the game, so that the playlist finds them
            var said = Format.Plain(EventPlaylist.Summary(result), 220);
            return ReloadPlaylists() ? $"<color={Style.Green}>It's in your playlists.</color> {said}" : said + " Only a mod like PlaylistManager can show the playlist.";
        }
    }
}
