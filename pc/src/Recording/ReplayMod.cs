// Opens a recording in the Replay mod, and asks whether a replay or Camera Utils is there, as quest/src/app.cpp does with conditional
// dependencies. The Replay mods' own entry points are found by name, so an unknown version simply reports that it can't play.
using System;
using System.Linq;
using System.Reflection;
using IPA.Loader;

namespace HighSaber.PC.Recording {
    internal static class ReplayMod {
        private static readonly string[] Replayers = { "Replay", "Replay4Vivify" };

        private static Assembly Assembly(string id) => PluginManager.GetPluginFromId(id)?.Assembly;

        /// The Replay mod's method by name, if it is installed
        private static MethodInfo Find(string method, Type[] arguments) {
            foreach (var id in Replayers) {
                var assembly = Assembly(id);
                if (assembly == null) continue;
                try {
                    foreach (var type in assembly.GetTypes()) {
                        var found = type.GetMethod(method, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, null, arguments, null);
                        if (found != null) return found;
                    }
                } catch (Exception) { }
            }
            return null;
        }

        public static bool HasReplay() => Find("PlayBSORFromFile", new[] { typeof(string) }) != null;

        public static bool CanCoach() => HasReplay() && (PluginManager.GetPluginFromId("CameraUtils") != null || PluginManager.GetPluginFromId("camera-utils") != null);

        /// Plays a BSOR file. False when the Replay mod isn't there or refused.
        public static bool Open(string path) {
            var play = Find("PlayBSORFromFile", new[] { typeof(string) });
            if (play == null) return false;
            try { return play.Invoke(null, new object[] { path }) is bool ok ? ok : true; } catch (Exception) { return false; }
        }
    }
}
