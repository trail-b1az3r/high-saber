using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;

namespace HighSaber.PC.Recording {
    /// The parts of the game that changed between 1.40.8 and 1.45.3, read by name so that one way of asking works on both
    internal static class GameApi {
        private static object Member(object from, string name) {
            if (from == null) return null;
            var type = from.GetType();
            if (AccessTools.Field(type, name) is FieldInfo field) return field.GetValue(from);
            if (AccessTools.Property(type, name) is PropertyInfo property) return property.GetValue(from);
            return null;
        }

        private static object Path(object from, params string[] names) {
            foreach (var name in names) from = Member(from, name);
            return from;
        }

        /// "Standard", "OneSaber", "Lawless"...
        public static string ModeName(BeatmapKey key) {
            object boxed = key;
            // 1.40.8: the characteristic itself. 1.45.3: an id of it
            if (Member(boxed, "beatmapCharacteristic") is BeatmapCharacteristicSO characteristic) return characteristic.serializedName;
            var id = Member(boxed, "characteristic");
            if (id == null) return "";
            var named = AccessTools.TypeByName("BeatmapCharacteristicExtensions")?.GetMethods(BindingFlags.Public | BindingFlags.Static)
                .FirstOrDefault(m => m.Name == "SerializedName" && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == id.GetType());
            return named?.Invoke(null, new[] { id }) as string ?? id.ToString();
        }

        public static string DifficultyName(BeatmapKey key) {
            var index = Convert.ToInt32(Member(key, "difficulty") ?? -1);
            string[] names = { "Easy", "Normal", "Hard", "Expert", "ExpertPlus" };
            return index >= 0 && index < names.Length ? names[index] : "";
        }

        public static string LevelId(BeatmapKey key) => Member(key, "levelId") as string ?? "";

        /// The map's hash, or for songs of the game their name. Empty when it is neither. As MapHash in the Quest mod.
        public static string MapHash(BeatmapKey key) {
            const string prefix = "custom_level_";
            var id = LevelId(key);
            if (id.Length == 0) return "";
            if (!id.StartsWith(prefix)) {
                if (id.Length > 100) return "";
                return new string(id.Select(c => char.IsLetterOrDigit(c) || c == '_' || c == '-' ? c : '_').ToArray());
            }
            var hash = id.Substring(prefix.Length);
            return hash.Length == 40 && hash.All(Uri.IsHexDigit) ? hash : "";
        }

        /// What the game showed, without modifiers
        public static int MultipliedScore(LevelCompletionResults results) {
            if (Member(results, "multipliedScore") is int old) return old;
            return Path(results, "score", "multiplied") is int now ? now : 0;
        }

        public static float NoteJumpSpeed(BeatmapLevel level, BeatmapKey key) {
            try {
                var data = AccessTools.GetDeclaredMethods(typeof(BeatmapLevel)).FirstOrDefault(m => m.Name == "GetDifficultyBeatmapData" && m.GetParameters().Length == 1)?.Invoke(level, new object[] { key })
                           ?? AccessTools.GetDeclaredMethods(typeof(BeatmapLevel)).FirstOrDefault(m => m.Name == "GetDifficultyBeatmapData" && m.GetParameters().Length == 2)?.Invoke(level, new[] { Member(key, "beatmapCharacteristic"), Member(key, "difficulty") });
                return Member(data, "noteJumpMovementSpeed") is float njs ? njs : float.NaN;
            } catch { return float.NaN; }
        }

        public static string EnvironmentName(GameplayCoreSceneSetupData setup) {
            var info = Member(setup, "targetEnvironmentInfo") ?? Member(setup, "environmentInfo");
            return Member(info, "serializedName") as string ?? Member(info, "environmentName") as string ?? "";
        }

        public static string Mappers(BeatmapLevel level) =>
            Member(level, "allMappers") is string[] all && all.Length > 0 ? string.Join(",", all) : Member(level, "songAuthorName") as string ?? "";
    }
}
